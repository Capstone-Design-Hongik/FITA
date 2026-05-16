// 최신화 260515
// 최신화내용: Scene2 PersistentRoot로 이동 — DontDestroyOnLoad 적용.
//             OnFloorAnchorsReady 이벤트 추가 — 초기 층 앵커 복원 완료 시 발행.
//             CreateAndBindAnchor에 DontDestroyOnLoad 추가 — 앵커 프리팹이 씬 전환 후에도 유지.
//             sceneLoaded 이벤트로 centerEyeAnchor 자동 갱신 — Scene3 카메라 교체 대응.
//             RetryCloudLoadRoutine 추가 — 클라우드 로드 실패/빈 버퍼 시 3초 간격 재시도.
//             OnFloorAnchorsReady 발행 시점 변경 — Start() 끝이 아닌 첫 앵커 복원 시 발행.
//             WaitForAnchorsOrTimeout 추가 — 60초 초과 시 앵커 없이 강제 발행(안전 장치).

// 스크립트 이름 : AnchorUtilizer.cs
// 스크립트 기능 : Scene2 PersistentRoot에 부착. 씬 간 지속되는 앵커 로드 통합 진입점.
//                 1. 해당 층의 floorGroupUuids 설정 시 → LoadUnboundSharedAnchorsAsync(floorGroupUuid) — Meta Cloud
//                 2. floorGroupUuids 미설정 → 로컬 anchors.json → LoadUnboundAnchorsAsync
//                 3. 매 프레임 가장 가까운 앵커 탐색 → 층 이동 감지 및 인접 층 Preload/Unload
//                 4. FindNearestAnchor(worldPos) / GetAnchorByUUID(uuid) 공개 유틸 제공
// 입력 파라미터 : anchorPrefab, centerEyeAnchor, floorGroupUuids[], AppStateManager.I.initFloor

using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;
using System.Collections;
using System.Threading.Tasks;
using TMPro;
using System.Linq;

public class AnchorUtilizer : MonoBehaviour
{
    // 싱글톤 — InteractableManager 등 외부에서 접근
    public static AnchorUtilizer Instance;

    // 초기 층 앵커 복원 완료 시 발행 — LaunchFlowController_Scene2가 구독하여 씬 전환 조건으로 사용
    public event Action OnFloorAnchorsReady;

    [Header("설정")]
    public GameObject anchorPrefab;
    public Transform centerEyeAnchor;

    [Header("디버그 UI (TMP)")]
    public TextMeshProUGUI nearestAnchorNameText;
    public TextMeshProUGUI distanceText;

    [Header("데이터 로드 경로")]
    private string SavePath => Path.Combine(Application.persistentDataPath, "anchors.json");

    [Header("층별 Group UUID (인덱스 = 층 번호, 0은 미사용)")]
    [Tooltip("인덱스 1 = 1층, 인덱스 2 = 2층 ... 인덱스 10 = 10층.\n" +
             "AnchorManager의 floorGroupUuids[]와 완전히 동일한 값이어야 함.\n" +
             "비워두면 해당 층은 로컬 anchors.json에서 로드 (Host 기기 / 오프라인).")]
    public string[] floorGroupUuids = new string[11];

    // 함수 이름 : GetFloorGroupUuid
    // 함수 기능 : 층 번호에 해당하는 Group UUID 반환. 미설정 또는 파싱 실패 시 Guid.Empty.
    // 입력 파라미터 : floor(int)
    // 리턴 타입 : Guid
    private Guid GetFloorGroupUuid(int floor)
    {
        if (floor < 0 || floor >= floorGroupUuids.Length) return Guid.Empty;
        return Guid.TryParse(floorGroupUuids[floor], out Guid g) ? g : Guid.Empty;
    }

    [Header("Anchor 로드 설정")]
    private List<OVRSpatialAnchor> resolvedAnchors = new List<OVRSpatialAnchor>();
    private Dictionary<OVRSpatialAnchor, AnchorRecord> anchorMetadata = new Dictionary<OVRSpatialAnchor, AnchorRecord>();
    private Dictionary<int, List<OVRSpatialAnchor>> floorAnchors = new Dictionary<int, List<OVRSpatialAnchor>>();
    private HashSet<int> currentlyLoadedFloors = new HashSet<int>();
    private HashSet<int> floorsCurrentlyLoading = new HashSet<int>();

    [Header("층 관리 설정")]
    public int bottomFloor = 1;
    public int topFloor = 10;

    private int currentFloor = -1;
    private OVRSpatialAnchor lastNearestAnchor = null;
    private int stableFloorCount = 0;
    private const int STABLE_THRESHOLD = 3;
    public int stairEnterNum_1 = 91; // 아래층으로 이동 Trigger Anchor
    public int stairEnterNum_2 = 92; // 위층으로 이동 Trigger Anchor

    [Header("SLAM 재시도 설정")]
    private List<SlamPendingAnchor> pendingLocalizeAnchors = new List<SlamPendingAnchor>();
    private bool isRetryRoutineRunning = false;
    private const float RETRY_INTERVAL = 1.0f;

    // 클라우드 로드 재시도
    private readonly HashSet<int> pendingCloudLoadFloors = new HashSet<int>();
    private bool isCloudRetryRunning = false;
    private const float CLOUD_RETRY_INTERVAL = 3.0f;

    // OnFloorAnchorsReady 중복 발행 방지
    private bool _anchorsReadyFired = false;

    private class SlamPendingAnchor
    {
        public OVRSpatialAnchor.UnboundAnchor unbound;
        public AnchorRecord record;
        public int floor;
    }


    // 함수 이름 : Awake
    // 함수 기능 : 싱글톤 초기화 및 DontDestroyOnLoad 설정
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }
        else
        {
            Destroy(gameObject);
        }
    }

    // 함수 이름 : OnEnable / OnDisable
    // 함수 기능 : sceneLoaded 이벤트 구독/해제 — 씬 전환 시 centerEyeAnchor 자동 갱신
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnEnable()  => SceneManager.sceneLoaded += OnSceneLoaded;
    private void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

    // 함수 이름 : OnSceneLoaded
    // 함수 기능 : 새 씬 로드 완료 시 Camera.main으로 centerEyeAnchor 갱신.
    //             Scene2 카메라가 파괴되고 Scene3 카메라가 생성된 후에도 추적이 유지됨.
    // 입력 파라미터 : scene(Scene), mode(LoadSceneMode)
    // 리턴 타입 : void
    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (Camera.main != null)
            centerEyeAnchor = Camera.main.transform;
    }

    // 함수 이름 : Start
    // 함수 기능 : 3초 대기 후 앵커 로드 초기화 시작.
    //             OnFloorAnchorsReady는 Start() 끝이 아닌 첫 앵커 복원 시 발행 (CreateAndBindAnchor).
    //             앵커가 60초 내 복원되지 않으면 WaitForAnchorsOrTimeout이 강제 발행.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void (async)
    async void Start()
    {
        await Task.Delay(1000); // Unity/OVR 시스템 초기화 대기
        await InitializeAllAnchors();
        StartCoroutine(WaitForAnchorsOrTimeout());
    }

    // 함수 이름 : Update
    // 함수 기능 : 매 프레임 가장 가까운 앵커 탐색 → 층 이동 감지
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    void Update()
    {
        UpdateNearestAnchorInfo();
    }


    // =========================================================================
    // 앵커 로드 초기화
    // =========================================================================

    // 함수 이름 : InitializeAllAnchors
    // 함수 기능 : 앵커 로드 통합 진입점.
    //             시작 층의 floorGroupUuids 설정 시: Meta Cloud에서 해당 층 앵커만 로드.
    //             미설정 시: 로컬 anchors.json에서 해당 층 앵커 로드 (Host / 오프라인).
    // 입력 파라미터 : 없음
    // 리턴 타입 : Task
    private async Task InitializeAllAnchors()
    {
        int startFloor = AppStateManager.I != null ? AppStateManager.I.initFloor : 1;
        Guid floorUuid = GetFloorGroupUuid(startFloor);

        Debug.Log($"[Utilizer] 앵커 로드 초기화. 시작 층: {startFloor}, " +
                  $"Group UUID: {(floorUuid != Guid.Empty ? floorUuid.ToString() : "미설정(로컬 폴백)")}");

        if (floorUuid != Guid.Empty)
        {
            await LoadSharedAnchorsByFloor(startFloor);
        }
        else
        {
            if (File.Exists(SavePath))
            {
                Debug.Log($"[Utilizer] {startFloor}층 floorGroupUuids 미설정. 로컬 JSON 복원. (Host / 오프라인)");
                floorsCurrentlyLoading.Add(startFloor);
                await LoadAnchorsByFloor(startFloor);
                floorsCurrentlyLoading.Remove(startFloor);
            }
            else
            {
                Debug.LogWarning("[Utilizer] floorGroupUuids 미설정 + 로컬 JSON 없음. 앵커 복원 불가.");
            }
        }
    }

    // 함수 이름 : LoadSharedAnchorsByFloor
    // 함수 기능 : 지정 층의 Group UUID로 Meta Cloud에서 해당 층 공유 앵커를 로드.
    //             AnchorSharing.IsPlatformReady 대기 후 LoadUnboundSharedAnchorsAsync 호출.
    //             로컬 anchors.json에서 메타데이터를 매핑하여 앵커 생성.
    // 입력 파라미터 : floor(int)
    // 리턴 타입 : Task
    private async Task LoadSharedAnchorsByFloor(int floor)
    {
        Guid floorUuid = GetFloorGroupUuid(floor);
        if (floorUuid == Guid.Empty)
        {
            Debug.LogWarning($"[Utilizer] {floor}층 Group UUID 미설정. 클라우드 로드 불가.");
            return;
        }

        if (currentlyLoadedFloors.Contains(floor) || floorsCurrentlyLoading.Contains(floor)) return;
        floorsCurrentlyLoading.Add(floor);

        // Oculus Platform 초기화 완료 대기
        float waitTime = 0f;
        while ((AnchorSharing.Instance == null || !AnchorSharing.Instance.IsPlatformReady) && waitTime < 10f)
        {
            await Task.Delay(200);
            waitTime += 0.2f;
        }
        if (AnchorSharing.Instance == null || !AnchorSharing.Instance.IsPlatformReady)
            Debug.LogWarning($"[Utilizer] Platform 초기화 타임아웃 (10초). {floor}층 로드 그대로 진행.");
        else
            Debug.Log($"[Utilizer] Platform 준비 완료. {floor}층 Group UUID 앵커 로드 시작.");

        // 로컬 JSON에서 해당 층 메타데이터 구성 (UUID → AnchorRecord)
        Dictionary<string, AnchorRecord> recordLookup = BuildFloorRecordLookup(floor);

        var unboundBuffer = new List<OVRSpatialAnchor.UnboundAnchor>();
        var loadResult = await OVRSpatialAnchor.LoadUnboundSharedAnchorsAsync(floorUuid, unboundBuffer);

        if (!loadResult.Success)
        {
            Debug.LogError($"[Utilizer] {floor}층 클라우드 로드 실패: {loadResult.Status}. 재시도 큐 추가.\n" +
                           "Enhanced Spatial Services가 꺼져있으면 Quest 설정 → 개발자 → 공간 데이터에서 활성화하세요.");
            floorsCurrentlyLoading.Remove(floor);
            pendingCloudLoadFloors.Add(floor);
            if (!isCloudRetryRunning) StartCoroutine(RetryCloudLoadRoutine());
            return;
        }

        if (unboundBuffer.Count == 0)
        {
            // 서버 응답은 성공이지만 반환된 앵커가 0개 — 일시적 오류 또는 아직 공유되지 않은 상태.
            // currentlyLoadedFloors에 추가하지 않아 재시도가 차단되지 않도록 함.
            Debug.LogWarning($"[Utilizer] {floor}층 공유 앵커 0개 수신 (Group UUID: {floorUuid}). 재시도 큐 추가.");
            floorsCurrentlyLoading.Remove(floor);
            pendingCloudLoadFloors.Add(floor);
            if (!isCloudRetryRunning) StartCoroutine(RetryCloudLoadRoutine());
            return;
        }

        Debug.Log($"[Utilizer] {floor}층 공유 앵커 {unboundBuffer.Count}개 로드. Localize 시작...");

        foreach (var unbound in unboundBuffer)
        {
            if (!await unbound.LocalizeAsync(0))
            {
                Debug.LogWarning($"[Utilizer] {floor}층 Localize 실패: {unbound.Uuid}. 재시도 큐 추가.");
                recordLookup.TryGetValue(unbound.Uuid.ToString(), out AnchorRecord failRecord);
                pendingLocalizeAnchors.Add(new SlamPendingAnchor { unbound = unbound, record = failRecord, floor = floor });
                if (!isRetryRoutineRunning) StartCoroutine(RetryLocalizeRoutine());
                continue;
            }
            if (!unbound.TryGetPose(out Pose pose))
            {
                Debug.LogWarning($"[Utilizer] {floor}층 Pose 획득 실패: {unbound.Uuid}");
                continue;
            }

            recordLookup.TryGetValue(unbound.Uuid.ToString(), out AnchorRecord record);
            CreateAndBindAnchor(unbound, pose, record, floor);
        }

        currentlyLoadedFloors.Add(floor);
        floorsCurrentlyLoading.Remove(floor);
        Debug.Log($"[Utilizer] {floor}층 클라우드 앵커 복원 완료. (총 {resolvedAnchors.Count}개)");
    }

    // 함수 이름 : BuildFloorRecordLookup
    // 함수 기능 : 로컬 anchors.json에서 지정 층의 UUID → AnchorRecord 딕셔너리를 생성.
    //             클라우드에서 로드된 앵커와 JSON 메타데이터(층/번호/타입)를 매핑할 때 사용.
    // 입력 파라미터 : floor(int) — 0 이하면 전체 층 포함
    // 리턴 타입 : Dictionary<string, AnchorRecord>
    private Dictionary<string, AnchorRecord> BuildFloorRecordLookup(int floor)
    {
        var lookup = new Dictionary<string, AnchorRecord>();
        if (!File.Exists(SavePath)) return lookup;
        try
        {
            var wrapper = JsonUtility.FromJson<AnchorDataWrapper>(File.ReadAllText(SavePath));
            if (wrapper?.floorGroups == null) return lookup;
            foreach (var grp in wrapper.floorGroups)
            {
                if (floor > 0 && grp.floor != floor) continue;
                if (grp.anchors == null) continue;
                foreach (var rec in grp.anchors)
                    if (!string.IsNullOrEmpty(rec.uuid))
                        lookup[rec.uuid] = rec;
            }
        }
        catch (Exception e) { Debug.LogError($"[Utilizer] JSON 메타데이터 로드 오류: {e.Message}"); }
        return lookup;
    }


    // =========================================================================
    // 층 전환 시스템
    // =========================================================================

    // 함수 이름 : ChangeFloorSystem
    // 함수 기능 : 층 전환 시 호출. floorGroupUuids 설정 층은 클라우드, 미설정 층은 로컬 로드.
    //             중복 로드 방지 및 T동 범위 외 층 예외처리 포함.
    // 입력 파라미터 : targetFloor(int), isPreloadNearby(bool)
    // 리턴 타입 : Task
    private async Task ChangeFloorSystem(int targetFloor, bool isPreloadNearby)
    {
        if (targetFloor < bottomFloor || targetFloor > topFloor) return;
        if (currentlyLoadedFloors.Contains(targetFloor) || floorsCurrentlyLoading.Contains(targetFloor)) return;

        Debug.Log($"[Utilizer] {targetFloor}층 로드 시작... (Preload: {isPreloadNearby})");

        if (GetFloorGroupUuid(targetFloor) != Guid.Empty)
        {
            await LoadSharedAnchorsByFloor(targetFloor);
        }
        else
        {
            floorsCurrentlyLoading.Add(targetFloor);
            await LoadAnchorsByFloor(targetFloor);
            floorsCurrentlyLoading.Remove(targetFloor);
        }
    }


    // =========================================================================
    // 앵커 복원 — 로컬 (LoadUnboundAnchorsAsync)
    // =========================================================================

    // 함수 이름 : LoadAnchorsByFloor
    // 함수 기능 : 로컬 anchors.json에서 지정 층 UUID를 읽어 기기 내부 앵커 복원.
    //             floorGroupUuids 미설정 층 / Host 기기 / 오프라인 경로에서 사용.
    // 입력 파라미터 : floorToLoad(int)
    // 리턴 타입 : Task
    async Task LoadAnchorsByFloor(int floorToLoad)
    {
        if (!File.Exists(SavePath)) return;

        string json = File.ReadAllText(SavePath);
        AnchorDataWrapper wrapper = JsonUtility.FromJson<AnchorDataWrapper>(json);
        if (wrapper?.floorGroups == null) return;

        var targetGroup = wrapper.floorGroups.FirstOrDefault(g => g.floor == floorToLoad);
        if (targetGroup == null || targetGroup.anchors == null || targetGroup.anchors.Count == 0)
        {
            currentlyLoadedFloors.Add(floorToLoad);
            return;
        }

        List<Guid> floorUuids = new List<Guid>();
        foreach (var a in targetGroup.anchors)
            if (Guid.TryParse(a.uuid, out Guid guid)) floorUuids.Add(guid);

        const int BatchSize = 50;
        for (int i = 0; i < floorUuids.Count; i += BatchSize)
        {
            int count = Math.Min(BatchSize, floorUuids.Count - i);
            var batch = floorUuids.GetRange(i, count);
            var unboundBuffer = new List<OVRSpatialAnchor.UnboundAnchor>();

            await OVRSpatialAnchor.LoadUnboundAnchorsAsync(batch, unboundBuffer);
            if (unboundBuffer.Count == 0) continue;

            foreach (var unbound in unboundBuffer)
            {
                if (!await unbound.LocalizeAsync(0))
                {
                    Debug.LogWarning($"[Utilizer] 로컬 Localize 실패: {unbound.Uuid}. 재시도 큐 추가.");
                    var failRecord = targetGroup.anchors.Find(r => r.uuid == unbound.Uuid.ToString());
                    pendingLocalizeAnchors.Add(new SlamPendingAnchor { unbound = unbound, record = failRecord, floor = floorToLoad });
                    if (!isRetryRoutineRunning) StartCoroutine(RetryLocalizeRoutine());
                    continue;
                }
                if (!unbound.TryGetPose(out Pose pose))
                {
                    Debug.LogWarning($"[Utilizer] 로컬 Pose 획득 실패: {unbound.Uuid}");
                    continue;
                }

                var record = targetGroup.anchors.Find(r => r.uuid == unbound.Uuid.ToString());
                CreateAndBindAnchor(unbound, pose, record, floorToLoad);
            }
        }

        currentlyLoadedFloors.Add(floorToLoad);
        Debug.Log($"[Utilizer] {floorToLoad}층 로컬 앵커 복원 완료.");
    }


    // =========================================================================
    // 공개 유틸리티
    // =========================================================================

    // 함수 이름 : FindNearestAnchor
    // 함수 기능 : 주어진 월드 좌표에서 가장 가까운 OVRSpatialAnchor 반환.
    //             InteractableManager에서 소화전 상대 좌표 계산에 사용.
    // 입력 파라미터 : worldPos(Vector3)
    // 리턴 타입 : OVRSpatialAnchor (없으면 null)
    public OVRSpatialAnchor FindNearestAnchor(Vector3 worldPos)
    {
        OVRSpatialAnchor nearest = null;
        float minDist = float.MaxValue;

        foreach (var anchor in resolvedAnchors)
        {
            if (anchor == null || !anchor.Localized) continue;
            float dist = Vector3.Distance(worldPos, anchor.transform.position);
            if (dist < minDist)
            {
                minDist = dist;
                nearest = anchor;
            }
        }
        return nearest;
    }

    // 함수 이름 : GetAnchorByUUID
    // 함수 기능 : UUID 문자열로 복원된 OVRSpatialAnchor를 검색하여 반환.
    //             InteractableManager에서 수신된 HydrantSpawnMessage의 앵커 기준점 복원에 사용.
    // 입력 파라미터 : uuidStr(string)
    // 리턴 타입 : OVRSpatialAnchor (없으면 null)
    public OVRSpatialAnchor GetAnchorByUUID(string uuidStr)
    {
        foreach (var anchor in resolvedAnchors)
        {
            if (anchor == null) continue;
            if (anchor.Uuid.ToString() == uuidStr) return anchor;
        }
        return null;
    }


    // =========================================================================
    // 내부 로직
    // =========================================================================

    // 함수 이름 : UpdateNearestAnchorInfo
    // 함수 기능 : 매 프레임 사용자와 가장 가까운 앵커 탐색.
    //             층 변경 감지, stableFloorCount 기반 타 층 Unload,
    //             계단 앵커 접근 시 인접 층 Preload.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void UpdateNearestAnchorInfo()
    {
        if (resolvedAnchors.Count == 0 || centerEyeAnchor == null) return;

        OVRSpatialAnchor nearestAnchor = null;
        float minDistance = float.MaxValue;

        for (int i = resolvedAnchors.Count - 1; i >= 0; i--)
        {
            var anchor = resolvedAnchors[i];
            if (anchor == null || anchor.gameObject == null || !anchor.Localized) continue;

            float dist = Vector3.Distance(centerEyeAnchor.position, anchor.transform.position);
            if (dist < minDistance)
            {
                minDistance = dist;
                nearestAnchor = anchor;
            }
        }

        if (nearestAnchor == null) return;

        bool hasRecord = anchorMetadata.TryGetValue(nearestAnchor, out AnchorRecord record);

        // 디버그 UI — Host 기기(record 있음)에서만 동작
        if (hasRecord)
        {
            if (nearestAnchorNameText != null)
                nearestAnchorNameText.text = $"Nearest: {record.anchorNUM} ({record.floor}F)";
            if (distanceText != null)
                distanceText.text = $"Distance: {minDistance:F2}m";
        }

        if (nearestAnchor != lastNearestAnchor)
        {
            lastNearestAnchor = nearestAnchor;

            // Host/Guest 공통: 현재 위치 UUID를 서버로 전송
            ServerManager.Instance?.RefreshLocation(nearestAnchor.Uuid.ToString());

            // 층 변경 감지 — Host 기기(record 있음)에서만 가능
            // Guest 기기는 서버의 next guid 신호(LoadFloorByGroupGuid)로 층 전환 처리
            if (hasRecord)
            {
                if (record.floor != currentFloor)
                {
                    currentFloor = record.floor;
                    stableFloorCount = 0;
                    Debug.Log($"[Utilizer] 층 변경 감지: {currentFloor}층. StableCount 리셋.");
                }
                else
                {
                    stableFloorCount++;
                    if (stableFloorCount >= STABLE_THRESHOLD && currentlyLoadedFloors.Count > 1)
                        UnloadOtherFloors(currentFloor);
                }
            }
        }

        // 계단 앵커 사전 로드 — Host 기기(record 있음)에서만 가능
        if (hasRecord && minDistance < 1.5f)
        {
            if (record.anchorNUM == stairEnterNum_1)
                _ = ChangeFloorSystem(record.floor - 1, true);
            else if (record.anchorNUM == stairEnterNum_2)
                _ = ChangeFloorSystem(record.floor + 1, true);
        }
    }

    // 함수 이름 : LoadFloorByGroupGuid
    // 함수 기능 : ServerManager가 loc.py의 "next guid" 필드를 수신했을 때 호출.
    //             floorGroupUuids[]에서 Group UUID에 해당하는 층 번호를 찾아 currentFloor 업데이트 후
    //             LoadFloorThenScheduleUnload 실행 (새 층 로드 → 5초 후 이전 층 언로드).
    //             Host/Guest 공통 사용 — Guest 기기의 서버 주도 층 전환 진입점.
    // 입력 파라미터 : groupGuid(string) — loc.py가 전송한 다음 층의 Group UUID
    // 리턴 타입 : void
    public void LoadFloorByGroupGuid(string groupGuid)
    {
        if (string.IsNullOrEmpty(groupGuid)) return;

        for (int floor = 0; floor < floorGroupUuids.Length; floor++)
        {
            if (string.Equals(floorGroupUuids[floor], groupGuid, StringComparison.OrdinalIgnoreCase))
            {
                Debug.Log($"[Utilizer] next guid → {floor}층 앵커 로드 시작");
                int prevFloor = currentFloor;
                currentFloor = floor;
                _ = LoadFloorThenScheduleUnload(floor, prevFloor);
                return;
            }
        }

        Debug.LogWarning($"[Utilizer] next guid [{groupGuid}]에 매핑되는 층 없음. Inspector의 floorGroupUuids 확인 필요.");
    }

    // 함수 이름 : LoadFloorThenScheduleUnload
    // 함수 기능 : 새 층 로드 완료 후 5초 대기 → 이전 층 앵커 언로드. Host/Guest 공통 사용.
    //             5초 딜레이는 새 층 SLAM 안정화 및 다중 플레이어 타이밍 차이를 허용하기 위함.
    // 입력 파라미터 : targetFloor(int), prevFloor(int)
    // 리턴 타입 : Task
    private async Task LoadFloorThenScheduleUnload(int targetFloor, int prevFloor)
    {
        await ChangeFloorSystem(targetFloor, false);
        if (prevFloor >= 0 && prevFloor != targetFloor)
        {
            await Task.Delay(5000);
            UnloadFloor(prevFloor);
        }
    }

    // 함수 이름 : UnloadOtherFloors
    // 함수 기능 : keepFloor를 제외한 모든 층을 UnloadFloor로 파괴. Host 기기의 stableFloorCount 기반 언로드에 사용.
    // 입력 파라미터 : keepFloor(int)
    // 리턴 타입 : void
    private void UnloadOtherFloors(int keepFloor)
    {
        var floorsToUnload = new List<int>();
        foreach (int floor in currentlyLoadedFloors)
            if (floor != keepFloor) floorsToUnload.Add(floor);

        foreach (int floor in floorsToUnload)
            UnloadFloor(floor);

        stableFloorCount = 0;
        Debug.Log($"[Utilizer] {keepFloor}층 외 앵커 언로드 완료.");
    }

    // 함수 이름 : UnloadFloor
    // 함수 기능 : 지정 층의 모든 앵커 오브젝트 파괴 및 메모리 정리. Host/Guest 공통 사용.
    //             floorAnchors[floor] 기반이므로 record 유무와 무관하게 동작.
    // 입력 파라미터 : floor(int)
    // 리턴 타입 : void
    private void UnloadFloor(int floor)
    {
        if (!floorAnchors.ContainsKey(floor)) return;

        foreach (var anchor in floorAnchors[floor])
        {
            if (anchor == null) continue;
            anchorMetadata.Remove(anchor);
            resolvedAnchors.Remove(anchor);
            Destroy(anchor.gameObject);
        }
        floorAnchors.Remove(floor);
        currentlyLoadedFloors.Remove(floor);
        pendingLocalizeAnchors.RemoveAll(p => p.floor == floor);
        Debug.Log($"[Utilizer] {floor}층 앵커 언로드 완료.");
    }

    // 함수 이름 : CreateAndBindAnchor
    // 함수 기능 : UnboundAnchor를 Pose 위치에 Instantiate하고 OVRSpatialAnchor에 BindTo.
    //             floorAnchors[floor]에 등록하여 Host/Guest 공통으로 층별 언로드 가능.
    //             AnchorRecord 메타데이터를 TMP 텍스트에 반영 (record가 있는 Host 기기만).
    // 입력 파라미터 : unbound(UnboundAnchor), pose(Pose), record(AnchorRecord), floor(int)
    // 리턴 타입 : void
    private void CreateAndBindAnchor(OVRSpatialAnchor.UnboundAnchor unbound, Pose pose, AnchorRecord record, int floor)
    {
        GameObject obj = Instantiate(anchorPrefab, pose.position, pose.rotation);
        DontDestroyOnLoad(obj); // 씬 전환 후에도 앵커 프리팹 유지
        OVRSpatialAnchor sa = obj.AddComponent<OVRSpatialAnchor>();
        unbound.BindTo(sa);
        resolvedAnchors.Add(sa);

        // 첫 앵커 복원 시 OnFloorAnchorsReady 발행 — Scene2 → Scene3 전환 조건 해제
        if (!_anchorsReadyFired)
        {
            _anchorsReadyFired = true;
            Debug.Log("[Utilizer] 첫 앵커 복원 확인 — OnFloorAnchorsReady 발행.");
            OnFloorAnchorsReady?.Invoke();
        }

        if (!floorAnchors.ContainsKey(floor))
            floorAnchors[floor] = new List<OVRSpatialAnchor>();
        floorAnchors[floor].Add(sa);

        if (record != null)
        {
            anchorMetadata[sa] = record;

            Transform numTf = obj.transform.Find("Canvas/Text (TMP)_NUM");
            if (numTf != null)
            {
                var numText = numTf.GetComponent<TextMeshProUGUI>();
                if (numText != null) numText.text = record.anchorNUM.ToString();
            }

            Transform xyzTf = obj.transform.Find("Canvas/Text (TMP)_XYZ");
            if (xyzTf != null)
            {
                var xyzText = xyzTf.GetComponent<TextMeshProUGUI>();
                if (xyzText != null)
                    xyzText.text = $"X: {record.posX:F2}\nY: {record.posY:F2}\nZ: {record.posZ:F2}";
            }

            TextMeshPro textComp = obj.GetComponentInChildren<TextMeshPro>();
            if (textComp != null) textComp.text = record.anchorNUM.ToString();
        }
    }

    // 함수 이름 : RetryLocalizeRoutine
    // 함수 기능 : LocalizeAsync 실패한 로컬 앵커들을 RETRY_INTERVAL마다 재시도하는 코루틴
    // 입력 파라미터 : 없음
    // 리턴 타입 : IEnumerator
    private IEnumerator RetryLocalizeRoutine()
    {
        isRetryRoutineRunning = true;
        Debug.Log("[Utilizer] Localize 재시도 루틴 시작.");

        while (pendingLocalizeAnchors.Count > 0)
        {
            yield return new WaitForSeconds(RETRY_INTERVAL);

            for (int i = pendingLocalizeAnchors.Count - 1; i >= 0; i--)
            {
                var pending = pendingLocalizeAnchors[i];
                var task = pending.unbound.LocalizeAsync();
                yield return new WaitUntil(() => task.IsCompleted);

                if (task.GetResult() && pending.unbound.TryGetPose(out Pose retryPose))
                {
                    Debug.Log($"[Utilizer] 재시도 Localize 성공: {pending.unbound.Uuid}");
                    CreateAndBindAnchor(pending.unbound, retryPose, pending.record, pending.floor);
                    pendingLocalizeAnchors.RemoveAt(i);
                }
            }
        }

        isRetryRoutineRunning = false;
        Debug.Log("[Utilizer] 모든 대기 앵커 Localize 완료.");
    }


    // 함수 이름 : RetryCloudLoadRoutine
    // 함수 기능 : LoadUnboundSharedAnchorsAsync 실패 또는 빈 버퍼 수신 시 CLOUD_RETRY_INTERVAL(3초)마다 재시도.
    //             pendingCloudLoadFloors에 등록된 층이 없어질 때까지 반복.
    //             재시도 중 다시 실패하면 LoadSharedAnchorsByFloor가 pendingCloudLoadFloors에 재추가하므로
    //             while 루프가 이를 감지해 계속 재시도함.
    // 입력 파라미터 : 없음
    // 리턴 타입 : IEnumerator
    private IEnumerator RetryCloudLoadRoutine()
    {
        isCloudRetryRunning = true;
        Debug.Log("[Utilizer] 클라우드 로드 재시도 루틴 시작.");

        while (pendingCloudLoadFloors.Count > 0)
        {
            yield return new WaitForSeconds(CLOUD_RETRY_INTERVAL);

            var floorsToRetry = new List<int>(pendingCloudLoadFloors);
            pendingCloudLoadFloors.Clear();

            foreach (int floor in floorsToRetry)
            {
                floorsCurrentlyLoading.Remove(floor); // 재진입 허용 (currentlyLoadedFloors는 유지)
                var task = LoadSharedAnchorsByFloor(floor);
                yield return new WaitUntil(() => task.IsCompleted);
            }
        }

        isCloudRetryRunning = false;
        Debug.Log("[Utilizer] 클라우드 로드 재시도 루틴 완료.");
    }


    // 함수 이름 : WaitForAnchorsOrTimeout
    // 함수 기능 : 앵커가 1개 이상 복원될 때까지 대기.
    //             CreateAndBindAnchor에서 _anchorsReadyFired가 true로 설정되면 즉시 종료.
    //             60초 초과 시 앵커 복원 없이 OnFloorAnchorsReady 강제 발행 (Scene 전환 안전 장치).
    // 입력 파라미터 : 없음
    // 리턴 타입 : IEnumerator
    private IEnumerator WaitForAnchorsOrTimeout()
    {
        const float timeout = 60f;
        float elapsed = 0f;

        while (!_anchorsReadyFired && elapsed < timeout)
        {
            yield return new WaitForSeconds(1f);
            elapsed += 1f;
        }

        if (!_anchorsReadyFired)
        {
            _anchorsReadyFired = true;
            Debug.LogWarning($"[Utilizer] {timeout}초 초과 — 앵커 복원 없이 OnFloorAnchorsReady 강제 발행.");
            OnFloorAnchorsReady?.Invoke();
        }
    }
}

// 최신화 260515
// 스크립트 이름 : AnchorUtilizer.cs
// 스크립트 기능 : Scene2(주변 둘러보기) PersistentRoot에 부착 -> Scene3로 넘어가도 공유받은 Anchor가 유지되도록 함.
//                 1. 해당 층의 floorGroupUuids 설정 시   → LoadUnboundSharedAnchorsAsync(floorGroupUuid) — Meta Cloud
//                              floorGroupUuids 미설정 시 → 로컬 anchors.json → LoadUnboundAnchorsAsync
//                 2. 매 프레임 가장 가까운 앵커 탐색 → 층 이동 감지 및 인접 층 Preload/Unload
//                 3. FindNearestAnchor(worldPos) / GetAnchorByUUID(uuid) 공개 유틸 제공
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
    // =====================================================================================
    // Class Attributes
    // =====================================================================================

    // Singleton — InteractableManager 등 외부에서 접근
    public static AnchorUtilizer Instance;

    // 초기 층(로그인 모달에 입력된 최초 시작 층) 앵커 복원 완료 시 발행되는 event
    // LaunchFlowController_Scene2가 구독하여 Scene3로 전환하는 조건으로 사용
    public event Action OnFloorAnchorsReady;

    [Header("설정")]
    public GameObject anchorPrefab; // Anchor를 시각적으로 쇼잉하는 Prefab.
                                    // AnchorManager.cs와 다른 것을 사용하여, User 모드에서는 최대한 안보이는 것을 사용, Admin 모드에서는 최대한 보이는 것을 사용 권장.
    public Transform centerEyeAnchor; // 사용자의 시야 위치 기준점이 되는 Center Eye에 대한 Camera Rig 연결.

    [Header("디버그 UI (TMP)")]    // Testing 단계에서만 사용 (실사용 시 모두 Empty)
    public TextMeshProUGUI nearestAnchorNameText; // 가장 가까운 AnchorNUM 출력 (사용자 현재 위치)
    public TextMeshProUGUI distanceText;          // 가장 가까운 Anchor와의 거리 출력

    [Header("데이터 로드 경로")]
    private string SavePath => Path.Combine(Application.persistentDataPath, "anchors.json");

    [Header("층별 Group UUID (인덱스 = 층 번호, 0은 미사용)")]
    // 인덱스 1 = 1층, 인덱스 2 = 2층 ... 인덱스 10 = 10층
    // Unity Inspector에서 AnchorManager의 floorGroupUuids[]와 동일한 값으로 맞출 것.
    // 비워두면 해당 층 앵커는 Meta Cloud 복원을 건너뜀 (로컬 json 기반으로만 복원)
    public string[] floorGroupUuids = new string[11]; // 지하 1층 - 10층의 GUID 저장이 가능하나, 지상만 사용할 경우 [0]은 미사용.

    [Header("Anchor 로드 설정")]
    private List<OVRSpatialAnchor> resolvedAnchors = new List<OVRSpatialAnchor>(); // 복원 완료된 Anchor
    private Dictionary<OVRSpatialAnchor, AnchorRecord> anchorMetadata = new Dictionary<OVRSpatialAnchor, AnchorRecord>(); // Record에서 불러오는 메타데이터
    private Dictionary<int, List<OVRSpatialAnchor>> floorAnchors = new Dictionary<int, List<OVRSpatialAnchor>>(); // 각 층의 Anchor 리스트
    private HashSet<int> currentlyLoadedFloors = new HashSet<int>(); // Anchor 복원이 완료된 Floor
    private HashSet<int> floorsCurrentlyLoading = new HashSet<int>(); // 현재 Anchor 복원 중인 Floor

    [Header("층 관리 설정")]
    public int bottomFloor = 1; // 최저 층 설정 (지상만 사용)
    public int topFloor = 10;   // 최고 층 설정

    private int currentFloor = -1; // 현재 층은 로그인 모달에서 Run Time에 입력됨. 초기값은 dummy로 -1 설정.
    private OVRSpatialAnchor lastNearestAnchor = null; // 사용자 위치 파악을 위한 현재 최근접 Anchor.
    private int stableFloorCount = 0;   // 로컬 json 기반의 층 이동 로직에서 사용되는 count.
                                        // 이동한 층에서 Anchor가 이 STABLE_THRESHOLD 개수만큼 감지되면, 그 층 이외의 다른 층(이전에 있었던 층)은 load를 해제함.
                                        // json이 없는 Guest 기기에서는 사용하지 않음.
    private const int STABLE_THRESHOLD = 3; // stableFloorCount가 이 값에 도달하면, 지금 있는 층의 Anchor만 남기고 나머지는 메모리에서 해제.
    public int stairEnterNum_1 = 91; // 아래층으로 이동하는 Trigger Anchor의 AnchorNUM
    public int stairEnterNum_2 = 92; // 위층으로 이동하는 Trigger Anchor의 AnchorNUM

    [Header("SLAM 재시도 설정")]
    // SLAM 기반의 Anchor 복원 재시도 파라미터
    private List<SlamPendingAnchor> pendingLocalizeAnchors = new List<SlamPendingAnchor>(); // 복원 대기 중인 Anchor 목록
    private bool isRetryRoutineRunning = false;
    private const float RETRY_INTERVAL = 1.0f; // 복원 재시도 인터벌 (1.0f = 1초마다)

    // Meta Cloud에서 Anchor 정보를 받아오는 Load 재시도 파라미터
    private readonly HashSet<int> pendingCloudLoadFloors = new HashSet<int>(); // Cloud Load 대기 중인 Anchor 목록
    private bool isCloudRetryRunning = false;
    private const float CLOUD_RETRY_INTERVAL = 3.0f; // Load 재시도 인터벌 (3.0f = 3초마다)

    
    private bool anchorsReadyFired = false; // OnFloorAnchorsReady 중복 발행 방지

    private class SlamPendingAnchor // SLAM 복원 Anchor는 아래 3개 메타데이터를 가짐
    {
        public OVRSpatialAnchor.UnboundAnchor unbound;
        public AnchorRecord record;
        public int floor;
    }



    // =====================================================================================
    // Class Operations
    // =====================================================================================


    // 함수 이름 : Awake
    // 함수 기능 : Singleton 초기화 및 DontDestroyOnLoad 설정(Scene3에서 계속 사용하기 위함)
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
    // 함수 기능 : sceneLoaded 이벤트 구독/해제 - Scene3로 전환 시 centerEyeAnchor 자동 갱신
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnEnable()  => SceneManager.sceneLoaded += OnSceneLoaded;
    private void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;


    // 함수 이름 : OnSceneLoaded
    // 함수 기능 : Scene3 로드 완료 시 Scene3의 Camera.main으로 centerEyeAnchor를 자동으로 추적하여 update.
    //             Scene2 카메라가 파괴되고 Scene3 카메라가 생성된 후에도 추적을 유지하기 위함.
    // 입력 파라미터 : scene(Scene), mode(LoadSceneMode)
    // 리턴 타입 : void
    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (Camera.main != null)
            centerEyeAnchor = Camera.main.transform;
    }


    // 함수 이름 : Start
    // 함수 기능 : 3초 대기 후 Anchor 로드 초기화 시작.
    //             OnFloorAnchorsReady는 Start() 끝이 아닌 첫 Anchor 복원 시 발행 (CreateAndBindAnchor).
    //             Anchor가 60초 내 복원되지 않으면 WaitForAnchorsOrTimeout이 강제 발행.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void (async)
    async void Start()
    {
        await Task.Delay(1000); // Unity/OVR 시스템 초기화 대기
        await InitializeAllAnchors();
        StartCoroutine(WaitForAnchorsOrTimeout());
    }


    // 함수 이름 : Update
    // 함수 기능 : 매 프레임 가장 가까운 Anchor 탐색 → 층 이동 감지
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    void Update()
    {
        UpdateNearestAnchorInfo();
    }



    // =========================================================================
    // Anchor Load 초기화
    // =========================================================================

    // 함수 이름 : GetFloorGroupUuid
    // 함수 기능 : 층 번호에 해당하는 Group UUID 반환. 미설정 또는 파싱 실패 시 Guid.Empty
    // 입력 파라미터 : floor(int)
    // 리턴 타입 : Guid
    private Guid GetFloorGroupUuid(int floor)
    {
        if (floor < 0 || floor >= floorGroupUuids.Length) return Guid.Empty;
        return Guid.TryParse(floorGroupUuids[floor], out Guid g) ? g : Guid.Empty;
    }


    // 함수 이름 : InitializeAllAnchors
    // 함수 기능 : Anchor Load 통합 진입점.
    //             시작 층의 floorGroupUuids 설정 시: Meta Cloud에서 해당 층의 Anchor만 로드.
    //                                     미설정 시: 로컬 anchors.json에서 해당 층의 Anchor 로드 (Host / 오프라인).
    // 입력 파라미터 : 없음
    // 리턴 타입 : Task
    private async Task InitializeAllAnchors()
    {
        int startFloor = AppStateManager.I != null ? AppStateManager.I.initFloor : 1; // 로그인 모달에서 입력된 initFloor(최초 시작 층)를 받아옴 (없으면 강제로 1층으로 설정)
        Guid floorUuid = GetFloorGroupUuid(startFloor);                               // initFloor(=startFloor)의 Anchor 복원을 위한 층 Guid를 받아옴

        Debug.Log($"[Utilizer] Initialize Anchor Load. Starting Floor is {startFloor}F, " +
                  $"Group UUID: {(floorUuid != Guid.Empty ? floorUuid.ToString() : "Not set(Local Fallback)")}");

        // 정상 케이스 - GUID가 있음
        if (floorUuid != Guid.Empty)
        {
            await LoadSharedAnchorsByFloor(startFloor); // 호출.
        }

        // 비정상 케이스 1 - GUID가 없음 -> 로컬 json 탐색
        else
        {
            if (File.Exists(SavePath))
            {
                Debug.Log($"[Utilizer] floorGroupUuids of {startFloor}F is empty. Trying to load from JSON file when you're Host.");
                floorsCurrentlyLoading.Add(startFloor);
                await LoadAnchorsByFloor(startFloor); // 호출.
                floorsCurrentlyLoading.Remove(startFloor);
            }

            // 비정상 케이스 2 - 로컬 json도 없음 -> Anchor Load 불가능.
            else
            {
                Debug.LogWarning("[Utilizer] Empty floorGroupUuids & No local json saved. Unable to load Anchor.");
            }
        }
    }


    // 함수 이름 : LoadSharedAnchorsByFloor
    // 함수 기능 : 지정 층의 Group UUID로 Meta Cloud에서 해당 층의 Shared Spatial Anchor를 로드.
    //             AnchorSharing.IsPlatformReady 대기 후 LoadUnboundSharedAnchorsAsync 호출.
    //             로컬 anchors.json에서 메타데이터를 매핑하여 Anchor 생성.
    // 입력 파라미터 : floor(int)
    // 리턴 타입 : Task
    private async Task LoadSharedAnchorsByFloor(int floor)
    {
        Guid floorUuid = GetFloorGroupUuid(floor); // 층 GUID를 받아옴

        // Error 핸들링
        if (floorUuid == Guid.Empty)
        {
            Debug.LogWarning($"[Utilizer] Group UUID of {floor}F is empty. Unable to load Anchors from Meta Cloud.");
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

        // Platform 초기화 여부에 따른 진행
        if (AnchorSharing.Instance == null || !AnchorSharing.Instance.IsPlatformReady)
            Debug.LogWarning($"[Utilizer] Timeout of Platform Init (10s). Try loading {floor}F.");
        else
            Debug.Log($"[Utilizer] Platform ready. Start loading Anchors of {floor}F Group UUID.");


        // 로컬 JSON에서 해당 층 메타데이터 구성 (AnchorRecord의 UUID를 받아옴)
        Dictionary<string, AnchorRecord> recordLookup = BuildFloorRecordLookup(floor);

        var unboundBuffer = new List<OVRSpatialAnchor.UnboundAnchor>();
        var loadResult = await OVRSpatialAnchor.LoadUnboundSharedAnchorsAsync(floorUuid, unboundBuffer);

        if (!loadResult.Success)
        {
            Debug.LogError($"[Utilizer] Failed to load Anchors of {floor}F from Meta Cloud. State: {loadResult.Status}. Adding to Retry Queue.\n" +
                           "If 'Enhanced Spatial Services' is disabled, Enable it in 'Quest Settings → Developers → Spatial Data'");

            floorsCurrentlyLoading.Remove(floor);
            pendingCloudLoadFloors.Add(floor); // 복원 대기열에 추가
            if (!isCloudRetryRunning) StartCoroutine(RetryCloudLoadRoutine()); // 코루틴 재시도
            return;
        }

        // 비정상 케이스 - Meta 서버가 응답하고 있으나 반환된 Anchor가 없는 경우 -> 재시도.
        if (unboundBuffer.Count == 0)
        {
            Debug.LogWarning($"[Utilizer] None of Shared Spatial Anchors of {floor}F is received. (Group UUID: {floorUuid}). Adding to retry Queue.");
            floorsCurrentlyLoading.Remove(floor); // currentlyLoadedFloors에 추가하지 않아 재시도가 차단되지 않도록 함.
            pendingCloudLoadFloors.Add(floor);

            if (!isCloudRetryRunning) StartCoroutine(RetryCloudLoadRoutine());

            return;
        }

        // 정상 케이스 - Meta 서버가 응답하고 반환된 Anchor도 있음
        // unboundBuffer의 Anchor들을 하나씩 localize.
        Debug.Log($"[Utilizer] {unboundBuffer.Count} of shared spatial anchors of {floor}F loaded. Starting Localize.");

        foreach (var unbound in unboundBuffer)
        {
            // 1. Localize를 실패한 경우
            if (!await unbound.LocalizeAsync(0))
            {
                Debug.LogWarning($"[Utilizer] {floor}층 Localize 실패: {unbound.Uuid}. 재시도 큐 추가.");
                recordLookup.TryGetValue(unbound.Uuid.ToString(), out AnchorRecord failRecord);

                pendingLocalizeAnchors.Add(new SlamPendingAnchor { unbound = unbound, record = failRecord, floor = floor }); // pending 리스트에 추가
                if (!isRetryRoutineRunning) StartCoroutine(RetryLocalizeRoutine()); // Localize 재시도 코루틴 호출.
                continue;
            }
            // 2. Pose(Position, Rotation)를 받아오지 못한 경우
            if (!unbound.TryGetPose(out Pose pose))
            {
                Debug.LogWarning($"[Utilizer] {floor}층 Pose 획득 실패: {unbound.Uuid}");
                continue;
            }

            recordLookup.TryGetValue(unbound.Uuid.ToString(), out AnchorRecord record);
            CreateAndBindAnchor(unbound, pose, record, floor); // 호출 (Anchor 메타데이터 연동, Instantiate)
        }

        currentlyLoadedFloors.Add(floor); // 현재 Anchor가 load 되어있는 층 관리.
        floorsCurrentlyLoading.Remove(floor); // load 예정인 층에서는 삭제
        Debug.Log($"[Utilizer] Succeeded loading Cloud Anchors of {floor}F. (Total {resolvedAnchors.Count} anchors)");
    }


    // 함수 이름 : BuildFloorRecordLookup
    // 함수 기능 : 로컬 anchors.json에서 지정 층의 UUID -> AnchorRecord 딕셔너리를 생성.
    //             클라우드에서 로드된 앵커와 JSON 메타데이터(층/번호/타입)를 mapping할 때 사용.
    // 입력 파라미터 : floor(int) — 0 이하면 전체 층 포함
    // 리턴 타입 : Dictionary<string, AnchorRecord>
    private Dictionary<string, AnchorRecord> BuildFloorRecordLookup(int floor)
    {
        var lookup = new Dictionary<string, AnchorRecord>(); // 로컬 json의 Anchor들 받아올 딕셔너리 생성.

        if (!File.Exists(SavePath)) return lookup;

        // Wrapper를 아용해 각 floorGroups의 anchor UUID들을 받아옴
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
        catch (Exception e) { Debug.LogError($"[Utilizer] Error in loading JSON Metadata: {e.Message}"); }

        return lookup;
    }


    // =========================================================================
    // 층 전환 시스템
    // =========================================================================

    // 함수 이름 : ChangeFloorSystem
    // 함수 기능 : 층 전환 시 호출. floorGroupUuids 설정 층은 Meta Cloud에서 받아옴.
    //             미설정 층은 local Json에서 로드. (Guest 기기는 해당 X)
    //             중복 로드 방지 및 T동 범위(1-10층) 외의 층에 대한 Exception Handling.
    // 입력 파라미터 : targetFloor(int), isPreloadNearby(bool)
    // 리턴 타입 : Task
    private async Task ChangeFloorSystem(int targetFloor, bool isPreloadNearby)
    {
        if (targetFloor < bottomFloor || targetFloor > topFloor) return; // 층이 T동 범위를 벗어나는 경우 종료
        if (currentlyLoadedFloors.Contains(targetFloor) || floorsCurrentlyLoading.Contains(targetFloor)) return; // 층 전환이 아닌 경우 종료

        Debug.Log($"[Utilizer] Start loading Anchors of {targetFloor}F. (Preload: {isPreloadNearby})");

        // 이동할 층의 GUID 설정이 되어있는 경우
        if (GetFloorGroupUuid(targetFloor) != Guid.Empty)
        {
            await LoadSharedAnchorsByFloor(targetFloor); // Shared Spatial Anchor를 받아옴 (Meta Cloud에서)
        }

        // GUID 설정이 되어있지 않은 경우
        else
        {
            floorsCurrentlyLoading.Add(targetFloor);
            await LoadAnchorsByFloor(targetFloor);  // 로컬에 저장된 Json에서 UUID를 매칭하여 Anchor를 받아옴
            floorsCurrentlyLoading.Remove(targetFloor);
        }
    }


    // =========================================================================
    // Anchor Load(복원) - 기기 로컬에 저장된 Anchor들, 로컬 저장 json 기반 (LoadUnboundAnchorsAsync)
    // =========================================================================

    // 함수 이름 : LoadAnchorsByFloor
    // 함수 기능 : 로컬 anchors.json에서 지정 층 UUID를 읽어 기기 내부 Anchor 복원.
    //             floorGroupUuids가 미설정된 층에 대해 사용.
    //             json을 가지고 있는 Host 기기에서만 사용 가능.
    // 입력 파라미터 : floorToLoad(int)
    // 리턴 타입 : Task
    async Task LoadAnchorsByFloor(int floorToLoad)
    {
        if (!File.Exists(SavePath)) return; // json 파일 없을 시 종료 (Guest 기기 대응)

        string json = File.ReadAllText(SavePath);
        AnchorDataWrapper wrapper = JsonUtility.FromJson<AnchorDataWrapper>(json); // Wrapper를 사용해 json에서 Anchor 정보를 받아옴
        if (wrapper?.floorGroups == null) return;

        var targetGroup = wrapper.floorGroups.FirstOrDefault(g => g.floor == floorToLoad); // 전환되는 대상 층을 받아옴
        if (targetGroup == null || targetGroup.anchors == null || targetGroup.anchors.Count == 0)
        {
            currentlyLoadedFloors.Add(floorToLoad);
            return;
        }

        List<Guid> floorUuids = new List<Guid>(); // 해당 층의 GUID를 받아옴
        foreach (var a in targetGroup.anchors)
            if (Guid.TryParse(a.uuid, out Guid guid)) floorUuids.Add(guid);

        const int BatchSize = 50;   // 한 번에 최대 50개씩의 Anchor UUID를 복원할 수 있음 (Meta Anchor 정책 상의 최대 크기)

        for (int i = 0; i < floorUuids.Count; i += BatchSize)
        {
            int count = Math.Min(BatchSize, floorUuids.Count - i);
            var batch = floorUuids.GetRange(i, count);
            var unboundBuffer = new List<OVRSpatialAnchor.UnboundAnchor>(); // 최초에, 모든 Anchor를 unboundBuffer 리스트에 추가.

            await OVRSpatialAnchor.LoadUnboundAnchorsAsync(batch, unboundBuffer);
            if (unboundBuffer.Count == 0) continue; // unboundBuffer에 복원되지 않은 Anchor가 남아있지 않을 때까지.

            foreach (var unbound in unboundBuffer) // 아직 복원되지 않은 unboundBuffer의 Anchor들에 대해서 로컬 복원을 시도.
            {
                // 비정상 케이스 1. Localize가 실패한 경우 (SLAM 실패)
                if (!await unbound.LocalizeAsync(0))
                {
                    Debug.LogWarning($"[Utilizer] Failed to Localize Local Anchor: {unbound.Uuid}. Adding to Retry Queue.");

                    var failRecord = targetGroup.anchors.Find(r => r.uuid == unbound.Uuid.ToString());
                    pendingLocalizeAnchors.Add(new SlamPendingAnchor { unbound = unbound, record = failRecord, floor = floorToLoad }); //pending에 추가 (SLAM 대기)

                    if (!isRetryRoutineRunning) StartCoroutine(RetryLocalizeRoutine()); // Localize 재시도 코루틴 호출.
                    continue;
                }

                // 비정상 케이스 2. Pose를 받아오지 못한 경우(Position, Rotation)
                if (!unbound.TryGetPose(out Pose pose))
                {
                    Debug.LogWarning($"[Utilizer] Failed to get Pose of local anchor: {unbound.Uuid}");
                    continue;
                }

                var record = targetGroup.anchors.Find(r => r.uuid == unbound.Uuid.ToString());
                CreateAndBindAnchor(unbound, pose, record, floorToLoad); // 복원된 Anchor들은 바인딩.
            }
        }

        currentlyLoadedFloors.Add(floorToLoad); // Load 완료된 층 목록에 추가.
        Debug.Log($"[Utilizer] Succedded loading local Anchors of {floorToLoad}F.");
    }


    // =========================================================================
    // 공개 유틸리티
    // InteractableManager에서 사용하기 위해 구현했으나, 둘 다 현재는 사용하고 있지 않음 (Class Diagram에 미반영)
    // =========================================================================

    // 함수 이름 : FindNearestAnchor
    // 함수 기능 : 주어진 월드 좌표에서 가장 가까운 OVRSpatialAnchor 반환.
    //             InteractableManager에서 Hydrant의 Spawn을 위해 상대 좌표 계산에 사용.
    //             !! 최종 ver에서는 3D Hydrant가 CameraRig Offset 기반으로 생성됨 !!
    //                -> 최종 ver에서 미사용.
    // 입력 파라미터 : worldPos(Vector3)
    // 리턴 타입 : OVRSpatialAnchor (없으면 null)
    public OVRSpatialAnchor FindNearestAnchor(Vector3 worldPos)
    {
        OVRSpatialAnchor nearest = null;
        float minDist = float.MaxValue; // 거리값 초기화 (매우 큰 값으로)

        foreach (var anchor in resolvedAnchors) // 현재 복원된 모든 Anchor에 대해서 거리 계산 실시
        {
            if (anchor == null || !anchor.Localized) continue;
            float dist = Vector3.Distance(worldPos, anchor.transform.position); // 각 Anchor의 거리를 재어서
            if (dist < minDist) // 더 거리가 가까운 것을 최신 dist와 anchor로 기록.
            {
                minDist = dist;
                nearest = anchor;
            }
        }
        return nearest; // 모든 Anchor 중 가장 가까운 것의 dist와 anchor를 반환
    }


    // 함수 이름 : GetAnchorByUUID
    // 함수 기능 : UUID 문자열로 복원된 OVRSpatialAnchor를 검색하여 반환.
    //             멀티플레이 시, InteractableManager에서 수신된 HydrantSpawnMessage의 Anchor 기준점 복원에 사용.
    //             !! 최종 ver에서는 3D Hydrant가 CameraRig Offset 기반으로 생성되고, Player 간에 3D Obj 공유를 사용하지 않음 !!
    //                -> 최종 ver에서 미사용.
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
    // 함수 기능 : 매 프레임 사용자와 가장 가까운 Anchor 탐색.
    //             층 변경 감지, stableFloorCount 기반 타 층 Unload,
    //             계단 Anchor 접근 시 인접 층 Preload.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void UpdateNearestAnchorInfo()
    {
        if (resolvedAnchors.Count == 0 || centerEyeAnchor == null) return;

        OVRSpatialAnchor nearestAnchor = null;
        float minDistance = float.MaxValue; // 거리값 초기화 (매우 큰 값으로)

        for (int i = resolvedAnchors.Count - 1; i >= 0; i--) // 현재 복원된 모든 Anchor에 대해서 거리 계산 실시
        {
            var anchor = resolvedAnchors[i];
            if (anchor == null || anchor.gameObject == null || !anchor.Localized) continue;

            float dist = Vector3.Distance(centerEyeAnchor.position, anchor.transform.position); // 각 Anchor의 거리를 재어서
            if (dist < minDistance) // 더 거리가 가까운 것을 최신 dist와 anchor로 사용.
            {
                minDistance = dist;
                nearestAnchor = anchor;
            }
        }

        if (nearestAnchor == null) return;

        // Testing 시 현재 위치(nearestAnchor)를 디버그 UI에 출력하기 위한 기능.
        // Host 기기에서만 사용 가능함(AnchorRecord, json을 가지고 있음)
        bool hasRecord = anchorMetadata.TryGetValue(nearestAnchor, out AnchorRecord record); // 

        if (hasRecord)
        {
            if (nearestAnchorNameText != null)
                nearestAnchorNameText.text = $"Nearest: {record.anchorNUM} ({record.floor}F)";
            if (distanceText != null)
                distanceText.text = $"Distance: {minDistance:F2}m";
        }


        // 실제 사용 시 현재 위치(nearestAnchor)를 Server로 전송하기 위한 기능.

        // 1) 현재 위치를 UUID로 서버에 전송하는 기능 - Host, Guest 모두 사용 가능함.
        // 2) 층 이동 로직 - Host 기기는 local json 기반으로 계단 인식 및 위치 전송 가능, Host와 Guest 모두 Server의 Next GUID 신호를 통해(LoadFloorByGroupGuid)로 층 전환 처리 가능

        // Host, Guest 기기 둘 다 사용 가능함.
        if (nearestAnchor != lastNearestAnchor)
        {
            lastNearestAnchor = nearestAnchor;

            // 1) 현재 위치 UUID를 서버로 전송 (Host, Guest 공통)
            ServerManager.Instance?.RefreshLocation(nearestAnchor.Uuid.ToString());

            // 2. 층 변경 감지 (Host 기기(record 있음)에서만 가능)
            // Host 기기의 경우 사전에 Unity Inspector에서 설정한, 계단 인접 AnchorNUM에 관해 수행하는 것. 실제 서버 연결 시에는 사용하지 않음.
            // Guest 기기는 서버의 next guid 신호(LoadFloorByGroupGuid)로 층 전환 처리
            if (hasRecord)
            {
                if (record.floor != currentFloor)
                {
                    currentFloor = record.floor;
                    stableFloorCount = 0;
                    Debug.Log($"[Utilizer] Floor changed to {currentFloor}F. Reset StableCount.");
                }
                else
                {
                    stableFloorCount++;
                    if (stableFloorCount >= STABLE_THRESHOLD && currentlyLoadedFloors.Count > 1) // 이동한 층의 Anchor가 STABLE_THRESHOLD번 감지되었을 때, 이전 층은 Unload.
                        UnloadOtherFloors(currentFloor);
                }
            }
        }

        // 계단 Anchor 접근 시 사전 로드 (Host 기기에서만 가능)
        // 사전에 Unity Inspector에서 설정한, 계단 인접 AnchorNUM에 관해 수행하는 것. 실제 서버 연결 시에는 사용하지 않음.
        if (hasRecord && minDistance < 1.5f)
        {
            if (record.anchorNUM == stairEnterNum_1)
                _ = ChangeFloorSystem(record.floor - 1, true);
            else if (record.anchorNUM == stairEnterNum_2)
                _ = ChangeFloorSystem(record.floor + 1, true);
        }
    }



    // 함수 이름 : LoadFloorByGroupGuid
    // 함수 기능 : ServerManager가 서버의 loc.py의 "next guid" 필드를 수신했을 때 호출됨.
    //             floorGroupUuids[]에서 Group UUID에 해당하는 층 번호를 찾아 currentFloor 업데이트 후
    //             LoadFloorThenScheduleUnload 실행 (새 층 로드 → 5초 후 이전 층 언로드).
    //             Host/Guest 공통 사용 — Guest 기기의 서버 주도 층 전환 진입점.
    // 입력 파라미터 : groupGuid(string) — loc.py가 전송한 다음 층의 Group UUID
    // 리턴 타입 : void
    public void LoadFloorByGroupGuid(string groupGuid)
    {
        if (string.IsNullOrEmpty(groupGuid)) return;

        for (int floor = 0; floor < floorGroupUuids.Length; floor++) // 서버가 전송한 층의 GUID와 대조
        {
            if (string.Equals(floorGroupUuids[floor], groupGuid, StringComparison.OrdinalIgnoreCase))
            {
                Debug.Log($"[Utilizer] next guid -> Start loading Anchors of {floor}F.");
                int prevFloor = currentFloor; // 층 정보를 변경
                currentFloor = floor;
                _ = LoadFloorThenScheduleUnload(floor, prevFloor); // 호출. 새 층 load 완료 후 이전 층 Anchor Unload.
                return;
            }
        }

        Debug.LogWarning($"[Utilizer] No floor of GUID equls to Server's next guid message [{groupGuid}]. Check the floorGroupUuids in Unity Inspector.");
    }


    // 함수 이름 : LoadFloorThenScheduleUnload
    // 함수 기능 : 새 층 로드 완료 후 5초 대기 → 이전 층의 Anchor 언로드. Host/Guest 공통 사용.
    //             5초 딜레이는 새 층 SLAM 안정화 및 다중 플레이어 타이밍 차이를 허용하기 위함.
    // 입력 파라미터 : targetFloor(int), prevFloor(int)
    // 리턴 타입 : Task
    private async Task LoadFloorThenScheduleUnload(int targetFloor, int prevFloor)
    {
        await ChangeFloorSystem(targetFloor, false);
        if (prevFloor >= 0 && prevFloor != targetFloor)
        {
            await Task.Delay(5000); // 5초 딜레이
            UnloadFloor(prevFloor); // 호출. 이전 층 Unload.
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
            UnloadFloor(floor); // 호출. Unload.

        stableFloorCount = 0;
        Debug.Log($"[Utilizer] Succeeded unloading all floor anchors except current {keepFloor}F.");
    }


    // 함수 이름 : UnloadFloor
    // 함수 기능 : Anchor Unload 핵심 로직.
    //             지정 층의 모든 Anchor 오브젝트 파괴 및 메모리 정리.
    //             Host/Guest 공통 사용 (floorAnchors[floor] 기반이므로 record 유무와 무관하게 동작)
    // 입력 파라미터 : floor(int)
    // 리턴 타입 : void
    private void UnloadFloor(int floor)
    {
        if (!floorAnchors.ContainsKey(floor)) return;

        foreach (var anchor in floorAnchors[floor]) // unload 대상 floor의 모든 Anchor에 대해
        {
            if (anchor == null) continue; // 없어질 때까지 지속.
            anchorMetadata.Remove(anchor); // Metadata 삭제
            resolvedAnchors.Remove(anchor); // Resolved 리스트에서 삭제
            Destroy(anchor.gameObject); // 메모리에서 해제
        }

        floorAnchors.Remove(floor);
        currentlyLoadedFloors.Remove(floor);
        pendingLocalizeAnchors.RemoveAll(p => p.floor == floor);

        Debug.Log($"[Utilizer] Succedded unloading all anchors in {floor}F.");
    }


    // 함수 이름 : CreateAndBindAnchor
    // 함수 기능 : UnboundAnchor를 Pose 위치에 Instantiate하고 OVRSpatialAnchor에 BindTo.
    //             floorAnchors[floor]에 등록하여 Host/Guest 공통으로 층별 언로드 가능.
    //             AnchorRecord 메타데이터를 TMP 텍스트에 반영 (이건 record가 있는 Host 기기만. 어차피 실사용 시의 AnchorPrefab은 TMP_Text를 포함하지 않음)
    // 입력 파라미터 : unbound(UnboundAnchor), pose(Pose), record(AnchorRecord), floor(int)
    // 리턴 타입 : void
    private void CreateAndBindAnchor(OVRSpatialAnchor.UnboundAnchor unbound, Pose pose, AnchorRecord record, int floor)
    {
        GameObject obj = Instantiate(anchorPrefab, pose.position, pose.rotation); // Prefab에 연결, Position과 Rotation을 적용.
        DontDestroyOnLoad(obj); // Scene3로 전환 후에도 Anchor Prefab은 유지함.
        OVRSpatialAnchor sa = obj.AddComponent<OVRSpatialAnchor>(); // GameObject에 Spatial Anchor 컴포넌트를 추가하여 Anchor화 시킴.
        unbound.BindTo(sa);
        resolvedAnchors.Add(sa);

        // 첫 Anchor 복원 시 OnFloorAnchorsReady 발행: Scene2 -> Scene3 전환 조건 달성
        if (!anchorsReadyFired)
        {
            anchorsReadyFired = true;
            Debug.Log("[Utilizer] Initial Anchor load succeeded - Invoke OnFloorAnchorsReady().");
            OnFloorAnchorsReady?.Invoke();
        }

        // 대상 층의 floorAnchors에 Instantiate 된 Anchor 오브젝트를 추가.
        if (!floorAnchors.ContainsKey(floor))
            floorAnchors[floor] = new List<OVRSpatialAnchor>();
        floorAnchors[floor].Add(sa);

        // Host 기기에서 사용 (Record대로 저장된 json 파일이 로컬에 있는 경우)
        if (record != null)
        {
            anchorMetadata[sa] = record;

            Transform numTf = obj.transform.Find("Canvas/Text (TMP)_NUM"); // AnchorNUM을 표시하는 TMP_Text를 찾아 AnchorNUM 표시
            if (numTf != null)
            {
                var numText = numTf.GetComponent<TextMeshProUGUI>();
                if (numText != null) numText.text = record.anchorNUM.ToString();
            }

            Transform xyzTf = obj.transform.Find("Canvas/Text (TMP)_XYZ"); // XYZ 좌표를 표시하는 TMP_Text를 찾아 상대좌표(Position) 표시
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
    // 함수 기능 : LocalizeAsync 실패한 local Anchor들을 RETRY_INTERVAL마다 재시도하는 코루틴
    // 입력 파라미터 : 없음
    // 리턴 타입 : IEnumerator
    private IEnumerator RetryLocalizeRoutine()
    {
        isRetryRoutineRunning = true;
        Debug.Log("[Utilizer] Start Localizing Retry Coroutine.");

        while (pendingLocalizeAnchors.Count > 0) // Pending 리스트에 Anchor가 남아있는 경우에 반복됨.
        {
            yield return new WaitForSeconds(RETRY_INTERVAL);

            for (int i = pendingLocalizeAnchors.Count - 1; i >= 0; i--)
            {
                var pending = pendingLocalizeAnchors[i];
                var task = pending.unbound.LocalizeAsync(); // LocalizeAsync()
                yield return new WaitUntil(() => task.IsCompleted);

                if (task.GetResult() && pending.unbound.TryGetPose(out Pose retryPose)) // Localize 및 Pose 복원까지 성공한 경우
                {
                    Debug.Log($"[Utilizer] Succeeded Retry Localization: {pending.unbound.Uuid}");
                    CreateAndBindAnchor(pending.unbound, retryPose, pending.record, pending.floor); // Anchor를 바인딩.
                    pendingLocalizeAnchors.RemoveAt(i); // Pending 리스트에서는 삭제.
                }
            }
        }

        isRetryRoutineRunning = false;
        Debug.Log("[Utilizer] All pending anchors succeeded Localization.");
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
        Debug.Log("[Utilizer] Starting Coroutine of Loading Anchors from Meta Cloud.");

        while (pendingCloudLoadFloors.Count > 0) // Pending 리스트에 Anchor가 남아있는 경우에 반복됨.
        {
            yield return new WaitForSeconds(CLOUD_RETRY_INTERVAL);

            var floorsToRetry = new List<int>(pendingCloudLoadFloors);
            pendingCloudLoadFloors.Clear();

            foreach (int floor in floorsToRetry)
            {
                floorsCurrentlyLoading.Remove(floor); // 재진입 허용 (currentlyLoadedFloors는 유지)
                var task = LoadSharedAnchorsByFloor(floor); // LoadSharedAnchorsByFloor()
                yield return new WaitUntil(() => task.IsCompleted);
            }
        }

        isCloudRetryRunning = false;
        Debug.Log("[Utilizer] Done Coroutine of Loading Anchors from Meta Cloud.");
    }


    // 함수 이름 : WaitForAnchorsOrTimeout
    // 함수 기능 : Anchor가 1개 이상 복원될 때까지 대기.
    //             CreateAndBindAnchor에서 anchorsReadyFired가 true로 설정되면 즉시 종료.
    //             60초 초과 시 Anchor 복원 없이 OnFloorAnchorsReady 강제 발행 (Scene 전환 안전 장치).
    // 입력 파라미터 : 없음
    // 리턴 타입 : IEnumerator
    private IEnumerator WaitForAnchorsOrTimeout()
    {
        const float timeout = 60f; // 최대 60초까지 대기
        float elapsed = 0f; // 타이머 초기화

        while (!anchorsReadyFired && elapsed < timeout)
        {
            yield return new WaitForSeconds(1f);
            elapsed += 1f;
        }

        if (!anchorsReadyFired) // Anchor 복원 실패. Skip하고 넘어감. (Scene3로 넘어갈 수 있도록)
        {
            anchorsReadyFired = true;
            Debug.LogWarning($"[Utilizer] Warning! Exceeded {timeout} seconds trying anchor localization - Skipping Anchor localization. Invoke OnFloorAnchorsReady().");
            OnFloorAnchorsReady?.Invoke();
        }
    }
}

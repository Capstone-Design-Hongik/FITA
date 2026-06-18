// 최신화 260509
// 스크립트 이름 : AnchorManager.cs
// 스크립트 기능 : 관리자 모드(Scene_Admin) 전용.
//                 1. 컨트롤러로 Spatial Anchor 생성·저장·삭제
//                 2. anchors.json 관리
//                 3. 저장된 앵커를 층별 Group UUID로 Meta Cloud에 공유 및 서버 DB 등록.
// 입력 파라미터 : anchorPrefab, controllerTransform, centerEyeAnchor, inputCanvas,
//                 anchorNUMInputField, virtualKeyboard, floorGroupUuids[]

using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using System.Threading.Tasks;
using TMPro;
using System.Linq;

public class AnchorManager : MonoBehaviour
{
    // =====================================================================================
    // Class Attributes
    // =====================================================================================

    public static AnchorManager Instance { get; private set; } // Singleton. 인스턴스를 하나만 생성.

    [Header("설정")]
    public GameObject anchorPrefab; // 앵커를 시각화하는 Prefab (Unity Inspector에서 드래그앤드랍)
                                    // AnchorUtilizer.cs와는 다른 Prefab을 사용하여, Admin 모드에서는 최대한 보이는 것을 사용, User 모드에서는 최대한 안보이는 것을 사용 권장.
    public Transform controllerTransform; // 앵커 생성 시 위치. 오른쪽 컨트롤러(RTouch)의 Transform 연결

    [Header("데이터 관리")]
    private List<OVRSpatialAnchor> createdAnchors = new List<OVRSpatialAnchor>(); // 생성된 앵커 리스트

    [Header("json 저장 경로")]
    private string SavePath => Path.Combine(Application.persistentDataPath, "anchors.json"); // Meta Quest 기기 내 anchors.json 저장 위치

    [Header("UI & Keyboard")]
    public Transform centerEyeAnchor; // Keyboard를 띄울 기준점 (사용자 시선으로부터 offset)
    public GameObject inputCanvas; // AnchorNUM 입력 필드의 Parent Canvas
    public TMP_InputField anchorNUMInputField; // AnchorNUM 입력 필드
    public OVRVirtualKeyboard virtualKeyboard; // 가상 키보드
    private OVRSpatialAnchor pendingAnchor; // 생성 직후, 메타데이터(AnchorNUM) 입력 대기 중인 Anchor
    private Dictionary<OVRSpatialAnchor, string> anchorNames = new Dictionary<OVRSpatialAnchor, string>();

    [Header("기본 메타데이터")]
    // 아래 수치들은 Unity Inspector에서 변경.
    // currentFloor의 경우 로그인 모달에 입력된 값에 따라 Run Time에 변경됨.
    public int currentFloor = 1; // 설치된 Anchor의 층
    public string currentRoomId = "T501_1"; // 설치된 Anchor가 위치한 Room의 ID
    public string currentAnchorTYPE = "way"; // 설치된 Anchor의 사전정의된 Type (화재 확산 알고리즘에 사용)
    public string currentFireDt = null; // 현재 Anchor의 발화 여부 (백엔드 연산을 통해서만 사용됨)

    [Header("층별 Group UUID (인덱스 = 층 번호, 0은 미사용)")]
    // 인덱스 1 = 1층, 인덱스 2 = 2층 ... 인덱스 10 = 10층
    // Unity Inspector에서 AnchorUtilizer의 floorGroupUuids[]와 동일한 값으로 맞출 것.
    // 비워두면 해당 층 앵커는 Meta Cloud 공유를 건너뜀 (로컬 저장만 수행)
    public string[] floorGroupUuids = new string[11];

    [Header("Run Time State")]
    private bool isUIOpening = false;


    // =====================================================================================
    // Class Operations
    // =====================================================================================

    // 함수 이름 : GetFloorGroupUuid
    // 함수 기능 : 층 번호에 해당하는 Group UUID 반환. 미설정 또는 파싱 실패 시 Guid.Empty
    // 입력 파라미터 : floor(int)
    // 리턴 타입 : Guid
    private Guid GetFloorGroupUuid(int floor)
    {
        if (floor < 0 || floor >= floorGroupUuids.Length) return Guid.Empty;
        return Guid.TryParse(floorGroupUuids[floor], out Guid g) ? g : Guid.Empty;
    }


    // 함수 이름 : Awake
    // 함수 기능 : Singleton 초기화
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void Awake()
    {
        if (Instance == null) Instance = this;
        else Destroy(gameObject);
    }


    // 함수 이름 : GetCreatedAnchors
    // 함수 기능 : 현재 씬에서 생성된 앵커 목록 반환 (외부 접근용)
    // 입력 파라미터 : 없음
    // 리턴 타입 : List<OVRSpatialAnchor>
    public List<OVRSpatialAnchor> GetCreatedAnchors() => createdAnchors;


    // 함수 이름 : Start
    // 함수 기능 : 앱 시작 시 저장된 앵커 복원
    // 입력 파라미터 : 없음
    // 리턴 타입 : void (async)
    async void Start()
    {
        await Task.Delay(1000); // 시작 1초 후 복원 시작

        // Scene_Admin 로그인 시 입력한 층을 currentFloor에 적용 (Inspector 기본값 덮어쓰기)
        if (AppStateManager.I != null && AppStateManager.I.initFloor > 0)
            currentFloor = AppStateManager.I.initFloor;
        
        await InitializeOculusPlatformAsync(); // Oculus Platform 초기화
        await LoadAndResolveAnchorsAsync();    // Anchor 로드
        await CheckAndRenewExpiringAnchors();  // Meta Cloud 저장 기한 최신화 (30일마다 Meta Cloud에서 Anchor가 삭제되기 때문)
    }


    // 함수 이름 : InitializeOculusPlatformAsync
    // 함수 기능 : ShareAsync 호출 전 Oculus Platform SDK 초기화.
    //             AnchorSharing이 없는 Scene_Admin에서 ShareAsync를 사용하기 위해 필요.
    // 입력 파라미터 : 없음
    // 리턴 타입 : Task
    private Task InitializeOculusPlatformAsync()
    {
        var tcs = new TaskCompletionSource<bool>();

        Oculus.Platform.Core.AsyncInitialize().OnComplete(msg =>
        {
            if (msg.IsError)
                Debug.LogError($"[AnchorManager] Failed to Initialize Oculus Platform: {msg.GetError().Message}");
            else
                Debug.Log("[AnchorManager] Succeeded Initializing Oculus Platform.");
            tcs.SetResult(!msg.IsError);
        });

        return tcs.Task;
    }


    // 함수 이름 : Update
    // 함수 기능 : 컨트롤러 입력으로 앵커 생성·삭제·저장
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    void Update()
    {
        if (OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch)) // 컨트롤러 트리거 버튼(검지): Anchor 생성
            _ = CreateAnchorAsync();

        if (OVRInput.GetDown(OVRInput.Button.PrimaryHandTrigger, OVRInput.Controller.RTouch)) // 컨트롤러 중지 버튼: Anchor 삭제
            _ = DeleteNearbyAnchorAsync();

        if (OVRInput.GetDown(OVRInput.Button.Two, OVRInput.Controller.RTouch)) // 컨트롤러 B 버튼: 현재까지 생성된 모든 Anchor를 json에 명시적으로 저장
        {
            SaveAllAnchorsToJson();       // 1. Meta Cloud에 모두 등록
            ShareAndRegisterAllAnchors(); // 2. json에 모두 저장
            Vibrate(0.5f); // 진동 피드백
        }
    }


    // 함수 이름 : CreateAnchorAsync
    // 함수 기능 : Anchor 생성 세부 로직.
    //             컨트롤러 위치에 Spatial Anchor 생성 후 기기에 저장.
    //             저장 성공 시 Group UUID로 Meta Cloud 공유 + 서버 DB 등록.
    // 입력 파라미터 : 없음
    // 리턴 타입 : Task
    async Task CreateAnchorAsync()
    {
        Vector3 pos = controllerTransform.position; // 오른손 Controller의 위치를 받아옴
        Quaternion rot = Quaternion.Euler(0, controllerTransform.eulerAngles.y, 0); // 오른손 Controller의 회전값을 받아옴

        GameObject anchorObj = Instantiate(anchorPrefab, pos, rot); // 새로운 Anchor Object가 담길 틀 생성
        OVRSpatialAnchor spatialAnchor = anchorObj.AddComponent<OVRSpatialAnchor>(); // 해당 틀 안에 Spatial Anchor Component 추가 (Anchor화 시킴)

        while (!spatialAnchor.Created) await Task.Yield();

        bool isSuccess = await spatialAnchor.SaveAnchorAsync(); // 생성 완료 후 Save Anchor

        if (isSuccess) // Anchor 생성 완료했을 시
        {
            createdAnchors.Add(spatialAnchor); // createdAnchors 리스트에 추가
            pendingAnchor = spatialAnchor;     // pendingAnchor에 추가 (anchorNUM 메타데이터 입력 대기 중)
            Debug.Log($"[AnchorManager] Succeeded Anchor Creation: {spatialAnchor.Uuid}");

            // 앵커 저장 성공 시 Meta Cloud에 공유, WebSocket을 활용하여 서버 DB에 등록
            Vector3 p = spatialAnchor.transform.position;
            Quaternion r = spatialAnchor.transform.rotation;

            AnchorRecord record = new AnchorRecord // Anchor 메타데이터를 사전 정의한 DB Schema
            {
                uuid       = spatialAnchor.Uuid.ToString(),
                floor      = currentFloor,
                roomId     = currentRoomId,
                anchorTYPE = currentAnchorTYPE,
                FireDt     = currentFireDt ?? "N",
                posX = p.x, posY = p.y, posZ = p.z,
                rotX = r.x, rotY = r.y, rotZ = r.z, rotW = r.w
            };
            _ = ShareAndRegisterAnchorAsync(spatialAnchor, record); // Meta Cloud 공유 및 서버 DB 등록 세부 로직.

            // 검지 트리거에서 손을 뗄 때까지 대기
            while (OVRInput.Get(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch))
                await Task.Yield();

            ShowInputUI(pos);
            Vibrate(0.5f);
        }

        else // Anchor 생성 실패했을 시
        {
            Debug.LogError("[AnchorManager] Failed to save Spatial Anchor.");
            Destroy(anchorObj); // Leakage 방지: 생성 시도하던 Anchor를 파괴
        }
    }


    // 함수 이름 : ShareAndRegisterAnchorAsync
    // 함수 기능 : Spatial Anchor의 Meta Cloud 및 서버 DB 공유 세부 로직.
    //             단일 앵커를 해당 층(record.floor)의 Group UUID로 Meta Cloud 공유 후 서버 DB에 등록.
    //             공유 성공 시 record.lastSharedAt 갱신 + JSON 저장.
    //             해당 층의 floorGroupUuids가 비어있어도 서버 DB 등록은 수행.
    // 입력 파라미터 : anchor(OVRSpatialAnchor), record(AnchorRecord)
    // 리턴 타입 : Task
    private async Task ShareAndRegisterAnchorAsync(OVRSpatialAnchor anchor, AnchorRecord record)
    {
        Guid floorUuid = GetFloorGroupUuid(record.floor); // 로그인 모달에서 입력했던 현재 층(floor)의 GUID를 받아옴

        // 1. Meta Cloud에 Anchor 등록 분기
        if (floorUuid != Guid.Empty) // 정상적인 Case (해당 층의 GUID가 설정되어 있음)
        {
            bool shared = await ShareAnchorToGroupAsync(anchor, floorUuid); // GUID 기반으로 Meta Cloud에 Anchor를 공유
            if (shared)
            {
                record.lastSharedAt = DateTime.UtcNow.ToString("o"); // 마지막 갱신 시점을 현 시점으로 업데이트.
                SaveAllAnchorsToJson();
            }
        }
        else // 비정상 Case (GUID 미설정)
            Debug.Log($"[AnchorManager] No floorGroupUuids are set about floor {record.floor}. Try adding Anchor on Server DB only.");

        // 2. 서버 DB에 Anchor 등록 분기
        if (WebSocketManager.Instance != null) // 정상적인 Case (WebSocket 연결되어 있음)
            WebSocketManager.Instance.RegisterAnchorToServer(record); // 서버 DV에 등록

        else // 비정상 Case (WebSocket 미연결)
            Debug.LogWarning("[AnchorManager] No WebSocketManager connected. Skip adding Anchor on Server DB.");
    }


    // 함수 이름 : ShareAndRegisterAllAnchors
    // 함수 기능 : 컨트롤러 B 버튼이 눌렸을 때 수행하는, Anchor 전체 등록 로직
    //             현재 씬의 모든 앵커를 Group UUID로 일괄 공유하고 서버 DB에 등록.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void (async)
    public async void ShareAndRegisterAllAnchors()
    {
        // 설치한 Anchor가 없는 경우
        if (createdAnchors.Count == 0)
        {
            Debug.Log("[AnchorManager] No Anchors to Enroll.");
            return;
        }

        // 설치한 Anchor가 있는 경우
        Debug.Log($"[AnchorManager] {createdAnchors.Count}개 앵커 일괄 공유 및 서버 등록 시작.");

        // 1. JSON에서 각 Anchor 레코드의 메타데이터를 받아옴
        Dictionary<string, AnchorRecord> existingLookup = new Dictionary<string, AnchorRecord>();
        if (File.Exists(SavePath))
        {
            try
            {
                AnchorDataWrapper wrapper = JsonUtility.FromJson<AnchorDataWrapper>(File.ReadAllText(SavePath));
                if (wrapper?.floorGroups != null)
                    foreach (var grp in wrapper.floorGroups)
                        foreach (var rec in grp.anchors)
                            if (!string.IsNullOrEmpty(rec.uuid))
                                existingLookup[rec.uuid] = rec;
            }
            catch (Exception e) { Debug.LogError($"[AnchorManager] Error in loading JSON: {e.Message}"); }
        }

        // 2. 각 Anchor의 Position, Rotation 값을 받아옴
        foreach (var anchor in createdAnchors)
        {
            if (anchor == null) continue;
            string uuidStr = anchor.Uuid.ToString();

            AnchorRecord record;
            if (existingLookup.TryGetValue(uuidStr, out AnchorRecord existing))
            {
                // 기존 레코드의 메타데이터 보존, 위치 정보 갱신
                Vector3 p = anchor.transform.position;
                Quaternion r = anchor.transform.rotation;
                existing.posX = p.x; existing.posY = p.y; existing.posZ = p.z;
                existing.rotX = r.x; existing.rotY = r.y; existing.rotZ = r.z; existing.rotW = r.w;
                record = existing;
            }
            else
            {
                Vector3 p = anchor.transform.position;
                Quaternion r = anchor.transform.rotation;
                record = new AnchorRecord
                {
                    uuid       = uuidStr,
                    floor      = currentFloor,
                    roomId     = currentRoomId,
                    anchorTYPE = currentAnchorTYPE,
                    FireDt     = currentFireDt ?? "N",
                    posX = p.x, posY = p.y, posZ = p.z,
                    rotX = r.x, rotY = r.y, rotZ = r.z, rotW = r.w
                };
            }

            // Meta Cloud 및 서버 DB에 공유
            await ShareAndRegisterAnchorAsync(anchor, record);
        }
        Debug.Log("[AnchorManager] All Anchors are share to Meta Cloud and Server DB.");
    }


    // 함수 이름 : ShareAnchorToGroupAsync
    // 함수 기능 : ShareAndRegisterAnchorAsync에서 호출됨. GUID 기반으로 Meta Cloud에 Anchor를 공유하는 세부 로직.
    //             OVRSpatialAnchor 1개를 지정된 Group UUID로 Meta Cloud에 공유.
    //             같은 Group UUID를 가진 모든 기기가 LoadUnboundSharedAnchorsAsync로 로드 가능.
    //             Failure_SpaceCloudStorageDisabled 발생 시 Meta Quest 기기 설정에서 Enhanced Spatial Services 활성화 안내 출력.
    // 입력 파라미터 : anchor(OVRSpatialAnchor), groupUuid(Guid)
    // 리턴 타입 : Task<bool> — 공유 성공 시 true, 실패 시 false
    private async Task<bool> ShareAnchorToGroupAsync(OVRSpatialAnchor anchor, Guid groupUuid)
    {
        if (groupUuid == Guid.Empty)
        {
            Debug.LogError("[AnchorManager] Empty Group Uuid. Unable to share.");
            return false;
        }

        var result = await anchor.ShareAsync(groupUuid);

        if (result.Success)
        {
            Debug.Log($"[AnchorManager] Succeeded sharing Group UUID: {anchor.Uuid} → Group {groupUuid}");
            return true;
        }
        else
        {
            Debug.LogError($"[AnchorManager] Failed to share Anchor: {anchor.Uuid}, State: {result.Status}\n" +
                           "If 'Enhanced Spatial Services' is disabled, Enable it in 'Quest Settings → Developers → Spatial Data'");
            return false;
        }
    }


    // 함수 이름 : ShowInputUI
    // 함수 기능 : 앵커 생성 후 anchorNUM을 입력하는 Canvas UI 및 가상 키보드 표시
    // 입력 파라미터 : anchorPosition(Vector3)
    // 리턴 타입 : void
    void ShowInputUI(Vector3 anchorPosition)
    {
        isUIOpening = true;

        Transform camTransform = centerEyeAnchor; // Offset 기준점이 될 사용자 시야 위치를 받아옴
        if (camTransform == null) camTransform = Camera.main.transform;

        // 1. Input Canvas 활성화
        inputCanvas.transform.position = anchorPosition + Vector3.up * 0.4f; // Anchor 위로 40cm 높은 곳에 생성하기.
        inputCanvas.transform.LookAt(camTransform); // 카메라를 정면으로 똑바로 쳐다보도록 회전시키기.
        inputCanvas.transform.Rotate(0, 180, 0); // 카메라 정면 회전만 시키면 Canvas 반대면이 보이므로, Y로 180도 뒤집어줘야 함
        inputCanvas.SetActive(true); // 활성화

        // 2. 가상 키보드 활성화
        if (virtualKeyboard != null)
        {
            virtualKeyboard.gameObject.SetActive(true);

            Vector3 forward = camTransform.forward; // 카메라를 쳐다보는 방향으로 회전
            forward.y = 0;
            forward.Normalize();

            Vector3 targetPos = camTransform.position + (forward * 0.4f) + (Vector3.up * -0.5f); // 키보드 생성 위치 갱신. 사용자 카메라의 앞 40cm, 아래 50cm.
            virtualKeyboard.transform.position = targetPos;
            virtualKeyboard.transform.LookAt(new Vector3(camTransform.position.x, targetPos.y, camTransform.position.z)); // 해당 위치에 가상키보드 생성
            virtualKeyboard.transform.Rotate(65f, 180f, 0f); // 타자치기 용이하도록 x=65 회전, 키보드의 뒷면이 보이지 않도록 y=180 회전
            virtualKeyboard.transform.localScale = Vector3.one * 0.4f; // Default 상태의 키보드가 너무 커서, 0.4배로 Scaling
        }

        anchorNUMInputField.text = ""; // 입력내용은 기본적으로 NULL
        anchorNUMInputField.ActivateInputField(); // 입력 필드에 사용자의 입력을 Run Time에 받음
        Invoke(nameof(ResetUIOpeningFlag), 0.5f);
    }

    void ResetUIOpeningFlag() => isUIOpening = false;


    // 함수 이름 : OnInputComplete
    // 함수 기능 : 가상 키보드 Enter 이벤트에 연결
    //             Enter가 발생하면 .json의 anchorNUM 메타데이터에 입력 내용을 텍스트로 반영하여 저장함.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public void OnInputComplete()
    {
        if (isUIOpening) return; // 입력 도중에 발생하지 않도록 예방.

        if (pendingAnchor != null)
        {
            // 사용자가 InputField에 입력한 텍스트 값을 받아옴 (anchorNUM)
            string finalName = anchorNUMInputField.text;

            // 기본값 0
            if (string.IsNullOrEmpty(finalName)) finalName = "0";
            anchorNames[pendingAnchor] = finalName;

            // 사용자가 입력한 값을 Anchor Prefab의 Text Field에 적용
            // -> 입력된 anchorNUM을 Anchor 위에 함께 띄워서 보여줌.
            Transform numTf = pendingAnchor.transform.Find("Canvas/Text (TMP)_NUM");
            if (numTf != null)
            {
                TextMeshProUGUI numText = numTf.GetComponent<TextMeshProUGUI>();
                if (numText != null) numText.text = finalName;
            }

            // anchor가 설치된 상대좌표값 X,Y,Z를 Anchor 위에 함께 띄워서 보여줌.
            Transform xyzTf = pendingAnchor.transform.Find("Canvas/Text (TMP)_XYZ");
            if (xyzTf != null)
            {
                TextMeshProUGUI xyzText = xyzTf.GetComponent<TextMeshProUGUI>();
                if (xyzText != null)
                {
                    Vector3 p = pendingAnchor.transform.position;
                    xyzText.text = $"X: {p.x:F2}\nY: {p.y:F2}\nZ: {p.z:F2}";
                }
            }

            SaveAllAnchorsToJson(); // Anchor 저장
            Debug.Log($"[AnchorManager] anchorNUM 부여 완료: {finalName}");
        }

        inputCanvas.SetActive(false); // Input Canvas 다시 비활성화.
        virtualKeyboard.gameObject.SetActive(false); // 가상 키보드 다시 비활성화.
        pendingAnchor = null; // pendingAnchor를 비움.
    }


    // 함수 이름 : LoadAndResolveAnchorsAsync
    // 함수 기능 : 저장된 JSON에서 UUID를 읽어 로컬 앵커 복원 (LoadUnboundAnchorsAsync)
    // 입력 파라미터 : 없음
    // 리턴 타입 : Task
    async Task LoadAndResolveAnchorsAsync()
    {
        if (!File.Exists(SavePath)) return;

        // 1. Wrapper 사용하여 json의 Anchor들을 읽어옴 (UUID 대조 목적)
        string json = File.ReadAllText(SavePath);
        AnchorDataWrapper wrapper = JsonUtility.FromJson<AnchorDataWrapper>(json);
        if (wrapper?.floorGroups == null) return;

        // 2. 읽어온 Anchor들을 allRecords에 추가
        List<AnchorRecord> allRecords = new List<AnchorRecord>();
        foreach (var group in wrapper.floorGroups)
            if (group.anchors != null) allRecords.AddRange(group.anchors);

        // 3. 각 Anchor의 UUID에 해당하는 GUID를 식별
        List<Guid> uuidsToLoad = new List<Guid>();
        foreach (var a in allRecords)
            if (Guid.TryParse(a.uuid, out Guid guid) && guid != Guid.Empty)
                uuidsToLoad.Add(guid); // Load해야 하는 Anchor의 UUID들을 리스트업

        if (uuidsToLoad.Count == 0) return;

        // 4. 해당하는 GUID의 Anchor들을 모두 받아옴 (Meta 공식 API 사용)
        var unboundBuffer = new List<OVRSpatialAnchor.UnboundAnchor>();
        await OVRSpatialAnchor.LoadUnboundAnchorsAsync(uuidsToLoad, unboundBuffer); // Anchor를 복원(Load/Localize)하는 Meta 공식 API (LoadUnboundAnchorsAsync).

        if (unboundBuffer.Count == 0) return;

        // 5. 모든 Anchor들 복원
        foreach (var unbound in unboundBuffer)
        {
            // 5-1. 복원 실패 케이스
            if (!await unbound.LocalizeAsync(0))
            {
                Debug.LogWarning($"[AnchorManager] Failed to Localize: {unbound.Uuid}"); // Localize 실패 케이스 (일치하는 시각특징점 확인 X)
                continue;
            }
            if (!unbound.TryGetPose(out Pose pose))
            {
                Debug.LogWarning($"[AnchorManager] Pose 획득 실패: {unbound.Uuid}"); // Get Pose 실패 케이스 (Anchor의 위치, 회전값 등 복원 X)
                continue;
            }

            // 5-2. 오브젝트를 Anchor화 시키고, UI에 복원
            GameObject anchorObj = Instantiate(anchorPrefab, pose.position, pose.rotation); // Anchor의 Pose(position, rotation)를 받아오고, Anchor Prefab으로 시각화
            OVRSpatialAnchor spatialAnchor = anchorObj.AddComponent<OVRSpatialAnchor>(); // SpatialAnchor 컴포넌트를 붙여서 Anchor화 시킴.
            unbound.BindTo(spatialAnchor);
            createdAnchors.Add(spatialAnchor);
            Debug.Log($"[AnchorManager] Done Loading a Anchor: {spatialAnchor.Uuid}");

            // 5-3. Anchor의 메타데이터와 매칭.
            var record = allRecords.Find(a => a.uuid == spatialAnchor.Uuid.ToString());
            if (record != null)
            {
                anchorNames[spatialAnchor] = record.anchorNUM.ToString(); // anchorNUM에 저장된 값을 string으로 변환

                Transform numTf = anchorObj.transform.Find("Canvas/Text (TMP)_NUM"); // Anchor Prefab의 TMP Text에 AnchorNUM 표시
                if (numTf != null)
                {
                    var numText = numTf.GetComponent<TextMeshProUGUI>();
                    if (numText != null) numText.text = record.anchorNUM.ToString();
                }

                Transform xyzTf = anchorObj.transform.Find("Canvas/Text (TMP)_XYZ"); // Anchor Prefab의 TMP Text에 Anchor의 XYZ 좌표 표시
                if (xyzTf != null)
                {
                    var xyzText = xyzTf.GetComponent<TextMeshProUGUI>();
                    if (xyzText != null)
                        xyzText.text = $"X: {record.posX:F2}\nY: {record.posY:F2}\nZ: {record.posZ:F2}";
                }
            }
        }
    }


    // 함수 이름 : DeleteNearbyAnchorAsync
    // 함수 기능 : Anchor 삭제 기능 세부 로직.
    //             Update()에서 컨트롤러의 중지 버튼이 눌렸을 때 호출됨.
    //             컨트롤러 주변 0.3m 이내의 앵커를 삭제하고 JSON 갱신
    // 입력 파라미터 : 없음
    // 리턴 타입 : Task
    async Task DeleteNearbyAnchorAsync()
    {
        if (createdAnchors.Count == 0) return;
        bool deleted = false;

        // 설치되어있는 모든 Anchor들에 대해 삭제 대상을 탐색
        for (int i = createdAnchors.Count - 1; i >= 0; i--)
        {
            var anchor = createdAnchors[i];
            if (anchor == null) continue;

            // 오른손 Controller와 대상 Anchor의 3차원 거리를 계산
            float distance = Vector3.Distance(controllerTransform.position, anchor.transform.position);

            // 30cm 미만으로 떨어져있는 경우에만 삭제 진행.
            if (distance <= 0.3f)
            {
                Debug.Log($"[AnchorManager] Delete Target Anchor: {anchor.Uuid}");
                var result = await anchor.EraseAnchorAsync();
                if (result.Success)
                {
                    createdAnchors.RemoveAt(i);
                    Destroy(anchor.gameObject);
                    deleted = true;
                    Debug.Log("[AnchorManager] Succeeded Anchor Delete");
                }
                break;
            }
        }

        // Anchor가 삭제된 직후, 최신화된 사항을 다시 json에 저장.
        if (deleted)
        {
            SaveAllAnchorsToJson();
            Vibrate(0.3f);
        }
    }


    // 함수 이름 : SaveAllAnchorsToJson
    // 함수 기능 : 현재 씬의 모든 앵커를 anchors.json에 층별 그룹으로 저장.
    //             1) 컨트롤러의 B 버튼이 눌리는 Event 시, 2) Meta Cloud에 각 Anchor가 공유된 직후 (lastSharedAt 갱신 목적),
    //             3) Anchor 생성 시 메타데이터를 입력하는 OnInputComplete() 직후, 4) Anchor 삭제(DeleteNearbyAnchorAsync) 직후
    //             에 호출됨.
    //             기존 floor·roomId·FireDt 값은 보존하고 anchorNUM·좌표만 업데이트.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public void SaveAllAnchorsToJson()
    {
        Dictionary<string, AnchorRecord> existingDataLookup = new Dictionary<string, AnchorRecord>(); // 정보를 갱신할 메타데이터를 담는 LookUp 딕셔너리.

        if (File.Exists(SavePath))
        {
            try
            {
                string existingJson = File.ReadAllText(SavePath);
                AnchorDataWrapper existingWrapper = JsonUtility.FromJson<AnchorDataWrapper>(existingJson);

                if (existingWrapper?.floorGroups != null)
                    foreach (var group in existingWrapper.floorGroups)
                        foreach (var record in group.anchors)
                            if (!string.IsNullOrEmpty(record.uuid))
                                existingDataLookup[record.uuid] = record; // 기존 Anchor들의 UUID를 LookUp 딕셔너리로 복사.
            }
            catch (Exception e) { Debug.LogError($"[AnchorManager] JSON 로드 중 오류: {e.Message}"); }
        }

        List<AnchorRecord> currentRecords = new List<AnchorRecord>();
        foreach (var anchor in createdAnchors)
        {
            string uuidStr = anchor.Uuid.ToString();
            anchorNames.TryGetValue(anchor, out string rawNum);
            int.TryParse(rawNum, out int resolvedNUM);

            Vector3 p = anchor.transform.position; // 갱신할 새로운 Position 정보를 받아옴
            Quaternion r = anchor.transform.rotation; // 갱신할 새로운 Rotation 정보를 받아옴

            if (existingDataLookup.TryGetValue(uuidStr, out AnchorRecord existing)) // 메타데이터 정보 업데이트 (anchorNUM과 Pos, Rot 정보만 업데이트)
            {
                currentRecords.Add(new AnchorRecord {
                    uuid         = uuidStr,
                    floor        = existing.floor,
                    roomId       = existing.roomId,
                    anchorNUM    = resolvedNUM,
                    anchorTYPE   = existing.anchorTYPE,
                    FireDt       = existing.FireDt,
                    lastSharedAt = existing.lastSharedAt,
                    posX = p.x, posY = p.y, posZ = p.z,
                    rotX = r.x, rotY = r.y, rotZ = r.z, rotW = r.w
                });
            }
            else
            {
                currentRecords.Add(new AnchorRecord {
                    uuid       = uuidStr,
                    floor      = currentFloor,
                    roomId     = currentRoomId,
                    anchorNUM  = resolvedNUM,
                    anchorTYPE = currentAnchorTYPE,
                    FireDt     = currentFireDt ?? "N",
                    posX = p.x, posY = p.y, posZ = p.z,
                    rotX = r.x, rotY = r.y, rotZ = r.z, rotW = r.w
                });
            }
        }

        AnchorDataWrapper newWrapper = new AnchorDataWrapper();
        var groupedByFloor = currentRecords.GroupBy(a => a.floor);
        var savedFloors = new HashSet<int>();
        foreach (var group in groupedByFloor)
        {
            newWrapper.floorGroups.Add(new FloorGroup { floor = group.Key, anchors = group.ToList() });
            savedFloors.Add(group.Key);
        }

        // 현재 세션에서 Localize되지 않은 타 층 앵커(예: 6층 세션에서 5층 앵커 미복원)는
        // 기존 JSON 데이터를 그대로 보존(덮어쓰기로 인한 데이터 손실 방지)
        if (File.Exists(SavePath))
        {
            try
            {
                AnchorDataWrapper prevWrapper = JsonUtility.FromJson<AnchorDataWrapper>(File.ReadAllText(SavePath));
                if (prevWrapper?.floorGroups != null)
                    foreach (var group in prevWrapper.floorGroups)
                        if (!savedFloors.Contains(group.floor))
                            newWrapper.floorGroups.Add(group);
            }
            catch (Exception e) { Debug.LogError($"[AnchorManager] Error while keeping prior floor: {e.Message}"); }
        }

        string resultJson = JsonUtility.ToJson(newWrapper, true);
        File.WriteAllText(SavePath, resultJson);
        Debug.Log($"[AnchorManager] Done saving JSON: {SavePath} (Data not changed floor: {string.Join(",", savedFloors.Select(f => f + "F").ToArray())}'s data changed.");
    }


    // 함수 이름 : CheckAndRenewExpiringAnchors
    // 함수 기능 : JSON에 저장된 앵커의 lastSharedAt을 검사하여 마지막 공유로부터 25일 이상 경과한
    //             앵커를 자동으로 재공유(ShareAsync 재호출).
    //             Meta Cloud에서 Anchor를 보관하는 기한이 30일 정책이라, 자동 삭제를 방지.
    //             갱신 성공 시 JSON의 lastSharedAt을 현재 UTC 시각으로 업데이트.
    // 입력 파라미터 : 없음
    // 리턴 타입 : Task
    private async Task CheckAndRenewExpiringAnchors()
    {
        if (!File.Exists(SavePath)) return;

        // Wrapper를 통해 메타데이터를 받아옴
        AnchorDataWrapper wrapper;
        try
        {
            wrapper = JsonUtility.FromJson<AnchorDataWrapper>(File.ReadAllText(SavePath));
        }
        catch (Exception e)
        {
            Debug.LogError($"[AnchorManager] Error in loading JSON for Updating lastSharedAt: {e.Message}");
            return;
        }
        if (wrapper?.floorGroups == null) return;

        bool anyRenewed = false; // 갱신된 Anchor의 갱신 여부 bool 변수
        DateTime now = DateTime.UtcNow; // 현재 UTC 시간을 받아옴

        foreach (var grp in wrapper.floorGroups)
        {
            foreach (var record in grp.anchors)
            {
                bool needsRenewal = string.IsNullOrEmpty(record.lastSharedAt); // Meta Cloud에 재공유가 필요한 Anchor 여부 bool 변수

                if (!needsRenewal && // 마지막 공유일로부터 25일 초과 시 needsRenewal.
                    DateTime.TryParse(record.lastSharedAt, null,
                        System.Globalization.DateTimeStyles.RoundtripKind, out DateTime lastShared))
                {
                    needsRenewal = (now - lastShared).TotalDays >= 25;
                }

                if (!needsRenewal) continue;

                // 복원된 앵커 중 UUID 일치하는 것 탐색
                OVRSpatialAnchor anchor = createdAnchors.Find(
                    a => a != null && a.Uuid.ToString() == record.uuid);

                // 비정상 케이스 1. Anchor가 복원되지 않았는데, 갱신 대상인 경우
                if (anchor == null)
                {
                    Debug.LogWarning($"[AnchorManager] Has to be updated of its 'lastSharedAt', but the Anchor not loaded: {record.uuid}"); // debug log를 통해서 알리는 것 외에 방법 X
                    continue;
                }
                
                // 비정상 케이스 2. Guid가 설정되지 않은 경우(Empty)
                Guid floorUuid = GetFloorGroupUuid(record.floor);
                if (floorUuid == Guid.Empty)
                {
                    Debug.LogWarning($"[AnchorManager] {record.floor}F floorGroupUuids is empty. Skip lastSharedAt update: {record.uuid}");
                    continue;
                }

                // 정상 케이스
                Debug.Log($"[AnchorManager] Starting Anchor lastSharedAt update: {record.uuid}");
                bool shared = await ShareAnchorToGroupAsync(anchor, floorUuid);
                if (shared)
                {
                    record.lastSharedAt = now.ToString("o");
                    anyRenewed = true;
                    Debug.Log($"[AnchorManager] Done anchor's lastSharedAt: {record.uuid}");
                }
            }
        }

        if (anyRenewed) // lastSharedAt이 업데이트된 Anchor들은 다시 JSON에 저장 (lastSharedAt 최신화)
        {
            string resultJson = JsonUtility.ToJson(wrapper, true);
            File.WriteAllText(SavePath, resultJson);
            Debug.Log("[AnchorManager] All lastSharedAt updated anchors saved in JSON metadata.");
        }
    }


    // 함수 이름 : Vibrate
    // 함수 기능 : 오른쪽 컨트롤러 진동 피드백
    // 입력 파라미터 : amplitude(float)
    // 리턴 타입 : void (async)
    private async void Vibrate(float amplitude)
    {
        OVRInput.SetControllerVibration(amplitude, amplitude, OVRInput.Controller.RTouch);
        await Task.Delay(100); // 0.1초 지연
        OVRInput.SetControllerVibration(0, 0, OVRInput.Controller.RTouch);
    }
}

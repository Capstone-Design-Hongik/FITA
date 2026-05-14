// 최신화 260509
// 최신화내용: SaveAllAnchorsToJson — 현재 세션에서 미복원된 타 층 앵커를 기존 JSON에서 보존.
//             (다층 설치 시 타 층 데이터 덮어쓰기 삭제 방지)
//             groupUuidString(단일) → floorGroupUuids[](층별 배열) 전환.
//             각 앵커를 해당 층(record.floor)의 Group UUID로 ShareAsync.
//             GetFloorGroupUuid(floor) 헬퍼 추가. ShareAnchorToGroupAsync(anchor, groupUuid) 시그니처 변경.
//             CheckAndRenewExpiringAnchors — 층별 UUID 조회로 갱신.
//             Button.Two(Y) → SaveAllAnchorsToJson + ShareAndRegisterAllAnchors 동시 호출.

// 스크립트 이름 : AnchorManager.cs
// 스크립트 기능 : 관리자 모드(Scene_Admin) 전용. 컨트롤러로 Spatial Anchor 생성·저장·삭제,
//                 anchors.json 관리, 저장된 앵커를 층별 Group UUID로 Meta Cloud에 공유 및 서버 DB 등록.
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
    // 싱글톤
    public static AnchorManager Instance { get; private set; }

    [Header("설정")]
    public GameObject anchorPrefab; // 앵커 위치를 시각화할 프리팹
    public Transform controllerTransform; // 오른쪽 컨트롤러(RTouch)의 Transform 연결

    [Header("데이터 관리")]
    private List<OVRSpatialAnchor> createdAnchors = new List<OVRSpatialAnchor>();

    [Header("json 저장 경로")]
    private string SavePath => Path.Combine(Application.persistentDataPath, "anchors.json");

    [Header("UI & Keyboard")]
    public Transform centerEyeAnchor;
    public GameObject inputCanvas;
    public TMP_InputField anchorNUMInputField;
    public OVRVirtualKeyboard virtualKeyboard;
    private OVRSpatialAnchor pendingAnchor;
    private Dictionary<OVRSpatialAnchor, string> anchorNames = new Dictionary<OVRSpatialAnchor, string>();

    [Header("기본 메타데이터")]
    public int currentFloor = 1;
    public string currentRoomId = "T501_1";
    public string currentAnchorTYPE = "way";
    public string currentFireDt = null;

    [Header("층별 Group UUID (인덱스 = 층 번호, 0은 미사용)")]
    [Tooltip("인덱스 1 = 1층, 인덱스 2 = 2층 ... 인덱스 10 = 10층.\n" +
             "AnchorUtilizer의 floorGroupUuids[]와 완전히 동일한 값이어야 함.\n" +
             "비워두면 해당 층 앵커는 Meta Cloud 공유를 건너뜀 (로컬 저장만 수행).")]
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

    private bool isUIOpening = false;


    // 함수 이름 : Awake
    // 함수 기능 : 싱글톤 초기화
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
        await Task.Delay(1000);
        // 로그인 시 입력한 층을 currentFloor에 적용 (Inspector 기본값 덮어쓰기)
        if (AppStateManager.I != null && AppStateManager.I.initFloor > 0)
            currentFloor = AppStateManager.I.initFloor;
        await InitializeOculusPlatformAsync();
        await LoadAndResolveAnchorsAsync();
        await CheckAndRenewExpiringAnchors();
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
                Debug.LogError($"[AnchorManager] Oculus Platform 초기화 실패: {msg.GetError().Message}");
            else
                Debug.Log("[AnchorManager] Oculus Platform 초기화 성공.");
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
        if (OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch))
            _ = CreateAnchorAsync();

        if (OVRInput.GetDown(OVRInput.Button.PrimaryHandTrigger, OVRInput.Controller.RTouch))
            _ = DeleteNearbyAnchorAsync();

        if (OVRInput.GetDown(OVRInput.Button.Two, OVRInput.Controller.RTouch))
        {
            SaveAllAnchorsToJson();
            ShareAndRegisterAllAnchors();
            Vibrate(0.5f);
        }
    }


    // 함수 이름 : CreateAnchorAsync
    // 함수 기능 : 컨트롤러 위치에 Spatial Anchor 생성 후 기기에 저장.
    //             저장 성공 시 Group UUID로 Meta Cloud 공유 + 서버 DB 등록.
    // 입력 파라미터 : 없음
    // 리턴 타입 : Task
    async Task CreateAnchorAsync()
    {
        Vector3 pos = controllerTransform.position;
        Quaternion rot = Quaternion.Euler(0, controllerTransform.eulerAngles.y, 0);

        GameObject anchorObj = Instantiate(anchorPrefab, pos, rot);
        OVRSpatialAnchor spatialAnchor = anchorObj.AddComponent<OVRSpatialAnchor>();

        while (!spatialAnchor.Created) await Task.Yield();

        bool isSuccess = await spatialAnchor.SaveAnchorAsync();

        if (isSuccess)
        {
            createdAnchors.Add(spatialAnchor);
            pendingAnchor = spatialAnchor;
            Debug.Log($"[AnchorManager] 저장 성공: {spatialAnchor.Uuid}");

            // 앵커 저장 성공 시: Meta Cloud 공유 + 서버 DB 등록
            Vector3 p = spatialAnchor.transform.position;
            Quaternion r = spatialAnchor.transform.rotation;
            AnchorRecord record = new AnchorRecord
            {
                uuid       = spatialAnchor.Uuid.ToString(),
                floor      = currentFloor,
                roomId     = currentRoomId,
                anchorTYPE = currentAnchorTYPE,
                FireDt     = currentFireDt ?? "N",
                posX = p.x, posY = p.y, posZ = p.z,
                rotX = r.x, rotY = r.y, rotZ = r.z, rotW = r.w
            };
            _ = ShareAndRegisterAnchorAsync(spatialAnchor, record);

            // 검지 트리거에서 손을 뗄 때까지 대기
            while (OVRInput.Get(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch))
                await Task.Yield();

            ShowInputUI(pos);
            Vibrate(0.5f);
        }
        else
        {
            Debug.LogError("[AnchorManager] 저장 실패");
            Destroy(anchorObj);
        }
    }

    // 함수 이름 : ShareAndRegisterAnchorAsync
    // 함수 기능 : 단일 앵커를 해당 층(record.floor)의 Group UUID로 Meta Cloud 공유 후 서버 DB에 등록.
    //             공유 성공 시 record.lastSharedAt 갱신 + JSON 저장.
    //             해당 층의 floorGroupUuids가 비어있어도 서버 DB 등록은 수행.
    // 입력 파라미터 : anchor(OVRSpatialAnchor), record(AnchorRecord)
    // 리턴 타입 : Task
    private async Task ShareAndRegisterAnchorAsync(OVRSpatialAnchor anchor, AnchorRecord record)
    {
        Guid floorUuid = GetFloorGroupUuid(record.floor);
        if (floorUuid != Guid.Empty)
        {
            bool shared = await ShareAnchorToGroupAsync(anchor, floorUuid);
            if (shared)
            {
                record.lastSharedAt = DateTime.UtcNow.ToString("o");
                SaveAllAnchorsToJson();
            }
        }
        else
            Debug.Log($"[AnchorManager] {record.floor}층 floorGroupUuids 미설정. 서버 DB 등록만 수행.");

        if (WebSocketManager.Instance != null)
            WebSocketManager.Instance.RegisterAnchorToServer(record);
        else
            Debug.LogWarning("[AnchorManager] WebSocketManager 없음. 서버 DB 등록 건너뜀.");
    }

    // 함수 이름 : ShareAndRegisterAllAnchors
    // 함수 기능 : 현재 씬의 모든 앵커를 Group UUID로 일괄 공유하고 서버 DB에 등록.
    //             앵커를 이미 설치한 뒤 버튼으로 호출하여 일괄 처리할 때 사용.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void (async)
    public async void ShareAndRegisterAllAnchors()
    {
        if (createdAnchors.Count == 0)
        {
            Debug.Log("[AnchorManager] 공유할 앵커 없음.");
            return;
        }
        Debug.Log($"[AnchorManager] {createdAnchors.Count}개 앵커 일괄 공유 및 서버 등록 시작.");

        // JSON에서 기존 레코드 로드 (floor, roomId 등 메타데이터 보존)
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
            catch (Exception e) { Debug.LogError($"[AnchorManager] JSON 로드 오류: {e.Message}"); }
        }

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

            await ShareAndRegisterAnchorAsync(anchor, record);
        }
        Debug.Log("[AnchorManager] 전체 앵커 일괄 공유 및 서버 등록 완료.");
    }

    // 함수 이름 : ShareAnchorToGroupAsync
    // 함수 기능 : OVRSpatialAnchor 1개를 지정된 Group UUID로 Meta Cloud에 공유.
    //             같은 Group UUID를 가진 모든 기기가 LoadUnboundSharedAnchorsAsync로 로드 가능.
    //             Failure_SpaceCloudStorageDisabled 발생 시 Enhanced Spatial Services 활성화 안내 출력.
    // 입력 파라미터 : anchor(OVRSpatialAnchor), groupUuid(Guid)
    // 리턴 타입 : Task<bool> — 공유 성공 시 true, 실패 시 false
    private async Task<bool> ShareAnchorToGroupAsync(OVRSpatialAnchor anchor, Guid groupUuid)
    {
        if (groupUuid == Guid.Empty)
        {
            Debug.LogError("[AnchorManager] groupUuid가 비어있음. 공유 불가.");
            return false;
        }

        var result = await anchor.ShareAsync(groupUuid);

        if (result.Success)
        {
            Debug.Log($"[AnchorManager] Group UUID 공유 성공: {anchor.Uuid} → 그룹 {groupUuid}");
            return true;
        }
        else
        {
            Debug.LogError($"[AnchorManager] 앵커 공유 실패: {anchor.Uuid}, 상태: {result.Status}\n" +
                           "Enhanced Spatial Services가 꺼져있으면 Quest 설정 → 개발자 → 공간 데이터에서 활성화하세요.");
            return false;
        }
    }


    // 함수 이름 : ShowInputUI
    // 함수 기능 : 앵커 생성 후 anchorNUM 입력 UI 및 가상 키보드 표시
    // 입력 파라미터 : anchorPosition(Vector3)
    // 리턴 타입 : void
    void ShowInputUI(Vector3 anchorPosition)
    {
        isUIOpening = true;

        Transform camTransform = centerEyeAnchor;
        if (camTransform == null) camTransform = Camera.main.transform;

        inputCanvas.transform.position = anchorPosition + Vector3.up * 0.4f;
        inputCanvas.transform.LookAt(camTransform);
        inputCanvas.transform.Rotate(0, 180, 0);
        inputCanvas.SetActive(true);

        if (virtualKeyboard != null)
        {
            virtualKeyboard.gameObject.SetActive(true);

            Vector3 forward = camTransform.forward;
            forward.y = 0;
            forward.Normalize();

            Vector3 targetPos = camTransform.position + (forward * 0.4f) + (Vector3.up * -0.5f);
            virtualKeyboard.transform.position = targetPos;
            virtualKeyboard.transform.LookAt(new Vector3(camTransform.position.x, targetPos.y, camTransform.position.z));
            virtualKeyboard.transform.Rotate(65f, 180f, 0f);
            virtualKeyboard.transform.localScale = Vector3.one * 0.4f;
        }

        anchorNUMInputField.text = "";
        anchorNUMInputField.ActivateInputField();
        Invoke(nameof(ResetUIOpeningFlag), 0.5f);
    }

    void ResetUIOpeningFlag() => isUIOpening = false;


    // 함수 이름 : OnInputComplete
    // 함수 기능 : 가상 키보드 Enter 이벤트에 연결. anchorNUM 텍스트 반영 및 JSON 저장.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public void OnInputComplete()
    {
        if (isUIOpening) return;

        if (pendingAnchor != null)
        {
            string finalName = anchorNUMInputField.text;
            if (string.IsNullOrEmpty(finalName)) finalName = "0";

            anchorNames[pendingAnchor] = finalName;

            Transform numTf = pendingAnchor.transform.Find("Canvas/Text (TMP)_NUM");
            if (numTf != null)
            {
                TextMeshProUGUI numText = numTf.GetComponent<TextMeshProUGUI>();
                if (numText != null) numText.text = finalName;
            }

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

            SaveAllAnchorsToJson();
            Debug.Log($"[AnchorManager] anchorNUM 부여 완료: {finalName}");
        }

        inputCanvas.SetActive(false);
        virtualKeyboard.gameObject.SetActive(false);
        pendingAnchor = null;
    }


    // 함수 이름 : LoadAndResolveAnchorsAsync
    // 함수 기능 : 저장된 JSON에서 UUID를 읽어 로컬 앵커 복원 (LoadUnboundAnchorsAsync)
    // 입력 파라미터 : 없음
    // 리턴 타입 : Task
    async Task LoadAndResolveAnchorsAsync()
    {
        if (!File.Exists(SavePath)) return;

        string json = File.ReadAllText(SavePath);
        AnchorDataWrapper wrapper = JsonUtility.FromJson<AnchorDataWrapper>(json);
        if (wrapper?.floorGroups == null) return;

        List<AnchorRecord> allRecords = new List<AnchorRecord>();
        foreach (var group in wrapper.floorGroups)
            if (group.anchors != null) allRecords.AddRange(group.anchors);

        List<Guid> uuidsToLoad = new List<Guid>();
        foreach (var a in allRecords)
            if (Guid.TryParse(a.uuid, out Guid guid) && guid != Guid.Empty)
                uuidsToLoad.Add(guid);

        if (uuidsToLoad.Count == 0) return;

        var unboundBuffer = new List<OVRSpatialAnchor.UnboundAnchor>();
        await OVRSpatialAnchor.LoadUnboundAnchorsAsync(uuidsToLoad, unboundBuffer);

        if (unboundBuffer.Count == 0) return;

        foreach (var unbound in unboundBuffer)
        {
            if (!await unbound.LocalizeAsync(0))
            {
                Debug.LogWarning($"[AnchorManager] Localize 실패: {unbound.Uuid}");
                continue;
            }
            if (!unbound.TryGetPose(out Pose pose))
            {
                Debug.LogWarning($"[AnchorManager] Pose 획득 실패: {unbound.Uuid}");
                continue;
            }

            GameObject anchorObj = Instantiate(anchorPrefab, pose.position, pose.rotation);
            OVRSpatialAnchor spatialAnchor = anchorObj.AddComponent<OVRSpatialAnchor>();
            unbound.BindTo(spatialAnchor);
            createdAnchors.Add(spatialAnchor);
            Debug.Log($"[AnchorManager] 복원 완료: {spatialAnchor.Uuid}");

            var record = allRecords.Find(a => a.uuid == spatialAnchor.Uuid.ToString());
            if (record != null)
            {
                anchorNames[spatialAnchor] = record.anchorNUM.ToString();

                Transform numTf = anchorObj.transform.Find("Canvas/Text (TMP)_NUM");
                if (numTf != null)
                {
                    var numText = numTf.GetComponent<TextMeshProUGUI>();
                    if (numText != null) numText.text = record.anchorNUM.ToString();
                }

                Transform xyzTf = anchorObj.transform.Find("Canvas/Text (TMP)_XYZ");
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
    // 함수 기능 : 컨트롤러 주변 0.3m 이내의 앵커를 삭제하고 JSON 갱신
    // 입력 파라미터 : 없음
    // 리턴 타입 : Task
    async Task DeleteNearbyAnchorAsync()
    {
        if (createdAnchors.Count == 0) return;
        bool deleted = false;

        for (int i = createdAnchors.Count - 1; i >= 0; i--)
        {
            var anchor = createdAnchors[i];
            if (anchor == null) continue;

            float distance = Vector3.Distance(controllerTransform.position, anchor.transform.position);
            if (distance <= 0.3f)
            {
                Debug.Log($"[AnchorManager] 삭제 대상: {anchor.Uuid}");
                var result = await anchor.EraseAnchorAsync();
                if (result.Success)
                {
                    createdAnchors.RemoveAt(i);
                    Destroy(anchor.gameObject);
                    deleted = true;
                    Debug.Log("[AnchorManager] 삭제 성공");
                }
                break;
            }
        }

        if (deleted)
        {
            SaveAllAnchorsToJson();
            Vibrate(0.3f);
        }
    }


    // 함수 이름 : SaveAllAnchorsToJson
    // 함수 기능 : 현재 씬의 모든 앵커를 anchors.json에 층별 그룹으로 저장.
    //             기존 floor·roomId·FireDt 값은 보존하고 anchorNUM·좌표만 갱신.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public void SaveAllAnchorsToJson()
    {
        Dictionary<string, AnchorRecord> existingDataLookup = new Dictionary<string, AnchorRecord>();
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
                                existingDataLookup[record.uuid] = record;
            }
            catch (Exception e) { Debug.LogError($"[AnchorManager] JSON 로드 중 오류: {e.Message}"); }
        }

        List<AnchorRecord> currentRecords = new List<AnchorRecord>();
        foreach (var anchor in createdAnchors)
        {
            string uuidStr = anchor.Uuid.ToString();
            anchorNames.TryGetValue(anchor, out string rawNum);
            int.TryParse(rawNum, out int resolvedNUM);

            Vector3 p = anchor.transform.position;
            Quaternion r = anchor.transform.rotation;

            if (existingDataLookup.TryGetValue(uuidStr, out AnchorRecord existing))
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
        // 기존 JSON 데이터를 그대로 보존하여 덮어쓰기로 인한 데이터 손실 방지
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
            catch (Exception e) { Debug.LogError($"[AnchorManager] 기존 층 보존 중 오류: {e.Message}"); }
        }

        string resultJson = JsonUtility.ToJson(newWrapper, true);
        File.WriteAllText(SavePath, resultJson);
        Debug.Log($"[AnchorManager] JSON 저장 완료: {SavePath} (보존 층: {string.Join(",", savedFloors.Select(f => f + "F").ToArray())} 외 기존 데이터 유지)");
    }


    // 함수 이름 : CheckAndRenewExpiringAnchors
    // 함수 기능 : JSON에 저장된 앵커의 lastSharedAt을 검사하여 마지막 공유로부터 25일 이상 경과한
    //             앵커를 자동으로 재공유(ShareAsync 재호출). Meta Cloud 30일 자동 삭제 방지.
    //             갱신 성공 시 JSON의 lastSharedAt을 현재 UTC 시각으로 업데이트.
    // 입력 파라미터 : 없음
    // 리턴 타입 : Task
    private async Task CheckAndRenewExpiringAnchors()
    {
        if (!File.Exists(SavePath)) return;

        AnchorDataWrapper wrapper;
        try
        {
            wrapper = JsonUtility.FromJson<AnchorDataWrapper>(File.ReadAllText(SavePath));
        }
        catch (Exception e)
        {
            Debug.LogError($"[AnchorManager] 만료 갱신 JSON 로드 오류: {e.Message}");
            return;
        }
        if (wrapper?.floorGroups == null) return;

        bool anyRenewed = false;
        DateTime now = DateTime.UtcNow;

        foreach (var grp in wrapper.floorGroups)
        {
            foreach (var record in grp.anchors)
            {
                bool needsRenewal = string.IsNullOrEmpty(record.lastSharedAt);
                if (!needsRenewal &&
                    DateTime.TryParse(record.lastSharedAt, null,
                        System.Globalization.DateTimeStyles.RoundtripKind, out DateTime lastShared))
                {
                    needsRenewal = (now - lastShared).TotalDays >= 25;
                }

                if (!needsRenewal) continue;

                // 복원된 앵커 중 UUID 일치하는 것 탐색
                OVRSpatialAnchor anchor = createdAnchors.Find(
                    a => a != null && a.Uuid.ToString() == record.uuid);
                if (anchor == null)
                {
                    Debug.LogWarning($"[AnchorManager] 만료 갱신 대상이나 복원되지 않은 앵커: {record.uuid}");
                    continue;
                }

                Guid floorUuid = GetFloorGroupUuid(record.floor);
                if (floorUuid == Guid.Empty)
                {
                    Debug.LogWarning($"[AnchorManager] {record.floor}층 floorGroupUuids 미설정. 갱신 건너뜀: {record.uuid}");
                    continue;
                }

                Debug.Log($"[AnchorManager] 앵커 만료 갱신 시작: {record.uuid}");
                bool shared = await ShareAnchorToGroupAsync(anchor, floorUuid);
                if (shared)
                {
                    record.lastSharedAt = now.ToString("o");
                    anyRenewed = true;
                    Debug.Log($"[AnchorManager] 앵커 갱신 완료: {record.uuid}");
                }
            }
        }

        if (anyRenewed)
        {
            string resultJson = JsonUtility.ToJson(wrapper, true);
            File.WriteAllText(SavePath, resultJson);
            Debug.Log("[AnchorManager] 갱신된 앵커 정보 JSON 저장 완료.");
        }
    }


    // 함수 이름 : Vibrate
    // 함수 기능 : 오른쪽 컨트롤러 진동 피드백
    // 입력 파라미터 : amplitude(float)
    // 리턴 타입 : void (async)
    private async void Vibrate(float amplitude)
    {
        OVRInput.SetControllerVibration(amplitude, amplitude, OVRInput.Controller.RTouch);
        await Task.Delay(100);
        OVRInput.SetControllerVibration(0, 0, OVRInput.Controller.RTouch);
    }
}

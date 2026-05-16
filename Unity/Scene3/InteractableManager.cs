// 최신화 260515
// 최신화내용: AnchorSharing.CreateAndShareAnchor 제거 → 소화전 상대 좌표 WebSocket 방송으로 교체.
//             OnHydrantSpawnReceived 이벤트 구독 추가. Start/OnDestroy 추가.
//             SpawnSharedObjectAtAnchor 제거 (HandleHydrantSpawn이 직접 처리).
//             [추가됨] Prefab 내부(CtrlRoot_Hydrant, CtrlRoot_Faucet)에 씬 오브젝트(노즐, 수건) 의존성 주입 기능 추가.
//             [추가됨] _faucetDone — faucet(class 0) 이벤트 1회 완료 후 영구 차단
//             GetSpawnPositionInFrontOfCamera — forward 수평 성분만 사용, 위아래 pitch 각도 무시.

// 스크립트 이름 : InteractableManager.cs
// 스크립트 기능 : YOLO 탐지 결과를 받아 class id에 따라 인터랙션 Prefab을 생성.
//                 소화전(class 1) 감지 시 가장 가까운 사전 설치 앵커 기준 상대 좌표를
//                 WebSocket으로 브로드캐스트. 수신 시 앵커 기준 오프셋을 월드 좌표로 복원하여 생성.
//                 faucet(class 0) 이벤트 최초 완료 후 ServerManager에서 MarkFaucetDone() 호출 → 이후 재생성 영구 차단.
// 입력 파라미터 : faucetPrefab, hydrantPrefab, extinguisherPrefab, centerEyeCamera

using System.Collections.Generic;
using UnityEngine;

public class InteractableManager : MonoBehaviour
{
    public static InteractableManager Instance;

    [Header("Dependencies")]
    public Camera centerEyeCamera;

    [Header("Scene Object Injectables")]
    [Tooltip("씬 내 LeftHandAnchor에 배치된 Nozzle Static FBX")]
    public GameObject hydrantNozzleLeft;
    [Tooltip("씬 내 RightHandAnchor에 배치된 Nozzle Static FBX")]
    public GameObject hydrantNozzleRight;
    [Tooltip("nozzleLeft 자식에 배치된 물 파티클 시스템")]
    public ParticleSystem hydrantWaterParticleLeft;
    [Tooltip("nozzleRight 자식에 배치된 물 파티클 시스템")]
    public ParticleSystem hydrantWaterParticleRight;
    [Tooltip("씬 내 CenterEyeCamera에 배치된 Towel FBX")]
    public GameObject faucetTowel;

    [Header("Prefab Settings")]
    public GameObject faucetPrefab;         // faucet(class 0) 감지 시 띄울 Prefab
    public GameObject hydrantPrefab;        // hydrant(class 1) 감지 시 띄울 Prefab
    public GameObject extinguisherPrefab;   // extinguisher(class 2) 감지 시 띄울 Prefab

    [Header("YOLO Mapping")]
    public float minScore = 0.25f;
    public float forwardSpawnDistance = 0.8f;
    public float localVerticalOffset = 0.0f;

    [Header("Spawn Control")]
    public float spawnInterval = 4.0f;
    private readonly Dictionary<int, float> lastSpawnTime = new Dictionary<int, float>();
    private readonly Dictionary<int, GameObject> activeInstances = new Dictionary<int, GameObject>();

    // faucet(class 0) 이벤트 1회 완료 후 재생성 영구 차단 플래그
    // ServerManager.OnEventCompleted()에서 classId==0일 때 MarkFaucetDone() 호출로 설정됨
    private bool _faucetDone = false;

    // ServerManager가 구독하여 신규 Controller의 OnAllStepsCompleted에 체이닝
    public event System.Action<InteractableGuideControllerBase> OnControllerCreated;


    // 함수 이름 : Awake
    // 함수 기능 : 싱글톤 초기화
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void Awake()
    {
        if (Instance == null) Instance = this;
        else Destroy(gameObject);
    }

    // 함수 이름 : Start
    // 함수 기능 : WebSocketManager 이벤트 구독.
    //             OnHydrantSpawnReceived: 다른 플레이어가 소화전을 감지했을 때 수신.
    //             WebSocketManager가 없는 경우(오프라인 테스트) null 체크로 안전하게 처리.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void Start()
    {
        if (WebSocketManager.Instance != null)
            WebSocketManager.Instance.OnHydrantSpawnReceived += HandleHydrantSpawn;
    }

    // 함수 이름 : OnDestroy
    // 함수 기능 : 이벤트 구독 해제
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnDestroy()
    {
        if (WebSocketManager.Instance != null)
            WebSocketManager.Instance.OnHydrantSpawnReceived -= HandleHydrantSpawn;
    }


    // 함수 이름 : OnDetectionsReceived
    // 함수 기능 : YoloDetector.cs에서 전달된 최종 탐지 결과를 받아
    //             class별 Prefab을 사용자의 시야 앞에 생성
    // 입력 파라미터 : dets(List<Det>), frameWidth(int), frameHeight(int)
    // 리턴 타입 : void
    public void OnDetectionsReceived(List<Det> dets, int frameWidth, int frameHeight)
    {
        if (centerEyeCamera == null) return;
        if (dets == null || dets.Count == 0) return;

        foreach (var d in dets)
        {
            if (d.score < minScore) continue;
            if (d.cls == 0 && _faucetDone) continue; // faucet 1회 완료 후 영구 차단

            GameObject prefab = GetPrefabByClassId(d.cls);
            if (prefab == null) continue;

            if (activeInstances.TryGetValue(d.cls, out GameObject activeObj))
            {
                if (activeObj != null) continue;
                activeInstances.Remove(d.cls);
            }

            if (lastSpawnTime.ContainsKey(d.cls) && Time.time - lastSpawnTime[d.cls] < spawnInterval)
                continue;

            Vector3 spawnPos = GetSpawnPositionInFrontOfCamera();
            CreateInteractive(d.cls, prefab, spawnPos);
        }
    }


    // 함수 이름 : GetPrefabByClassId
    // 함수 기능 : YOLO class id에 따라 대응되는 Prefab 반환
    // 입력 파라미터 : classId(int)
    // 리턴 타입 : GameObject
    private GameObject GetPrefabByClassId(int classId)
    {
        return classId switch
        {
            0 => faucetPrefab,
            1 => hydrantPrefab,
            2 => extinguisherPrefab,
            _ => null
        };
    }


    // 함수 이름 : GetSpawnPositionInFrontOfCamera
    // 함수 기능 : centerEyeCamera 수평 정면 앞 생성 위치 계산 (50cm 아래 보정 포함).
    //             위아래 고개 pitch 각도를 무시하고 수평 방향(Y=0)만 사용.
    //             아래를 보고 있어도 Prefab이 항상 카메라 앞 정면에 고정 생성됨.
    // 입력 파라미터 : 없음
    // 리턴 타입 : Vector3
    private Vector3 GetSpawnPositionInFrontOfCamera()
    {
        // forward에서 Y 성분 제거 → 수평 방향만 추출 (pitch 무시)
        Vector3 flatForward = centerEyeCamera.transform.forward;
        flatForward.y = 0f;
        if (flatForward.sqrMagnitude < 1e-6f) flatForward = Vector3.forward;
        flatForward.Normalize();

        Vector3 basePos = centerEyeCamera.transform.position
                        + flatForward * forwardSpawnDistance;
        basePos += Vector3.up * localVerticalOffset;
        basePos += Vector3.down * 0.5f;
        return basePos;
    }


    // 함수 이름 : CreateInteractive
    // 함수 기능 : 지정된 Prefab을 생성하고 내부 컨트롤러를 초기화.
    //             소화전(classId 1)이고 broadcast true인 경우:
    //             가장 가까운 앵커 기준 상대 좌표를 WebSocket으로 브로드캐스트.
    //             [추가] 각 생성된 Prefab의 컨트롤러를 찾아 씬 내의 필요한 오브젝트들을 주입.
    // 입력 파라미터 : classId(int), prefab(GameObject), position(Vector3), broadcast(bool)
    // 리턴 타입 : void
    private void CreateInteractive(int classId, GameObject prefab, Vector3 position, bool broadcast = true)
    {
        Debug.Log($"[InteractableManager] Spawn. ClassId: {classId}, Prefab: {prefab.name}");

        GameObject spawned = Instantiate(prefab, position, Quaternion.identity);

        // 기본 초기화 (Camera 등)
        InteractableGuideControllerBase controller =
            spawned.GetComponentInChildren<InteractableGuideControllerBase>(true);

        if (controller != null)
        {
            controller.Initialize(this, classId, centerEyeCamera);
            OnControllerCreated?.Invoke(controller);
        }

        // --- 의존성 주입 (Dependency Injection) ---
        
        // Hydrant인 경우: 노즐 및 물 파티클 할당
        CtrlRoot_Hydrant hydrantCtrl = spawned.GetComponentInChildren<CtrlRoot_Hydrant>(true);
        if (hydrantCtrl != null)
        {
            hydrantCtrl.nozzleLeft          = hydrantNozzleLeft;
            hydrantCtrl.nozzleRight         = hydrantNozzleRight;
            hydrantCtrl.waterParticleLeft   = hydrantWaterParticleLeft;
            hydrantCtrl.waterParticleRight  = hydrantWaterParticleRight;
        }

        // Faucet인 경우: 수건 할당
        CtrlRoot_Faucet faucetCtrl = spawned.GetComponentInChildren<CtrlRoot_Faucet>(true);
        if (faucetCtrl != null)
        {
            faucetCtrl.towelObject = faucetTowel;
        }
        
        // ----------------------------------------

        activeInstances[classId] = spawned;
        lastSpawnTime[classId] = Time.time;

        // 소화전 감지: 앵커 기준 상대 좌표를 WebSocket으로 브로드캐스트
        if (classId == 1 && broadcast)
            BroadcastHydrantRelativePosition(position);
    }


    // 함수 이름 : BroadcastHydrantRelativePosition
    // 함수 기능 : 소화전 월드 좌표를 가장 가까운 사전 설치 앵커의 로컬 좌표계 기준 오프셋으로 변환.
    //             WebSocketManager를 통해 앵커 UUID + 오프셋을 다른 플레이어에게 방송.
    //             수신측은 동일 앵커를 찾아 오프셋을 월드 좌표로 역변환하여 소화전 위치 복원.
    // 입력 파라미터 : worldPos(Vector3)
    // 리턴 타입 : void
    private void BroadcastHydrantRelativePosition(Vector3 worldPos)
    {
        if (WebSocketManager.Instance == null || AnchorUtilizer.Instance == null) return;

        OVRSpatialAnchor nearestAnchor = AnchorUtilizer.Instance.FindNearestAnchor(worldPos);
        if (nearestAnchor == null)
        {
            Debug.LogWarning("[InteractableManager] 소화전 기준 앵커 없음. 상대 좌표 방송 불가.");
            return;
        }

        // 앵커 로컬 좌표계 기준 오프셋 계산 (회전까지 반영)
        Vector3 localOffset = nearestAnchor.transform.InverseTransformPoint(worldPos);
        int floor = AppStateManager.I != null ? AppStateManager.I.initFloor : 0;

        WebSocketManager.Instance.BroadcastHydrantSpawn(
            nearestAnchor.Uuid.ToString(),
            localOffset.x, localOffset.y, localOffset.z,
            floor
        );
        Debug.Log($"[InteractableManager] 소화전 방송. 앵커: {nearestAnchor.Uuid}, 오프셋: {localOffset}");
    }


    // 함수 이름 : HandleHydrantSpawn
    // 함수 기능 : WebSocketManager.OnHydrantSpawnReceived 이벤트 수신 시 호출.
    //             anchorUuid로 앵커를 찾고 로컬 오프셋을 월드 좌표로 변환하여 소화전 생성.
    //             broadcast = false로 재방송 루프를 방지.
    // 입력 파라미터 : msg(HydrantSpawnMessage)
    // 리턴 타입 : void
    private void HandleHydrantSpawn(HydrantSpawnMessage msg)
    {
        if (AnchorUtilizer.Instance == null) return;

        OVRSpatialAnchor anchor = AnchorUtilizer.Instance.GetAnchorByUUID(msg.anchorUuid);
        if (anchor == null)
        {
            Debug.LogWarning($"[InteractableManager] 앵커 UUID 찾기 실패: {msg.anchorUuid}");
            return;
        }

        // 앵커 로컬 오프셋 → 월드 좌표 역변환
        Vector3 worldPos = anchor.transform.TransformPoint(
            new Vector3(msg.offsetX, msg.offsetY, msg.offsetZ));

        GameObject prefab = GetPrefabByClassId(1);
        if (prefab == null) return;

        // 이미 활성 인스턴스가 있으면 중복 생성 방지
        if (activeInstances.TryGetValue(1, out GameObject activeObj) && activeObj != null)
        {
            Debug.Log("[InteractableManager] 소화전 이미 활성화 중. 수신 방송 무시.");
            return;
        }

        CreateInteractive(1, prefab, worldPos, broadcast: false);
        Debug.Log($"[InteractableManager] 수신된 소화전 생성 완료. 월드 좌표: {worldPos}");
    }


    // 함수 이름 : MarkFaucetDone
    // 함수 기능 : faucet(class 0) 이벤트가 최초 완료되었을 때 ServerManager.OnEventCompleted()에서 호출.
    //             이후 YOLO가 faucet을 감지해도 OnDetectionsReceived에서 즉시 skip됨.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public void MarkFaucetDone()
    {
        _faucetDone = true;
        Debug.Log("[InteractableManager] Faucet 이벤트 완료 — 이후 faucet 감지 무시");
    }


    // 함수 이름 : NotifyInstanceDestroyed
    // 함수 기능 : Prefab 내부 스크립트가 자기 자신을 제거하기 직전에 호출하여
    //             activeInstances Dictionary의 참조를 정리
    // 입력 파라미터 : classId(int), instance(GameObject)
    // 리턴 타입 : void
    public void NotifyInstanceDestroyed(int classId, GameObject instance)
    {
        if (activeInstances.TryGetValue(classId, out GameObject activeObj) && activeObj == instance)
            activeInstances.Remove(classId);
    }


    //////////////// 아래는 Test용 함수 ///////////////////

    // 함수 이름 : SpawnTestFaucet
    // 함수 기능 : 테스트용 버튼에서 호출. faucet(class 0) Prefab 강제 생성
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public void SpawnTestFaucet() => SpawnTestByClassId(0);

    // 함수 이름 : SpawnTestHydrant
    // 함수 기능 : 테스트용 버튼에서 호출. hydrant(class 1) Prefab 강제 생성
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public void SpawnTestHydrant() => SpawnTestByClassId(1);

    // 함수 이름 : SpawnTestExtinguisher
    // 함수 기능 : 테스트용 버튼에서 호출. extinguisher(class 2) Prefab 강제 생성
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public void SpawnTestExtinguisher() => SpawnTestByClassId(2);

    // 함수 이름 : SpawnTestByClassId
    // 함수 기능 : 특정 class id의 Prefab을 테스트 목적으로 카메라 앞에 강제 생성
    // 입력 파라미터 : classId(int)
    // 리턴 타입 : void
    private void SpawnTestByClassId(int classId)
    {
        if (centerEyeCamera == null) return;

        GameObject prefab = GetPrefabByClassId(classId);
        if (prefab == null) return;

        if (activeInstances.TryGetValue(classId, out GameObject activeObj))
        {
            if (activeObj != null) return;
            activeInstances.Remove(classId);
        }

        if (lastSpawnTime.ContainsKey(classId) && Time.time - lastSpawnTime[classId] < spawnInterval)
            return;

        Vector3 spawnPos = GetSpawnPositionInFrontOfCamera();
        CreateInteractive(classId, prefab, spawnPos);
    }
}
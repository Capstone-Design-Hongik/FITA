// 최신화 260412
// 스크립트 이름 : WebSocketManager.cs
// 스크립트 기능 : 백엔드와의 실시간 통신(WebSocket) 및 REST HTTP 통신을 담당.
//                 이벤트를 발행하여 AnchorSharing 등 다른 스크립트가 구독하도록 함.
//                 HTTP GET/POST는 WebSocket 미연동 상태에서도 독립적으로 동작.
// 입력 파라미터 : AppStateManager.I.serverBaseUrl

using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

// 서버와 주고받는 JSON 구조 정의
[Serializable]
public class AnchorMessage
{
    public string type;       // Anchor의 타입
    public string uuid;       // 공유된 Anchor의 UUID
    public string objectType; // "faucet", "hydrant" 등
    public int floor;         // Anchor의 층수
}


[Serializable]
public class FireStateMessage
{
    public string type;       // Anchor의 타입
    public string uuid;       // 대상 앵커 UUID
    public bool isFireActive; // 불길 활성화 여부
}


[Serializable]
public class HydrantSpawnMessage
{
    public string type;        // Anchor 타입
    public string anchorUuid;  // 기준 Anchor UUID (가장 가까운 사전 설치 앵커)
    public float offsetX;      // 기준 Anchor 로컬 좌표계 기준 Offset X
    public float offsetY;      // 기준 Anchor 로컬 좌표계 기준 Offset Y
    public float offsetZ;      // 기준 Anchor 로컬 좌표계 기준 Offset Z
    public int floor;          // 소화전이 감지된 층수
}

public class WebSocketManager : MonoBehaviour
{
    public static WebSocketManager Instance;

    [Header("Network Status")]
    public bool isConnected = false;

    // 이벤트 정의 - 다른 스크립트에서 구독할 이벤트들
    public event Action<List<ulong>> OnUserListUpdated;            // 접속자 Oculus ID 리스트 갱신 시
    public event Action<AnchorMessage> OnNewAnchorReceived;        // 새로운 앵커 공유받았을 때
    public event Action<FireStateMessage> OnFireStateChanged;      // 특정 앵커의 화재 상태가 변했을 때
    public event Action<ulong> OnNewUserConnected;                 // 새 유저가 세션에 참여했을 때
    public event Action<HydrantSpawnMessage> OnHydrantSpawnReceived; // 소화전 상대 좌표 공유받았을 때


    // 함수 이름 : Awake
    // 함수 기능 : 싱글톤 초기화 및 씬 전환 시 유지
    // 입력 파라미터 : 없음
    // 리턴 타입 : 없음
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


    // 함수 이름 : Start
    // 함수 기능 : 서버 WebSocket 연결 시도
    // 입력 파라미터 : 없음
    // 리턴 타입 : 없음
    private void Start()
    {
        ConnectToServer();
    }

    // 함수 이름 : ConnectToServer
    // 함수 기능 : 백엔드 WebSocket 서버에 연결 (실제 구현은 백엔드 개발자와 협의 후 작성)
    // 입력 파라미터 : 없음
    // 리턴 타입 : 없음
    private void ConnectToServer()
    {
        // TODO: NativeWebSocket 등 라이브러리로 실제 연결 코드 작성
        Debug.Log("[WebSocket] 서버 접속 시도 중...");
        isConnected = true;
    }


    // =========================================================================
    // [발신] WebSocket 송신 함수들
    // =========================================================================

    // 함수 이름 : SendMyOculusId
    // 함수 기능 : 내 Oculus ID를 서버에 등록
    // 입력 파라미터 : myId(ulong)
    // 리턴 타입 : 없음
    public void SendMyOculusId(ulong myId)
    {
        if (!isConnected) return;
        Debug.Log($"[WebSocket] 서버에 내 Oculus ID 등록: {myId}");
        // TODO: {"type": "REGISTER_ID", "id": myId} 형태로 서버에 전송
    }

    // 함수 이름 : BroadcastNewAnchor
    // 함수 기능 : YOLO로 새로 생성, 공유된 앵커 UUID를 서버를 통해 다른 플레이어에게 알림
    // 입력 파라미터 : uuid(string), objectType(string), floor(int)
    // 리턴 타입 : 없음
    public void BroadcastNewAnchor(string uuid, string objectType, int floor)
    {
        if (!isConnected) return;
        Debug.Log($"[WebSocket] 새 앵커 브로드캐스트 요청: {uuid} ({objectType}, {floor}층)");
        // TODO: AnchorMessage를 JSON으로 직렬화하여 서버에 전송
    }

    // 함수 이름 : BroadcastHydrantSpawn
    // 함수 기능 : 현재 사용 X
    //             YOLO가 소화전을 감지했을 때, 가장 가까운 사전 설치 앵커 기준의 상대 좌표 오프셋을 서버를 통해 다른 플레이어에게 브로드캐스트.
    //             수신측은 동일한 앵커를 찾아 오프셋을 적용해 소화전 위치를 복원.
    // 입력 파라미터 : anchorUuid(string), offsetX/Y/Z(float), floor(int)
    // 리턴 타입 : void
    public void BroadcastHydrantSpawn(string anchorUuid, float offsetX, float offsetY, float offsetZ, int floor)
    {
        if (!isConnected) return;
        Debug.Log($"[WebSocket] 소화전 상대 좌표 브로드캐스트: 앵커={anchorUuid}, 오프셋=({offsetX:F2},{offsetY:F2},{offsetZ:F2}), {floor}층");
        // TODO: HydrantSpawnMessage를 JSON으로 직렬화하여 서버에 전송
    }


    // =========================================================================
    // [HTTP] REST API 함수들 — WebSocket 미연동 상태에서도 독립적으로 동작
    // =========================================================================

    // 함수 이름 : FetchAnchorsFromServer
    // 함수 기능 : 서버 DB에서 전체 앵커 레코드 목록을 HTTP GET으로 수신.
    //             Guest가 앱 시작 시 A의 앵커 UUID를 얻기 위해 호출.
    //             응답 형식: {"floorGroups": [...]} (AnchorDataWrapper 구조)
    // 입력 파라미터 : callback(Action<List<AnchorRecord>>)
    // 리턴 타입 : 없음
    public void FetchAnchorsFromServer(Action<List<AnchorRecord>> callback)
    {
        StartCoroutine(FetchAnchorsCoroutine(callback));
    }

    // 함수 이름 : FetchAnchorsCoroutine
    // 함수 기능 : FetchAnchorsFromServer의 실제 HTTP GET 처리 코루틴
    // 입력 파라미터 : callback(Action<List<AnchorRecord>>)
    // 리턴 타입 : IEnumerator
    private IEnumerator FetchAnchorsCoroutine(Action<List<AnchorRecord>> callback)
    {
        string url = $"{GetBaseUrl()}/anchors";
        Debug.Log($"[WebSocket] HTTP GET 요청: {url}");

        using UnityWebRequest request = UnityWebRequest.Get(url);
        yield return request.SendWebRequest();

        if (request.result == UnityWebRequest.Result.Success)
        {
            // 서버 응답을 AnchorDataWrapper로 역직렬화
            AnchorDataWrapper wrapper = JsonUtility.FromJson<AnchorDataWrapper>(request.downloadHandler.text);

            // floorGroups를 단일 리스트로 flatten
            List<AnchorRecord> allRecords = new List<AnchorRecord>();
            if (wrapper?.floorGroups != null)
            {
                foreach (var group in wrapper.floorGroups)
                {
                    if (group.anchors != null)
                        allRecords.AddRange(group.anchors);
                }
            }

            Debug.Log($"[WebSocket] 서버에서 {allRecords.Count}개 앵커 레코드 수신 완료.");
            callback?.Invoke(allRecords);
        }
        else
        {
            Debug.LogError($"[WebSocket] HTTP GET 실패: {request.error}");
            callback?.Invoke(null);
        }
    }

    // 함수 이름 : RegisterAnchorToServer
    // 함수 기능 : Host가 앵커를 생성할 때 서버 DB에 AnchorRecord를 HTTP POST로 등록.
    //             이후 접속하는 Guest들이 FetchAnchorsFromServer로 이 데이터를 받을 수 있음.
    // 입력 파라미터 : record(AnchorRecord)
    // 리턴 타입 : 없음
    public void RegisterAnchorToServer(AnchorRecord record)
    {
        StartCoroutine(RegisterAnchorCoroutine(record));
    }

    // 함수 이름 : RegisterAnchorCoroutine
    // 함수 기능 : RegisterAnchorToServer의 실제 HTTP POST 처리 코루틴
    // 입력 파라미터 : record(AnchorRecord)
    // 리턴 타입 : IEnumerator
    private IEnumerator RegisterAnchorCoroutine(AnchorRecord record)
    {
        string url = $"{GetBaseUrl()}/anchors";
        string json = JsonUtility.ToJson(record);

        Debug.Log($"[WebSocket] HTTP POST 요청: {url}, UUID: {record.uuid}");

        using UnityWebRequest request = new UnityWebRequest(url, "POST");
        request.uploadHandler   = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
        request.downloadHandler = new DownloadHandlerBuffer();
        request.SetRequestHeader("Content-Type", "application/json");

        yield return request.SendWebRequest();

        if (request.result == UnityWebRequest.Result.Success)
            Debug.Log($"[WebSocket] 앵커 서버 등록 성공: {record.uuid}");
        else
            Debug.LogError($"[WebSocket] 앵커 서버 등록 실패: {request.error}");
    }

    // 함수 이름 : GetBaseUrl
    // 함수 기능 : AppStateManager의 서버 URL 반환. AppStateManager 없을 경우 기본값 사용.
    // 입력 파라미터 : 없음
    // 리턴 타입 : string
    private string GetBaseUrl()
    {
        if (AppStateManager.I != null && !string.IsNullOrEmpty(AppStateManager.I.serverBaseUrl))
            return AppStateManager.I.serverBaseUrl.TrimEnd('/');
        return "http://43.203.39.23:8000";
    }


    // =========================================================================
    // [수신] 서버로부터 메시지를 받았을 때 파싱하여 이벤트를 Invoke하는 함수들
    // 백엔드 연결 후 실제 수신부에서 파싱한 뒤 아래 함수들을 호출하도록 수정
    // =========================================================================

    // 함수 이름 : ReceiveUserListFromServer
    // 함수 기능 : 서버로부터 현재 접속 유저 목록 수신 시 호출
    // 입력 파라미터 : userIds(List<ulong>)
    // 리턴 타입 : void
    public void ReceiveUserListFromServer(List<ulong> userIds)
    {
        OnUserListUpdated?.Invoke(userIds);
    }

    // 함수 이름 : ReceiveNewAnchorFromServer
    // 함수 기능 : 서버로부터 새 앵커 공유 메시지 수신 시 호출
    // 입력 파라미터 : json(string)
    // 리턴 타입 : void
    public void ReceiveNewAnchorFromServer(string json)
    {
        AnchorMessage msg = JsonUtility.FromJson<AnchorMessage>(json);
        OnNewAnchorReceived?.Invoke(msg);
    }

    // 함수 이름 : ReceiveFireStateFromServer
    // 함수 기능 : 서버로부터 화재 상태 변경 메시지 수신 시 호출
    // 입력 파라미터 : json(string)
    // 리턴 타입 : void
    public void ReceiveFireStateFromServer(string json)
    {
        FireStateMessage msg = JsonUtility.FromJson<FireStateMessage>(json);
        OnFireStateChanged?.Invoke(msg);
    }

    // 함수 이름 : ReceiveNewUserConnectedFromServer
    // 함수 기능 : 서버로부터 새 유저 접속 알림 수신 시 호출.
    // 입력 파라미터 : newUserId(ulong)
    // 리턴 타입 : void
    public void ReceiveNewUserConnectedFromServer(ulong newUserId)
    {
        Debug.Log($"[WebSocket] 신규 유저 접속 알림: {newUserId}");
        OnNewUserConnected?.Invoke(newUserId);
    }

    // 함수 이름 : ReceiveHydrantSpawnFromServer
    // 함수 기능 : 서버로부터 소화전 상대 좌표 공유 메시지 수신 시 호출.
    //             InteractableManager.HandleHydrantSpawn()이 이 이벤트를 구독함.
    // 입력 파라미터 : json(string)
    // 리턴 타입 : void
    public void ReceiveHydrantSpawnFromServer(string json)
    {
        HydrantSpawnMessage msg = JsonUtility.FromJson<HydrantSpawnMessage>(json);
        Debug.Log($"[WebSocket] 소화전 상대 좌표 수신: 앵커={msg.anchorUuid}, {msg.floor}층");
        OnHydrantSpawnReceived?.Invoke(msg);
    }
}

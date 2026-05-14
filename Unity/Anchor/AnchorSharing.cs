// 최신화 260413
// 최신화내용: IsPlatformReady 프로퍼티 추가 — Entitlement 통과 시점에 true로 설정.
//             AnchorUtilizer가 myOculusId != 0 대신 IsPlatformReady를 대기 조건으로 사용.
//             Group UUID 방식 전환으로 myOculusId 의존도 제거.

// 스크립트 이름 : AnchorSharing.cs
// 스크립트 기능 : Scene 3 전용. Oculus Platform SDK 초기화 및 내 Oculus ID 획득.
//                 IsPlatformReady — Entitlement 통과 후 true. AnchorUtilizer의 Platform 대기 조건으로 사용.
//                 WebSocket을 통해 접속 유저 목록을 갱신하고 connectedUserIds를 보관.
//                 앵커 공유(ShareAsync)는 AnchorManager, 앵커 로드는 AnchorUtilizer가 담당.
// 입력 파라미터 : 없음 (WebSocketManager 이벤트 구독)

using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using Oculus.Platform;
using Oculus.Platform.Models;

public class AnchorSharing : MonoBehaviour
{
    public static AnchorSharing Instance;

    [Header("세션 데이터")]
    public ulong myOculusId;
    public List<ulong> connectedUserIds = new List<ulong>();

    // Entitlement 통과 후 true. AnchorUtilizer가 LoadUnboundSharedAnchorsAsync 호출 전 대기에 사용.
    public bool IsPlatformReady { get; private set; } = false;


    // =========================================================================
    // Unity 생명주기
    // =========================================================================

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
    // 함수 기능 : WebSocket 이벤트 구독 및 Oculus Platform 초기화.
    //             LoadUnboundSharedAnchorsAsync 등 Meta 클라우드 API 사용 전
    //             Platform SDK가 초기화되어야 하므로 여기서 선행 처리.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void (async)
    private async void Start()
    {
        // WebSocket 이벤트 구독 (null 체크: 오프라인 테스트 시 WebSocketManager 없을 수 있음)
        if (WebSocketManager.Instance != null)
            WebSocketManager.Instance.OnUserListUpdated += UpdateUserList;

        await InitializeOculusPlatformAsync();
    }

    // 함수 이름 : OnDestroy
    // 함수 기능 : 이벤트 구독 해제
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnDestroy()
    {
        if (WebSocketManager.Instance != null)
            WebSocketManager.Instance.OnUserListUpdated -= UpdateUserList;
    }


    // =========================================================================
    // Oculus Platform 초기화
    // =========================================================================

    // 함수 이름 : InitializeOculusPlatformAsync
    // 함수 기능 : Oculus Platform SDK 초기화 및 내 Oculus ID 획득.
    //             App ID가 Unity → Oculus → Platform → Edit Settings에 설정되어 있어야 함.
    //             Entitlement 통과 즉시 IsPlatformReady = true 설정.
    //             ID 획득 성공 시 WebSocketManager에 등록 요청.
    // 입력 파라미터 : 없음
    // 리턴 타입 : Task
    private Task InitializeOculusPlatformAsync()
    {
        var tcs = new TaskCompletionSource<bool>();

        Core.AsyncInitialize().OnComplete(initMsg =>
        {
            if (initMsg.IsError)
            {
                Debug.LogError($"[AnchorSharing] Platform init failed: {initMsg.GetError().Message}");
                Debug.LogError("[AnchorSharing] Check App ID at Unity -> Oculus -> Platform -> Edit Settings.");
                tcs.SetResult(false);
                return;
            }

            Debug.Log("[AnchorSharing] Platform init success. Starting entitlement check.");

            Entitlements.IsUserEntitledToApplication().OnComplete(entitleMsg =>
            {
                if (entitleMsg.IsError)
                {
                    Debug.LogError($"[AnchorSharing] Entitlement failed: {entitleMsg.GetError().Message}");
                    tcs.SetResult(false);
                    return;
                }

                // Entitlement 통과 즉시 IsPlatformReady = true — AnchorUtilizer의 대기 조건 해제
                IsPlatformReady = true;
                Debug.Log("[AnchorSharing] Platform ready. IsPlatformReady = true. Requesting Oculus ID.");

                Users.GetLoggedInUser().OnComplete(userMsg =>
                {
                    if (!userMsg.IsError)
                    {
                        Debug.Log($"[AnchorSharing] Diagnostic > ID:{userMsg.Data?.ID} Name:{userMsg.Data?.DisplayName}");
                        myOculusId = userMsg.Data != null ? userMsg.Data.ID : 0;
                        Debug.Log($"[AnchorSharing] Oculus ID acquired: {myOculusId}");

                        if (WebSocketManager.Instance != null)
                            WebSocketManager.Instance.SendMyOculusId(myOculusId);
                    }
                    else
                    {
                        Debug.LogError($"[AnchorSharing] GetLoggedInUser failed: {userMsg.GetError().Message}");
                    }
                    tcs.SetResult(true);
                });
            });
        });

        return tcs.Task;
    }


    // =========================================================================
    // 유저 목록 관리
    // =========================================================================

    // 함수 이름 : UpdateUserList
    // 함수 기능 : WebSocketManager.OnUserListUpdated 이벤트 수신 시 호출.
    //             현재 접속 중인 유저 ID 목록을 갱신.
    // 입력 파라미터 : users(List<ulong>)
    // 리턴 타입 : void
    private void UpdateUserList(List<ulong> users)
    {
        connectedUserIds = users;
        Debug.Log($"[AnchorSharing] User list updated: {connectedUserIds.Count} connected.");
    }
}

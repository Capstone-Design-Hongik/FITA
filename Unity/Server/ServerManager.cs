// 최신화 260514
// 최신화내용: HandleLocResponse escape 감지 조건에 "You completed evacuation!" 추가.
//             HandleLocResponse 토스트 표시 조건 추가 — status "success"/"alert"일 때만 표시.
//             ("fire update", "guid update" 메시지는 토스트 미표시)
// 스크립트 이름 : ServerManager.cs
// 스크립트 기능 : Scene 3 서버 통신 통합 관리자.
//                 WebSocket 2개 (loc.py, time.py) + HTTP API 2개 (init, end)를 관리.
//                 [loc.py]  currUuid 변경 시 위치 전송 / 화재 UUID·골든타임·경로·토스트 수신
//                 [time.py] 0.5초 주기로 카메라 BASE64·이벤트 카운트 전송 / YOLO 결과·골든타임·토스트 수신
// 입력 파라미터 : goldenTime(ServerManagerGoldenTime), toastWarning(GoldenTimeToastWarning),
//                 fireManager(FireManager), interactableManager(InteractableManager),
//                 yoloEncoder(YoloEncoder)
//
// 외부 호출:
//   RefreshLocation(uuid) — AnchorUtilizer에서 가장 가까운 앵커 UUID가 바뀔 때
//   EndTraining()         — loc.py "excape success" 또는 GoldenTime 타임아웃 시


using System;
using System.Collections;
using System.Collections.Generic;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;


public class ServerManager : MonoBehaviour
{
    [Header("서버 연결 상태")]
    public bool isConnected = false;

    [Header("스크립트 인터페이스")]
    public ServerManagerGoldenTime goldenTime;
    public GoldenTimeToastWarning toastWarning;
    public FireManager fireManager;
    public InteractableManager interactableManager;
    public YoloEncoder yoloEncoder;

    [Header("전송 주기 (초)")]
    public float timeSendInterval = 0.5f; // SendToTimePyLoop()의 전송 코루틴 주기 시간 (0.5초)

    [Header("인게임 디버그 패널")]
    [SerializeField] private TMP_Text debugText; // 인게임에서 로그를 볼 수 있는 TMP_Text (Inspector 연결)

    // ───── 내부 상태 ─────
    private string userId;
    private string serverBase;
    private string currUuid    = "";

    // ───── WebSocket ─────
    private ClientWebSocket locWs;
    private ClientWebSocket timeWs;
    private CancellationTokenSource cts;

    // 수신 메시지 큐 (백그라운드 → 메인 스레드)
    private readonly Queue<string> locQueue  = new Queue<string>();
    private readonly Queue<string> timeQueue = new Queue<string>();
    private readonly object locLock  = new object();
    private readonly object timeLock = new object();


    // ───── 이벤트 완료 카운트 [Faucet=0, Hydrant=1, Extinguisher=2] ─────
    private readonly int[] _eventCounts = new int[3];


    // true = 서버(loc.py)에 현재 위치 패킷을 보내야 하는 상황 알림.
    // loc.py로의 전송은 코루틴이 아닌, 변화 발생 시마다 전송하는 방식이므로 이 변수가 true가 됐을 때 전송.
    // 위치 UUID나 층이 바뀌었거나, WebSocket이 재연결되거나, 진압 이벤트가 완료됐을 때 true로 바뀜.
    // Update()에서 true를 감지하면 SendToLocPyLoop()를 한 번 호출하고 즉시 false로 되돌림.
    private volatile bool needsLocUpdate = false;

    // 탈출 종료 중복 방지
    private bool sessionEnded = false;

    // ───── 인게임 로그 버퍼 (최근 6줄 유지, 스레드 안전) ─────
    private readonly Queue<string> _logBuffer = new Queue<string>();
    private readonly object _logLock = new object();
    private volatile bool _logDirty = false;

    public static ServerManager Instance;

    //========== Lifecycle ==========//

    private void Awake()     { Instance = this; }
    private void Start()     => StartCoroutine(Init());
    private void OnDestroy() { cts?.Cancel(); locWs?.Abort(); timeWs?.Abort(); }

    private void Update()
    {
        ProcessLocQueue();
        ProcessTimeQueue();

        if (needsLocUpdate)
        {
            needsLocUpdate = false;
            _ = SendToLocPyLoop();
        }

        if (_logDirty && debugText != null)
        {
            lock (_logLock)
            {
                debugText.text = string.Join("\n", _logBuffer);
                _logDirty = false;
            }
        }
    }


    // 함수 이름 : Log / Warn
    // 함수 기능 : Debug.Log/Warning 호출 + 인게임 debugText 버퍼에 최근 6줄 유지.
    //             백그라운드 스레드에서도 안전하게 호출 가능.
    // 입력 파라미터 : msg(string)
    // 리턴 타입 : void
    private void Log(string msg)
    {
        Debug.Log(msg);
        lock (_logLock)
        {
            _logBuffer.Enqueue(msg);
            if (_logBuffer.Count > 6) _logBuffer.Dequeue();
            _logDirty = true;
        }
    }

    private void Warn(string msg)
    {
        Debug.LogWarning(msg);
        lock (_logLock)
        {
            _logBuffer.Enqueue("[!] " + msg);
            if (_logBuffer.Count > 6) _logBuffer.Dequeue();
            _logDirty = true;
        }
    }

    private int timeLeft => goldenTime != null ? goldenTime.CurrentSeconds : 0;





    //====================================//
    //========== Initialization ==========//
    //====================================//


    // 1. AppStateManager.cs에서 userId / serverBaseUrl를 받아옴
    // 2. InteractableManager와 연결 (이벤트 완료 시점을 받을 수 있도록)
    // 3. 최초 골든타임을 HTTP로 받은 뒤 WebSocket 연결 (timeLeft = 0 상태로 연결되지 않도록)
    private IEnumerator Init()
    {
        var appStateManager = AppStateManager.I;
        userId     = appStateManager != null ? appStateManager.playerId : "C046118";
        serverBase = appStateManager != null ? appStateManager.serverBaseUrl : "http://203.249.75.57:42066";

        Log($"Init: user={userId} server={serverBase}");

        // InteractableManager에서 새 Controller가 생길 때마다 완료 이벤트 구독
        if (interactableManager != null)
            interactableManager.OnControllerCreated += ctrl => ctrl.OnAllStepsCompleted += OnEventCompleted;

        // HTTP: 초기 골든타임 요청 완료까지 대기 — timeLeft가 확정된 이후에 WebSocket 연결 시작
        yield return RequestInitGoldenTime();

        // time.py 주기 전송 루프 (WebSocket 연결 여부를 내부에서 판단)
        StartCoroutine(SendToTimePyLoop());

        cts = new CancellationTokenSource();

        // WebSocket의 loc.py를 위한 백그라운드 Task
        _ = Task.Run(() => ConnectLocAsync(), cts.Token);

        // WebSocket의 time.py를 위한 백그라운드 Task
        _ = Task.Run(() => ConnectTimeAsync(), cts.Token);
    }




    //========== 이벤트 완료 카운트 ==========//

    // 각 FBX object 이벤트가 종료되었을 때 needsLocUpdate를 true로 전환
    // -> Update() 함수를 활성화하도록 만듦.
    // HandleLocResponse()와 함께 Anchor 화재 및 이벤트 담당
    // CtrlRoot가 모든 step을 완료했을 시에 호출됨
    private void OnEventCompleted(int classId)
    {
        if (classId < 0 || classId >= _eventCounts.Length) return;
        _eventCounts[classId]++;

        // Faucet(0) 완료 → MarkFaucetDone + 최초 1회만 +30초
        if (classId == 0)
        {
            interactableManager?.MarkFaucetDone();
            if (_eventCounts[0] == 1)
                goldenTime?.UpdateGoldenTime(timeLeft + 30);
        }

        // Hydrant(1) / Extinguisher(2) 완료 = 화재 진압 → 서버에 즉시 플레이어 위치 정보 갱신 + +10초
        if (classId == 1 || classId == 2)
        {
            needsLocUpdate = true;
            goldenTime?.UpdateGoldenTime(timeLeft + 10);
        }
    }




    //=========================================//
    //========== WebSocket — loc.py ==========//
    //=========================================//


    // WebSocket의 loc.py와 연결
    private async Task ConnectLocAsync()
    {
        string url = BuildWsUrl("loc");

        while (!cts.IsCancellationRequested)
        {
            try
            {
                locWs = new ClientWebSocket();
                await locWs.ConnectAsync(new Uri(url), cts.Token).ConfigureAwait(false);
                isConnected = true;
                Log("[loc] WebSocket connected");

                // 연결 직후 현재 상태 전송
                needsLocUpdate = true;

                await ReceiveFromLocPyLoop().ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception e)
            {
                Warn($"[loc] WebSocket error: {e.Message}");
                isConnected = false;
            }

            // 자동 재연결 루프 (3000 = 3초)
            if (!cts.IsCancellationRequested)
            {
                Log("[loc] WebSocket reconnecting in 3s...");
                await Task.Delay(3000).ConfigureAwait(false);
            }
        }
    }


    // loc.py로부터 전달받은 메세지를 locQueue(str 형식 Queue)에 저장.
    private async Task ReceiveFromLocPyLoop()
    {
        var buffer = new byte[8192];
        var sb = new StringBuilder();

        while (locWs.State == WebSocketState.Open && !cts.IsCancellationRequested)
        {
            sb.Clear();
            WebSocketReceiveResult result;
            do
            {
                result = await locWs.ReceiveAsync(
                    new ArraySegment<byte>(buffer), cts.Token).ConfigureAwait(false);
                sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
            }
            while (!result.EndOfMessage);

            if (result.MessageType == WebSocketMessageType.Close) break;

            lock (locLock) locQueue.Enqueue(sb.ToString());
        }

        isConnected = false;
    }


    // loc.py로 메세지 전달
    // {"userID", "uuid", "time", "goalDist"} 패킷을 1회 전송 (변화가 있을 때만 전송)
    // RefreshLocation()과 함께 현재 위치 갱신 담당
    private async Task SendToLocPyLoop()
    {
        if (locWs?.State != WebSocketState.Open) return;
        if (string.IsNullOrEmpty(currUuid)) return; // 앵커 UUID 확정 전 전송 차단

        string json = $"{{\"userID\":\"{userId}\",\"uuid\":\"{currUuid}\",\"time\":{timeLeft}," +
                      $"\"goalDist\":{PathManager.Instance?.CurrentGoalDist ?? 0f}}}";
                        // Unity -> WebSocket Server/loc.py로 전달
                        // str userId(플레이어 ID), str uuid(현재 위치), int time(남은 골든타임), float goalDist(목표 앵커까지 거리)
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        try
        {
            await locWs.SendAsync(
                new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cts.Token
            ).ConfigureAwait(false);
        }
        catch (Exception e) { Warn($"[loc] send failed: {e.Message}"); }
    }


    // locQueue에 저장된 메세지를 꺼내 HandleLocResponse 호출
    private void ProcessLocQueue()
    {
        string msg = null;
        lock (locLock) { if (locQueue.Count > 0) msg = locQueue.Dequeue(); }
        if (msg != null) HandleLocResponse(msg);
    }



    // loc.py -> locQueue로 전달되어 저장된 메세지를 파싱.
    // 1. 골든타임 감소 시간 전달 (to. GoldenTime.cs)
    // 2. 층 전환 시 다음 층 Anchor Group GUID 로드 (to. AnchorUtilizer.cs)
    // 3. 화재 UUID 전달 (to. FireManager.cs) — 층 진입이면 진행된 상태로, 현재 층 갱신이면 처음부터
    // 4. 탈출 목표 Anchor UUID 전달 (to. PathManager.cs)
    // 5. 토스트 알림 내용 전달 (to. ToastWarning.cs)
    private void HandleLocResponse(string json)
    {
        string status = JE.String(json, "status");
        if (status == "error")
        {
            Warn($"[loc] error status: {JE.String(json, "message")}");
            return;
        }

        // loc.py는 화재 경고 시 time을 음수(-10/-20)로 전송 → 골든타임 감소
        if (JE.TryInt(json, "time", out int timeDec) && timeDec < 0)
        {
            int newTime = Mathf.Max(0, timeLeft + timeDec);
            Log($"[loc] time penalty {timeDec}s → {newTime}s");
            goldenTime?.UpdateGoldenTime(newTime);
        }

        // 층 전환: next guid 수신 시 해당 층 Anchor 로드
        string nextGuid   = JE.String(json, "next guid");
        bool isFloorChange = !string.IsNullOrEmpty(nextGuid);
        if (isFloorChange)
        {
            Log($"[loc] floor change, guid={nextGuid}");
            AnchorUtilizer.Instance?.LoadFloorByGroupGuid(nextGuid);
        }

        var fireUuids = JE.StringList(json, "fire state");
        if (fireUuids.Count == 0) fireUuids = JE.StringList(json, "fire_state");
        // fire state 키가 실제로 패킷에 포함된 경우에만 동기화
        // (키 없는 경고/안내 패킷에서 전체 진압이 일어나는 것을 방지)
        bool hasFireState = JE.HasKey(json, "fire state") || JE.HasKey(json, "fire_state");
        if (hasFireState)
        {
            Log($"[loc] fire sync: {fireUuids.Count} fires");
            fireManager?.SyncFireState(fireUuids, isFloorChange);
        }

        // 탈출 목표 Anchor UUID → PathManager.cs로 전달
        string goalUuid = JE.String(json, "goal");
        if (!string.IsNullOrEmpty(goalUuid))
            PathManager.Instance?.SetGoal(goalUuid);

        string message = JE.String(json, "message");
        // 탈출 완료 신호 — loc.py가 exit 앵커 감지 시 전송
        // 구버전 오타("excape success")와 현재 서버 메시지("You completed escape!") 모두 대응
        if (message == "You completed evacuation!" || message == "You completed escape!" || message == "excape success")
        {
            Log("[loc] escape detected → EndTraining");
            EndTraining();
            return;
        }
        // "success"(탈출 성공)와 "alert"(경고) 상태일 때만 토스트 표시
        // "fire update", "guid update"는 내부 처리용이므로 토스트 미표시
        if ((status == "success" || status == "alert") && !string.IsNullOrEmpty(message))
            toastWarning?.ShowServerMessage(message);
    }




    //=========================================//
    //========== WebSocket — time.py ==========//
    //=========================================//


    // WebSocket의 time.py와 연결
    private async Task ConnectTimeAsync()
    {
        string url = BuildWsUrl("time");

        while (!cts.IsCancellationRequested)
        {
            try
            {
                timeWs = new ClientWebSocket();
                await timeWs.ConnectAsync(new Uri(url), cts.Token).ConfigureAwait(false);
                Log("[time] WebSocket connected");

                await ReceiveFromTimePyLoop().ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception e) { Warn($"[time] WebSocket error: {e.Message}"); }

            // 자동 재연결 루프 (3000 = 3초)
            if (!cts.IsCancellationRequested)
            {
                Log("[time] WebSocket reconnecting in 3s...");
                await Task.Delay(3000).ConfigureAwait(false);
            }
        }
    }


    // time.py로부터 전달받은 메세지를 timeQueue(str 형식 Queue)에 저장.
    private async Task ReceiveFromTimePyLoop()
    {
        var buffer = new byte[8192];
        var sb = new StringBuilder();

        while (timeWs.State == WebSocketState.Open && !cts.IsCancellationRequested)
        {
            sb.Clear();
            WebSocketReceiveResult result;
            do
            {
                result = await timeWs.ReceiveAsync(
                    new ArraySegment<byte>(buffer), cts.Token).ConfigureAwait(false);
                sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
            }
            while (!result.EndOfMessage);

            if (result.MessageType == WebSocketMessageType.Close) break;

            lock (timeLock) timeQueue.Enqueue(sb.ToString());
        }
    }



    // time.py로 메세지 전달
    // {"userID", "uuid", "time", "obj[]", "img"} 패킷을 timeSendInterval마다 계속하여 전송
    // RefreshLocation(), RefreshFloor()와 함께 현재 위치 갱신 담당
    // 메인 스레드 코루틴: 카메라 캡처(GPU 접근)가 필요해 코루틴으로 실행.
    private IEnumerator SendToTimePyLoop()
    {
        while (true)
        {
            if (timeWs?.State == WebSocketState.Open)
            {
                string base64  = yoloEncoder != null ? yoloEncoder.CaptureBase64() : "";
                string objJson = $"[{_eventCounts[0]},{_eventCounts[1]},{_eventCounts[2]}]";
                string json    = $"{{\"userID\":\"{userId}\",\"uuid\":\"{currUuid}\"," +
                                 $"\"time\":{timeLeft},\"obj\":{objJson},\"img\":\"{base64}\"}}";
                                // Unity -> WebSocket Server/time.py로 전달
                                // str userId(플레이어 ID), str uuid(현재 위치), int time(남은 골든타임),
                                // int[3] obj(이벤트 완료 누적 카운트), str img(카메라프레임 base64 문자열)

                byte[] bytes   = Encoding.UTF8.GetBytes(json);
                _ = timeWs.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cts.Token)
                    .ContinueWith(t => Warn($"[time] send failed: {t.Exception?.GetBaseException().Message}"),
                        TaskContinuationOptions.OnlyOnFaulted);
            }
            yield return new WaitForSeconds(timeSendInterval);
        }
    }


    // timeQueue에 저장된 메세지를 꺼내 HandleTimeResponse 호출
    private void ProcessTimeQueue()
    {
        string msg = null;
        lock (timeLock) { if (timeQueue.Count > 0) msg = timeQueue.Dequeue(); }
        if (msg != null) HandleTimeResponse(msg);
    }




    // time.py -> timeQueue로 전달되어 저장된 메세지를 파싱.
    // 1. YOLO 결과 전달 (to. InteractableManager.cs) — {"obj":[0,1,0]} int 배열
    // 2. 골든타임 증가 시간 전달 (to. GoldenTime.cs)
    // 3. 토스트 알림 내용 전달 (to. ToastWarning.cs)
    private void HandleTimeResponse(string json)
    {
        if (JE.String(json, "status") == "error")
        {
            Warn($"[time] error status: {JE.String(json, "message")}");
            return;
        }

        // 1. YOLO 감지 결과 전달 → InteractableManager.cs
        // time.py는 {"obj": [0,1,0], ...} int 배열로 전송 (인덱스 = class ID: 0=faucet, 1=hydrant, 2=extinguisher)
        int[] objArr = JE.IntArray(json, "obj");
        if (objArr != null && interactableManager != null)
        {
            var dets = new List<Det>();
            for (int i = 0; i < objArr.Length; i++)
            {
                if (objArr[i] == 1)
                    dets.Add(new Det { cls = i, score = 1f, x1 = 0, y1 = 0, x2 = 640, y2 = 640 });
            }
            if (dets.Count > 0)
            {
                Log($"[time] YOLO detected: [{string.Join(",", Array.ConvertAll(objArr, x => x.ToString()))}]");
                interactableManager.OnDetectionsReceived(dets, 640, 640);
            }
        }

        if (JE.TryInt(json, "time", out int timeInc) && timeInc > 0)
        {
            Log($"[time] +{timeInc}s → {timeLeft + timeInc}s");
            goldenTime?.UpdateGoldenTime(timeLeft + timeInc);
        }

        // 260514 Time.py message는 toastwarning 해제
        // string message = JE.String(json, "message");
        // if (!string.IsNullOrEmpty(message))
        //     toastWarning?.ShowServerMessage(message);
    }




    //===============================================//
    //================== HTTP API ===================//
    //===============================================//



    // 최초 골든타임 값 받아오기
    private IEnumerator RequestInitGoldenTime()
    {
        string url = $"{serverBase}/time/init/{userId}";
        Log($"Init golden time: GET {url}");
        using (var req = UnityWebRequest.Get(url))
        {
            req.timeout = 10;
            yield return req.SendWebRequest();

            if (req.result == UnityWebRequest.Result.Success)
            {
                string body = req.downloadHandler.text;
                int t = 0;
                // 응답이 {"golden time": 600} 형식이거나 단순 정수(600) 형식 모두 대응
                if (!JE.TryInt(body, "golden time", out t))
                    int.TryParse(body.Trim(), out t);

                if (t > 0)
                {
                    Log($"Golden time set: {t}s");
                    goldenTime?.UpdateGoldenTime(t);
                }
                else
                    Warn($"Init: server returned 0, golden time not set. body={body}");
            }
            else
                Warn($"Init request failed: {req.error}");
        }
    }



    // 탈출 완료 또는 세션 종료 시 호출
    // EndingManager에서 호출 (현재 AnchorNUM = 99일 시)
    // 1. cts?.Cancel(), locWs?.Abort(), timeWs?.Abort()
    // 2. WebSocket이 pop 됨
    // 3. RequestTrainingEnd()를 호출함
    public void EndTraining()
    {
        if (sessionEnded) return;
        sessionEnded = true;
        Log("EndTraining called");
        cts?.Cancel();
        locWs?.Abort();
        timeWs?.Abort();
        goldenTime?.StopLocalCountdown();
        StartCoroutine(RequestTrainingEnd());
    }

    // 함수 이름 : RequestTrainingEnd
    // 함수 기능 : EndTraining() 호출 이후 서버에 훈련 종료 HTTP GET 요청.
    //             쿼리 파라미터 ?time=<남은 골든타임>을 포함해 전송하고,
    //             응답 JSON(status, obj, message)을 파싱해 EndingManager에 전달.
    // 입력 파라미터 : 없음 (timeLeft 프로퍼티에서 남은 시간 캡처)
    // 리턴 타입 : IEnumerator
    private IEnumerator RequestTrainingEnd()
    {
        int capturedTime    = timeLeft;                        // yield 전에 캡처 — 이후 골든타임이 변경되어도 영향 없음
        int capturedElapsed = goldenTime?.ElapsedSeconds ?? 0; // 실제 경과 초 캡처
        string url = $"{serverBase}/time/end/{userId}?time={capturedTime}";
        Log($"End request: time={capturedTime}s elapsed={capturedElapsed}s");
        using (var req = UnityWebRequest.Get(url))
        {
            req.timeout = 10;
            yield return req.SendWebRequest();

            if (req.result == UnityWebRequest.Result.Success)
            {
                string json    = req.downloadHandler.text;
                string status  = JE.String(json, "status")  ?? "";
                string message = JE.String(json, "message") ?? "";

                Log($"End response: status={status} msg={message}");

                EndingManager.Instance?.ShowResult(
                    status, message, capturedElapsed,
                    goldenTime?.MaxSeconds ?? capturedTime,
                    (int[])_eventCounts.Clone(),
                    userId);
            }
            else
                Warn($"End request failed: {req.error}");
        }
    }





    //======================================//
    //========== Public Interface ==========//
    //======================================//

    // Public Interface는 SendToLocPyLoop()과 함께 현재 위치 갱신을 담당함.


    // AnchorUtilizer.cs에서 호출함
    // 가장 가까운 앵커 UUID(현재 위치)가 바뀔 때 호출
    public void RefreshLocation(string newUuid)
    {
        if (currUuid == newUuid) return;
        currUuid = newUuid;
        needsLocUpdate = true;
    }





    //===============================//
    //========== 내부 헬퍼 ==========//
    //===============================//


    // "ws://서버/endpoint/userId" 형식의 URL 생성
    private string BuildWsUrl(string endpoint)
    {
        string wsBase = serverBase.TrimEnd('/')
            .Replace("https://", "wss://")
            .Replace("http://",  "ws://");
        return $"{wsBase}/{endpoint}/{userId}";
    }


}



// JSON 필드 추출 헬퍼 — key에 공백이 포함된 경우("fire state")도 대응
// Unity JsonUtility 대신 사용하는 경량 파서
internal static class JE
{
    public static string String(string json, string key)
    {
        if (json == null) return null;
        int ki = json.IndexOf("\"" + key + "\"", StringComparison.Ordinal);
        if (ki < 0) return null;
        int ci = json.IndexOf(':', ki + key.Length + 2);
        if (ci < 0) return null;
        int vs = SkipSpace(json, ci + 1);
        if (vs >= json.Length || json[vs] != '"') return null;
        int ve = json.IndexOf('"', vs + 1);
        return ve < 0 ? null : json.Substring(vs + 1, ve - vs - 1);
    }

    public static bool TryInt(string json, string key, out int value)
    {
        value = 0;
        if (json == null) return false;
        int ki = json.IndexOf("\"" + key + "\"", StringComparison.Ordinal);
        if (ki < 0) return false;
        int ci = json.IndexOf(':', ki + key.Length + 2);
        if (ci < 0) return false;
        int vs = SkipSpace(json, ci + 1);
        int ve = vs;
        while (ve < json.Length && (char.IsDigit(json[ve]) || json[ve] == '-')) ve++;
        return ve > vs && int.TryParse(json.Substring(vs, ve - vs), out value);
    }

    public static List<string> StringList(string json, string key)
    {
        var result = new List<string>();
        if (json == null) return result;
        int ki = json.IndexOf("\"" + key + "\"", StringComparison.Ordinal);
        if (ki < 0) return result;
        int ao = json.IndexOf('[', ki + key.Length + 2);
        if (ao < 0) return result;
        int ac = json.IndexOf(']', ao);
        if (ac < 0) return result;
        string inner = json.Substring(ao + 1, ac - ao - 1).Trim();
        if (string.IsNullOrEmpty(inner)) return result;
        foreach (string item in inner.Split(','))
        {
            string s = item.Trim().Trim('"');
            if (!string.IsNullOrEmpty(s)) result.Add(s);
        }
        return result;
    }

    public static int[] IntArray(string json, string key)
    {
        if (json == null) return null;
        int ki = json.IndexOf("\"" + key + "\"", StringComparison.Ordinal);
        if (ki < 0) return null;
        int ao = json.IndexOf('[', ki + key.Length + 2);
        if (ao < 0) return null;
        int ac = json.IndexOf(']', ao);
        if (ac < 0) return null;
        string inner = json.Substring(ao + 1, ac - ao - 1).Trim();
        if (string.IsNullOrEmpty(inner)) return Array.Empty<int>();
        string[] parts = inner.Split(',');
        int[] result = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i].Trim(), out result[i]))
                result[i] = 0;
        }
        return result;
    }

    // JSON에 해당 key가 존재하는지 확인 (값이 빈 배열이어도 true)
    public static bool HasKey(string json, string key) =>
        json != null && json.Contains("\"" + key + "\"");

    private static int SkipSpace(string s, int i)
    {
        while (i < s.Length && s[i] == ' ') i++;
        return i;
    }
}

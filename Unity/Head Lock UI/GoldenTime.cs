// 최신화 260514
// 최신화내용: _maxSeconds를 최초 골든타임으로만 고정 — 시간 추가 시 기준값 변동 방지.
//             표준 헤더 추가.
//             OnGoldenTimeChanged 이벤트 추가 — GoldenTimeGaugeController 게이지 연동용.
//             MaxSeconds 프로퍼티 추가 — EndingManager에 최초 골든타임 전달용.
//             ElapsedSeconds 프로퍼티 추가 — 훈련 시작 시각 기준 실제 경과 초 (골든타임 증감 무관).
// 스크립트 이름 : GoldenTime.cs (ServerManagerGoldenTime)
// 스크립트 기능 : 골든타임 카운트다운 UI 관리.
//                 ServerManager.UpdateGoldenTime(seconds) 호출로 값을 갱신하고,
//                 로컬에서 1초 단위 카운트다운을 수행.
//                 타임아웃(0초) 도달 시 ServerManager.EndTraining() 호출.
// 입력 파라미터 : goldenTimeText(TMP_Text, Inspector 연결)

using System.Collections;
using TMPro;
using UnityEngine;

public class ServerManagerGoldenTime : MonoBehaviour
{
    [Header("UI")]
    [SerializeField] private TMP_Text goldenTimeText;

    // GoldenTimeGaugeController가 구독. (currentSeconds, maxSeconds) 형태로 발행.
    public event System.Action<int, int> OnGoldenTimeChanged;

    public int CurrentSeconds { get; private set; } = -1;

    // 서버에서 받은 골든타임의 최댓값 추적 (게이지 비율 계산 기준 / EndingManager 최초 골든타임 전달용)
    private int _maxSeconds = -1;
    public int MaxSeconds => _maxSeconds;

    // 훈련 시작(최초 UpdateGoldenTime 호출) 시각 — 실제 경과 시간 계산 기준
    private float _trainStartTime = -1f;
    public int ElapsedSeconds => _trainStartTime < 0 ? 0 : Mathf.RoundToInt(Time.time - _trainStartTime);

    private Coroutine _countdownRoutine;

    private void OnDisable() => StopLocalCountdown();


    // 함수 이름 : UpdateGoldenTime
    // 함수 기능 : ServerManager.cs에 의해 호출됨.
    //             서버에서 받은 골든타임 값으로 카운트다운을 초기화하거나 재설정.
    // 입력 파라미터 : seconds(int) — 새 골든타임(초)
    // 리턴 타입 : void
    public void UpdateGoldenTime(int seconds)
    {
        if (_trainStartTime < 0) _trainStartTime = Time.time; // 최초 호출 시 훈련 시작 시각 기록
        CurrentSeconds = Mathf.Max(seconds, 0);
        if (_maxSeconds < 0) _maxSeconds = CurrentSeconds; // 최초 골든타임만 기준값으로 사용
        SetText(CurrentSeconds.ToString());
        OnGoldenTimeChanged?.Invoke(CurrentSeconds, _maxSeconds);

        if (_countdownRoutine != null)
        {
            StopCoroutine(_countdownRoutine);
            _countdownRoutine = null;
        }

        if (CurrentSeconds > 0)
            _countdownRoutine = StartCoroutine(LocalCountdownLoop());
        else
            OnTimeout(); // 이미 0이면 즉시 처리
    }


    // 함수 이름 : LocalCountdownLoop
    // 함수 기능 : 1초 간격으로 CurrentSeconds를 감소시키고, 0이 되면 OnTimeout 호출.
    // 입력 파라미터 : 없음
    // 리턴 타입 : IEnumerator
    private IEnumerator LocalCountdownLoop()
    {
        while (CurrentSeconds > 0)
        {
            yield return new WaitForSeconds(1f);
            CurrentSeconds = Mathf.Max(CurrentSeconds - 1, 0);
            SetText(CurrentSeconds.ToString());
            OnGoldenTimeChanged?.Invoke(CurrentSeconds, _maxSeconds);
        }

        _countdownRoutine = null;
        OnTimeout();
    }


    // 함수 이름 : OnTimeout
    // 함수 기능 : 골든타임이 0에 도달했을 때 호출. ServerManager.EndTraining()을 트리거.
    //             이미 세션이 종료된 경우 ServerManager 내부의 sessionEnded 가드가 중복 호출을 방지.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnTimeout()
    {
        Debug.Log("[GoldenTime] 골든타임 소진 — EndTraining() 호출");
        ServerManager.Instance?.EndTraining();
    }


    // 함수 이름 : StopLocalCountdown
    // 함수 기능 : 카운트다운 코루틴 강제 정지 (씬 종료·오브젝트 비활성화 시).
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public void StopLocalCountdown()
    {
        if (_countdownRoutine != null)
        {
            StopCoroutine(_countdownRoutine);
            _countdownRoutine = null;
        }
    }


    // 함수 이름 : SetText
    // 함수 기능 : goldenTimeText TMP 컴포넌트에 텍스트 설정.
    // 입력 파라미터 : s(string)
    // 리턴 타입 : void
    private void SetText(string s)
    {
        if (goldenTimeText != null)
            goldenTimeText.text = s;
    }
}

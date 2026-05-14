// 최신화 260514
// 최신화내용: speed 배수 제거 — 최초 골든타임 기준 1:1 비율로 게이지 감소.
//             시간 추가 시 (maxWidth-minWidth)/max*추가초 만큼 정확히 게이지 증가.
// 스크립트 이름 : GoldenTimeGaugeController.cs
// 스크립트 기능 : ServerManagerGoldenTime에서 전달받은 골든타임(current/max)을 기반으로 FillMask의 Width를 갱신하여 게이지를 표현한다.
//                 1. 서버에서 받은 시작 골든타임(max)과 현재 골든타임(current)을 이벤트로 수신한다.
//                 2. ratio = current / max 를 계산한다.
//                 3. FillMask Width를 [minWidth, maxWidth] 범위에서 선형 보간하여 적용한다.
// 입력 파라미터 : serverManager (ServerManagerGoldenTime) : (Hierarchy) ServerManager 오브젝트에 붙은 서버 매니저 스크립트 연결
//                 fillMask (RectTransform)                : (Hierarchy) GoldenTime/FillMask 오브젝트의 RectTransform 연결
//                 maxWidth (float)                        : (Inspector) 게이지가 꽉 찼을 때 FillMask Width (예: 285)
//                 minWidth (float)                        : (Inspector) 게이지가 0일 때도 남겨둘 FillMask Width (예: 60)
// 리턴 타입 : 없음 (MonoBehaviour 컴포넌트 스크립트)

using UnityEngine;

public class GoldenTimeGaugeController : MonoBehaviour
{
    [Header("Dependencies")]
    [SerializeField] private ServerManagerGoldenTime serverManager;
    [SerializeField] private RectTransform fillMask;

    [Header("Gauge Width Range")]
    [SerializeField] private float maxWidth = 290f; // 초기값(가득 찼을 때)
    [SerializeField] private float minWidth = 55f;  // 바닥값(0초일 때도 남길 폭)

    // 함수 이름 : OnEnable()
    // 함수 기능 : ServerManagerGoldenTime의 골든타임 갱신 이벤트를 구독한다.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnEnable()
    {
        if (serverManager != null)
            serverManager.OnGoldenTimeChanged += HandleGoldenTimeChanged;
    }

    // 함수 이름 : OnDisable()
    // 함수 기능 : 이벤트 구독을 해제하여 중복 호출/누수를 방지한다.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnDisable()
    {
        if (serverManager != null)
            serverManager.OnGoldenTimeChanged -= HandleGoldenTimeChanged;
    }

    // 함수 이름 : HandleGoldenTimeChanged()
    // 함수 기능 : current/max를 받아 FillMask의 Width를 갱신한다.
    //             ratio = current / max 를 그대로 사용하여 maxWidth → minWidth 선형 보간.
    //             시간이 추가되더라도 max(최초 골든타임)는 GoldenTime.cs에서 고정되므로
    //             증가량은 정확히 (maxWidth - minWidth) / max * 추가초 만큼 반영된다.
    // 입력 파라미터 :
    //      currentSeconds (int) : 현재 남은 골든타임(초). 로컬 카운트다운 값(매초 감소).
    //      maxSeconds (int)     : 최초 골든타임(초). 서버에서 처음 받은 값으로 고정.
    // 리턴 타입 : void
    private void HandleGoldenTimeChanged(int currentSeconds, int maxSeconds)
    {
        if (fillMask == null) return;

        maxSeconds = Mathf.Max(maxSeconds, 1);

        // 비율을 0~1로 클램프. 시간 추가로 current > max가 돼도 게이지는 maxWidth를 넘지 않는다.
        float ratio = Mathf.Clamp01((float)currentSeconds / maxSeconds);
        float width = Mathf.Lerp(minWidth, maxWidth, ratio);

        var size = fillMask.sizeDelta;
        size.x = width;
        fillMask.sizeDelta = size;
    }

}

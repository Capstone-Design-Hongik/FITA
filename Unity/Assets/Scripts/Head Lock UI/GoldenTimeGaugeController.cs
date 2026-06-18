// 최신화 260514
// 스크립트 이름 : GoldenTimeGaugeController.cs
// 스크립트 기능 : ServerManagerGoldenTime에서 전달받은 골든타임(current/max)을 기반으로 FillMask의 Width를 갱신하여 게이지를 표현.
//                 1. 서버에서 받은 시작 골든타임(max)과 현재 골든타임(current)을 이벤트로 수신.
//                 2. ratio = current / max 를 계산.
//                 3. FillMask Width 수행 ([minWidth, maxWidth] 범위에서 선형 보간)
// 입력 파라미터 : serverManager (ServerManagerGoldenTime) : (Hierarchy) ServerManager 오브젝트에 붙은 서버 매니저 스크립트 연결
//                 fillMask (RectTransform)                : (Hierarchy) GoldenTime/FillMask 오브젝트의 RectTransform 연결
//                 maxWidth (float)                        : (Inspector) 게이지가 꽉 찼을 때 FillMask Width (예: 285)
//                 minWidth (float)                        : (Inspector) 게이지가 0일 때도 남겨둘 FillMask Width (예: 60)

using UnityEngine;

public class GoldenTimeGaugeController : MonoBehaviour
{
    [Header("Dependencies")]
    [SerializeField] private ServerManagerGoldenTime serverManager; // 
    [SerializeField] private RectTransform fillMask;


    [Header("Gauge Width Range")]
    [SerializeField] private float maxWidth = 290f; // FillMask의 최댓값(가득 찼을 때의 Width)
    [SerializeField] private float minWidth = 55f;  // FillMask의 최솟값(잔여 골든타임이 없을 때의 Width)


    // 함수 이름 : OnEnable()
    // 함수 기능 : ServerManagerGoldenTime의 골든타임 업데이트 Event를 받아옴
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnEnable()
    {
        if (serverManager != null)
            serverManager.OnGoldenTimeChanged += HandleGoldenTimeChanged;
    }


    // 함수 이름 : OnDisable()
    // 함수 기능 : 골든타임 업데이트 Event 구독 해제
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnDisable()
    {
        if (serverManager != null)
            serverManager.OnGoldenTimeChanged -= HandleGoldenTimeChanged;
    }


    // 함수 이름 : HandleGoldenTimeChanged()
    // 함수 기능 : current/max를 받아 FillMask의 Width를 업데이트.
    //             ratio = current / max 를 그대로 사용하여 maxWidth -> minWidth 선형 보간.
    // 입력 파라미터 :  currentSeconds (int) : 현재 남은 골든타임(초). 로컬 카운트다운 값(매초 감소).
    //                  maxSeconds (int)     : 최초 골든타임(초). 서버에서 처음 받은 값으로 고정.
    // 리턴 타입 : void
    private void HandleGoldenTimeChanged(int currentSeconds, int maxSeconds)
    {
        if (fillMask == null) return;

        maxSeconds = Mathf.Max(maxSeconds, 1);

        // 비율을 0~1로 클램프.
        // 서버에서 시간을 추가로 받아와 current > max가 되어도 게이지가 maxWidth를 넘지 않도록.
        float ratio = Mathf.Clamp01((float)currentSeconds / maxSeconds);
        float width = Mathf.Lerp(minWidth, maxWidth, ratio);

        var size = fillMask.sizeDelta;
        size.x = width;
        fillMask.sizeDelta = size;
    }

}

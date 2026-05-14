// 최신화 260511
// 최신화내용: 최초 작성.
//             remainingTimeText → elapsedTimeText 변경 (경과 시간 표시로 교체).
// 스크립트 이름 : EndingPanelController.cs
// 스크립트 기능 : SuccessEnding / FailEnding World-Lock Prefab에 부착되는 컴포넌트.
//                 EndingManager가 Instantiate 후 Setup()을 호출하면 TMP_Text 슬롯에 데이터를 채운다.
//                 Quit FITA 버튼 클릭 시 Scene 1으로 돌아간다.
// 입력 파라미터 : (Inspector) userIdText, remainingTimeText, maxTimeText,
//                              faucetCountText, extinguisherCountText, hydrantCountText,
//                              failReasonText (FailEnding 전용, null 허용)

using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class EndingPanelController : MonoBehaviour
{
    [Header("공통 TMP_Text (6개)")]
    [SerializeField] private TMP_Text userIdText;
    [SerializeField] private TMP_Text elapsedTimeText;    // 경과 골든타임 MM:SS (벽시계 기준)
    [SerializeField] private TMP_Text maxTimeText;        // 최초 골든타임 MM:SS
    [SerializeField] private TMP_Text faucetCountText;
    [SerializeField] private TMP_Text extinguisherCountText;
    [SerializeField] private TMP_Text hydrantCountText;

    [Header("FailEnding 전용 TMP_Text (없으면 null)")]
    [SerializeField] private TMP_Text failReasonText;

    [Header("버튼")]
    [SerializeField] private Button quitButton;


    // 함수 이름 : Awake
    // 함수 기능 : Quit 버튼 리스너 등록
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void Awake()
    {
        if (quitButton != null)
            quitButton.onClick.AddListener(OnQuitClicked);
    }


    // 함수 이름 : Setup
    // 함수 기능 : EndingManager에서 호출. 각 TMP_Text에 결과 데이터를 채운다.
    // 입력 파라미터 : userId(string), elapsedSeconds(int), maxSeconds(int),
    //                 eventCounts(int[3] — [0]=faucet, [1]=hydrant, [2]=extinguisher),
    //                 failReason(string — 성공 시 null 또는 빈 문자열)
    // 리턴 타입 : void
    public void Setup(string userId, int elapsedSeconds, int maxSeconds,
                      int[] eventCounts, string failReason)
    {
        if (userIdText      != null) userIdText.text      = userId;
        if (elapsedTimeText != null) elapsedTimeText.text = FormatTime(elapsedSeconds);
        if (maxTimeText     != null) maxTimeText.text     = FormatTime(maxSeconds);

        if (faucetCountText       != null) faucetCountText.text       = (eventCounts != null && eventCounts.Length > 0 ? eventCounts[0] : 0).ToString();
        if (hydrantCountText      != null) hydrantCountText.text      = (eventCounts != null && eventCounts.Length > 1 ? eventCounts[1] : 0).ToString();
        if (extinguisherCountText != null) extinguisherCountText.text = (eventCounts != null && eventCounts.Length > 2 ? eventCounts[2] : 0).ToString();

        if (failReasonText != null)
            failReasonText.text = string.IsNullOrEmpty(failReason) ? "" : failReason;
    }


    // 함수 이름 : OnQuitClicked
    // 함수 기능 : Quit FITA 버튼 클릭 시 Scene 1으로 돌아간다.
    //             ServerManager.EndTraining()이 이미 WebSocket 연결을 종료했으므로 추가 정리 불필요.
    //             Scene 전환 시 Scene 3 오브젝트들이 자동 파괴되어 메모리/서버 누수 없음.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnQuitClicked()
    {
        SceneManager.LoadScene("Scene1");
    }


    // 함수 이름 : FormatTime
    // 함수 기능 : 초(int)를 MM:SS 형식 문자열로 변환
    // 입력 파라미터 : totalSeconds(int)
    // 리턴 타입 : string
    private string FormatTime(int totalSeconds)
    {
        if (totalSeconds < 0) totalSeconds = 0;
        int min = totalSeconds / 60;
        int sec = totalSeconds % 60;
        return $"{min:D2}:{sec:D2}";
    }
}

// 최신화 260514

// 스크립트 이름 : LaunchFlowController.cs
// 스크립트 기능 : Scene 1 진입 UI. 층수·UserID 입력, 카메라 권한 확인 후 Scene2로 전환
// 입력 파라미터 : currFloorInput, userIdInput, errorLabel, statusLabel

using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Android;

public class LaunchFlowController : MonoBehaviour
{
    [Header("UI Refs")]     // 로그인 모달의 TMP_InputField, TMP_Text 연결
    public TMP_InputField currFloorInput;   // 현재 층수를 입력하는 InputField
    public TMP_InputField userIdInput;      // 사용자ID(또는 admin)를 입력하는 InputField
    public TextMeshProUGUI errorLabel;      // 잘못된 ID 양식 또는 미입력 항목 존재 시 error 출력
    public TextMeshProUGUI statusLabel;     // 기타 안내메시지 출력

    [Header("Gate")]
    public GameObject startGateRoot;

    [Header("Scene")]   // Scene1(로그인 씬)에서 넘어갈 수 있는 다음 Scene 목록
    public string nextSceneName = "Scene2_Test"; // UserID 입력 시 -> Scene2
                                                 // 현재 지칭하는 "Scene2_Test"는 Scene2의 파일 상 이름
    public string adminScene = "Scene_Admin";   // "admin" 입력 시 -> Scene_Admin
    public string exhibitionScene = "Scene_Exhibition"; // "exhibition" 입력 시 -> Scene_Exhibition (현재 미사용)


    // 함수 이름 : Start()
    // 함수 기능 : 로그인 모달 진입점
    // 입력 파라미터 : 없음
    // 리턴 타입 : 없음
    void Start()
    {
        if (errorLabel != null) errorLabel.text = ""; // error 메세지는 처음에 비워둠

        // UI는 일단 무조건 열어둠 (권한 때문에 입력/버튼이 잠기지 않게)
        if (startGateRoot != null) startGateRoot.SetActive(true);           // 로그인 모달의 InputField, TMP_Text의 Parent -> 활성화
        if (statusLabel != null) statusLabel.text = "Checking Permission...";

        StartCoroutine(CheckAndRequestCameraPermission());  // 카메라 권한 허용 확인 호출
    }


    // 함수 이름 : CheckAndRequestCameraPermission()
    // 함수 기능 : 카메라 패스스루 권한을 확인
    // 입력 파라미터 : 없음
    // 리턴 타입 : IEnumerator
    IEnumerator CheckAndRequestCameraPermission()
    {
        // 이미 권한 있을 시 status 표시만 한 뒤 break
        if (Permission.HasUserAuthorizedPermission(Permission.Camera))
        {
            if (statusLabel != null) statusLabel.text = "Camera Permission Comfirmed";
            yield break;
        }

        // 권한이 없을 시 권한 요청
        if (statusLabel != null) statusLabel.text = "Requesting Camera Permission...";
        Permission.RequestUserPermission(Permission.Camera);

        // 권한 허용 대기시간 30초.
        float timeout = 30f;
        float t0 = Time.time;

        // 권한 허용 실패 시에도 UI 종료 X
        while (!Permission.HasUserAuthorizedPermission(Permission.Camera))
        {
            if (Time.time - t0 > timeout)
            {
                if (statusLabel != null)
                    statusLabel.text = "No Camera Permission Yet";
                yield break;
            }
            yield return null;
        }

        // 권한 허용 완료 status 메세지.
        if (statusLabel != null) statusLabel.text = "Camera Permission Comfirmed";
    }


    // 함수 이름 : OnClickStartDrill()
    // 함수 기능 : 로그인 모달에서 사용자의 입력을 받아 사용자 데이터 저장.
    //             UserID에 입력된 값에 따라 다음 Scene 분기 결정.
    //             로그인 모달에 대한 잘못된 입력 방지
    // 입력 파라미터 : 없음
    // 리턴 타입 : IEnumerator
    public void OnClickStartDrill()
    {
        // 서버 접속 URL 설정
        var url = AppStateManager.I.defaultServerBaseUrl;

        // UserId를 입력받음
        var rawId = userIdInput != null ? userIdInput.text?.Trim() : null;

        // 1. "admin" 입력 시 Scene_Admin으로 전환
        if (rawId == "admin")
        {
            // 층수 미입력 또는 범위 초과 시 차단
            if (!int.TryParse(currFloorInput != null ? currFloorInput.text : "", out int adminFloor)
                || adminFloor < 1 || adminFloor > 10)
            {
                if (errorLabel != null) errorLabel.text = "Floor should be a number between 1-10.";
                return;
            }
            // 입력한 층수를 AppStateManager에 저장 → AnchorManager.Start()에서 currentFloor로 적용
            if (AppStateManager.I != null) AppStateManager.I.initFloor = adminFloor;
            SceneManager.LoadScene(adminScene);
            return;
        }

        // 2. "exhibition" 입력 시 전시 데모 Scene으로 전환 (현재 미사용)
        if (rawId == "exhibition")
        {
            SceneManager.LoadScene(exhibitionScene);
            return;
        }

        // 3. 현재 층수 입력 없을 시 return
        if(!currFloorInput)
        {
            errorLabel.text = "Floor should be a number between 1-10.";
            return;
        }

        // 4. UserID 입력 없을 시 return
        if (string.IsNullOrWhiteSpace(rawId))
        {
            if (errorLabel != null) errorLabel.text = "Please enter your User ID.";
            return;
        }

        // 5. AppStateManager 미연결 시 return
        if (AppStateManager.I == null)
        {
            if (errorLabel != null) errorLabel.text = "No AppStateManager in Scene1";
            return;
        }

        // 정상 케이스 -> 입력된 층 문자열을 int로 변환하여 저장
        if (int.TryParse(currFloorInput.text, out int floor))
        {
            AppStateManager.I.initFloor = floor; // 전역 상태에 층 정보 저장
        }

        AppStateManager.I.SetConfig(url, rawId);    // URL이 가리키는 서버에 rawId 아이디로 접속
        SceneManager.LoadScene(nextSceneName);      // Scene 전환
    }
}

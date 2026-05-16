// 최신화 260514
// 최신화내용: admin 로그인 시 층수 입력 필수화 + initFloor를 AnchorManager.currentFloor에 연동
//             UserIdNormalizer 제거 — playerId에 원본 문자열 그대로 저장
//             exhibition 입력 시 Scene_Exhibition으로 전환 후 return 누락 버그 수정
// 스크립트 이름 : LaunchFlowController.cs
// 스크립트 기능 : Scene 1 진입 UI. 층수·UserID 입력, 카메라 권한 확인 후 씬 전환
// 입력 파라미터 : currFloorInput, userIdInput, errorLabel, statusLabel

using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Android;

public class LaunchFlowController : MonoBehaviour
{
    [Header("UI Refs")]
    public TMP_InputField currFloorInput;
    public TMP_InputField userIdInput;
    public TextMeshProUGUI errorLabel;
    public TextMeshProUGUI statusLabel;

    [Header("Gate")]
    public GameObject startGateRoot;

    [Header("Scene")]
    public string nextSceneName = "Scene2";
    public string adminScene = "Scene_Admin";
    public string exhibitionScene = "Scene_Exhibition";

    void Start()
    {
        if (errorLabel != null) errorLabel.text = "";

        // UI는 일단 무조건 열어둠 (권한 때문에 입력/버튼이 잠기지 않게)
        if (startGateRoot != null) startGateRoot.SetActive(true);
        if (statusLabel != null) statusLabel.text = "Checking Permission...";

        StartCoroutine(CheckAndRequestCameraPermission());
    }

    IEnumerator CheckAndRequestCameraPermission()
    {
        // 이미 있으면 바로 표시만
        if (Permission.HasUserAuthorizedPermission(Permission.Camera))
        {
            if (statusLabel != null) statusLabel.text = "Camera Permission Comfirmed";
            yield break;
        }

        if (statusLabel != null) statusLabel.text = "Requesting Camera Permission...";
        Permission.RequestUserPermission(Permission.Camera);

        // 권한은 넉넉히 기다리되, 실패해도 UI를 막지 않음
        float timeout = 30f;
        float t0 = Time.time;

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

        if (statusLabel != null) statusLabel.text = "Camera Permission Comfirmed";
    }

    public void OnClickStartDrill()
    {
        // 서버 접속 URL
        var url = AppStateManager.I.defaultServerBaseUrl;

        var rawId = userIdInput != null ? userIdInput.text?.Trim() : null;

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

        if (rawId == "exhibition")
        {
            SceneManager.LoadScene(exhibitionScene);
            return;
        }

        if(!currFloorInput)
        {
            errorLabel.text = "Floor should be a number between 1-10.";
            return;
        }

        if (string.IsNullOrWhiteSpace(rawId))
        {
            if (errorLabel != null) errorLabel.text = "Please enter your User ID.";
            return;
        }

        if (AppStateManager.I == null)
        {
            if (errorLabel != null) errorLabel.text = "No AppStateManager in Scene1";
            return;
        }

        // 입력된 층 문자열을 int로 변환하여 저장
        if (int.TryParse(currFloorInput.text, out int floor))
        {
            AppStateManager.I.initFloor = floor; // 전역 상태에 층 정보 저장
        }

        AppStateManager.I.SetConfig(url, rawId);
        SceneManager.LoadScene(nextSceneName);
    }
}

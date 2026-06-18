using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

public class VirtualKeyboardInputRouter : MonoBehaviour
{
    [Header("UI Targets")]
    public TMP_InputField serverUrlInput;
    public TMP_InputField userIdInput;

    [Header("OVR Keyboard")]
    public OVRVirtualKeyboard keyboard;   // 인스펙터에서 OVRVirtualKeyboard 컴포넌트 드래그
    public GameObject keyboardRoot;       // (선택) 키보드 오브젝트 전체 Root. API가 애매하면 이걸로 SetActive 제어

    public OVRVirtualKeyboardInputFieldTextHandlerTMP handler;

    [Header("Runtime")]
    public TMP_InputField currentTarget;

    void Awake()
    {
        // KeyboardRoot 미연결 시에는 keyboard가 붙은 GO를 루트로 사용
        if (keyboardRoot == null && keyboard != null)
            keyboardRoot = keyboard.gameObject;

        // 시작 시 가상키보드 숨김
        if (keyboardRoot != null) keyboardRoot.SetActive(false);
    }


    // ServerUrl InputField를 터치했을 때, UserID InputField에서 키보드를 실행
    public void FocusServerUrl()
    {
        currentTarget = serverUrlInput;
        if (handler != null) handler.InputField = serverUrlInput;
        OpenKeyboard();
    }


    // UserID InputField를 터치했을 때, UserID InputField에서 키보드를 실행
    public void FocusUserId()
    {
        currentTarget = userIdInput;
        if (handler != null) handler.InputField = userIdInput;
        OpenKeyboard();
    }


    // 입력 버튼
    public void OnKeyboardCommit(string s)
    {
        if (currentTarget == null) return;

        // Done/Enter 처리: Meta 키보드가 "\n" 또는 "\r"을 커밋으로 보내는 경우가 많음
        if (s == "\n" || s == "\r")
        {
            CloseKeyboard();
            // 포커스 해제(원래 화면으로 복귀 느낌)
            EventSystem.current?.SetSelectedGameObject(null);
            return;
        }

        currentTarget.text += s;
        currentTarget.caretPosition = currentTarget.text.Length;
    }


    // 백스페이스
    public void OnKeyboardBackspace()
    {
        if (currentTarget == null) return;
        var t = currentTarget.text;
        if (string.IsNullOrEmpty(t)) return;

        currentTarget.text = t.Substring(0, t.Length - 1);
        currentTarget.caretPosition = currentTarget.text.Length;
    }


    // 가상 키보드 열기
    void OpenKeyboard()
    {
        if (keyboardRoot != null) keyboardRoot.SetActive(true);

        // 2) 버전에 따라 제공되는 API가 있으면 추가로 호출(있어도 문제 없음)
    }


    // 가상 키보드 닫기
    void CloseKeyboard()
    {
        if (keyboardRoot != null) keyboardRoot.SetActive(false);

        // keyboard?.Hide(); keyboard?.Close();
    }
}

using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

public class UISelectDebugHUD : MonoBehaviour
{
    public TextMeshProUGUI label;
    public TMP_InputField server;
    public TMP_InputField userId;

    void Update()
    {
        var es = EventSystem.current;
        var sel = es != null && es.currentSelectedGameObject != null
            ? es.currentSelectedGameObject.name
            : "(none)";

        label.text =
            $"Selected: {sel}\n" +
            $"ServerFocused: {(server != null && server.isFocused)}\n" +
            $"UserFocused: {(userId != null && userId.isFocused)}\n" +
            $"A: {OVRInput.GetDown(OVRInput.Button.One)}  Trig: {(OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger) > 0.2f)}";
    }
}

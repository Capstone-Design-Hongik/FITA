using UnityEngine;
using UnityEngine.EventSystems;
using System.Collections.Generic;
using TMPro;

public class OvrUiRaycastProbe : MonoBehaviour
{
    [Header("UI Debug Output")]
    public TMP_Text label;
    public TMP_InputField server;
    public TMP_InputField userId;

    [Header("Set this to the same Transform used by OVRInputModule.Ray Transform")]
    public Transform rayTransform; // UIPointerPose

    [Header("Optional: print hits every frame (noisy)")]
    public bool verbose = false;

    public Camera eventCamera; // CenterEyeAnchor Camera를 Inspector로 넣기
    private readonly PointerEventData _ped = new PointerEventData(null);
    private readonly List<RaycastResult> _results = new List<RaycastResult>(16);

    void Update()
    {
        var es = EventSystem.current;

        // --- (1) TMP Text 출력 (요청하신 포맷 그대로 + Probe 결과 2줄만 추가) ---
        if (label != null)
        {
            var sel = es != null && es.currentSelectedGameObject != null
                ? es.currentSelectedGameObject.name
                : "(none)";

            // hits/top은 아래 Probe가 es==null에서 return할 수도 있으니 안전하게 기본값 처리
            int hits = _results != null ? _results.Count : 0;
            string top = (hits > 0 && _results[0].gameObject != null) ? _results[0].gameObject.name : "(none)";

            label.text =
                $"Selected: {sel}\n" +
                $"ServerFocused: {(server != null && server.isFocused)}\n" +
                $"UserFocused: {(userId != null && userId.isFocused)}\n" +
                $"A: {OVRInput.GetDown(OVRInput.Button.One)}  Trig: {(OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger) > 0.2f)}\n" +
                $"Hits: {hits}\n" +
                $"Top: {top}";
        }

        // --- (2) 기존 Probe 로직 (그대로) ---
        if (es == null)
        {
            Debug.LogWarning("[Probe] EventSystem.current is null");
            return;
        }

        if (rayTransform == null)
        {
            Debug.LogWarning("[Probe] rayTransform is null");
            return;
        }

        Camera cam = eventCamera;
        if (cam == null) cam = Camera.main;
        if (cam == null) cam = FindAnyObjectByType<Camera>();

        if (cam == null)
        {
            Debug.LogWarning("[Probe] No Camera found");
            return;
        }

        Vector3 worldPoint = rayTransform.position + rayTransform.forward * 2.0f;
        Vector3 sp = cam.WorldToScreenPoint(worldPoint);

        _ped.Reset();
        _ped.position = new Vector2(sp.x, sp.y);
        _ped.delta = Vector2.zero;

        _results.Clear();
        es.RaycastAll(_ped, _results);

        if (verbose)
        {
            Debug.Log($"[Probe] RaycastAll hits={_results.Count} screen=({sp.x:F0},{sp.y:F0})");
        }

        bool clickDown =
            OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger) ||
            OVRInput.GetDown(OVRInput.Button.One);

        if (clickDown)
        {
            string topLog = _results.Count > 0
                ? $"{_results[0].gameObject.name} (module={_results[0].module})"
                : "(none)";

            Debug.Log($"[Probe] ClickDown. RaycastAll hits={_results.Count}, top={topLog}, currentSelected={(es.currentSelectedGameObject ? es.currentSelectedGameObject.name : "(none)")}"); 
        }
    }
}

using UnityEngine;
using TMPro;

public class DebugRayProbe : MonoBehaviour
{
    public Transform rayTransform;     // UIPointerPose
    public TMP_Text label;             // 화면에 보이는 TMP
    public float distance = 20f;
    public LayerMask mask = ~0;        // Everything

    public bool showLine = true;
    public float lineWidth = 0.003f;
    public Transform hitCursor;    // HitCursor 넣기
    public float cursorOffset = 0.002f; // 표면에서 살짝 띄우기



    LineRenderer lr;

    void Awake()
    {
        lr = GetComponent<LineRenderer>();
        if (lr == null) lr = gameObject.AddComponent<LineRenderer>();
        lr.positionCount = 2;
        lr.widthMultiplier = 0.005f;
        lr.useWorldSpace = true;
        lr.enabled = showLine;
        lr.widthMultiplier = lineWidth;
    }

    void Update()
    {
        if (rayTransform == null) return;

        if (lr != null) lr.enabled = showLine;

        Vector3 o = rayTransform.position;
        Vector3 d = rayTransform.forward;

        bool hit = Physics.Raycast(o, d, out RaycastHit h, distance, mask, QueryTriggerInteraction.Ignore);
        Vector3 end = hit ? h.point : (o + d * distance);

        if (hitCursor != null)
        {
            if (hit)
            {
                hitCursor.gameObject.SetActive(true);
                hitCursor.position = h.point + h.normal * cursorOffset;
                hitCursor.rotation = Quaternion.LookRotation(h.normal);
            }
            else
            {
                hitCursor.gameObject.SetActive(false);
            }
        }


        lr.SetPosition(0, o);
        lr.SetPosition(1, end);

        if (label != null)
        {
            label.text =
                $"RayPos: {o.x:F2},{o.y:F2},{o.z:F2}\n" +
                $"RayFwd: {d.x:F2},{d.y:F2},{d.z:F2}\n" +
                $"PhysicsHit: {hit}\n" +
                $"HitObj: {(hit ? h.collider.gameObject.name : "(none)")}\n" +
                $"HitLayer: {(hit ? LayerMask.LayerToName(h.collider.gameObject.layer) : "-")}\n";
        }
    }
}

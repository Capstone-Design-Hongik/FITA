using UnityEngine;

public class CenterEyeProxy : MonoBehaviour
{
    // 외부에서 이 프록시를 통해 접근할 실제 카메라와 트랜스폼
    public Camera centerEyeCamera;
    public Transform centerEyeTransform;

    void Awake()
    {
        // 1. 씬에 존재하는 OVRCameraRig를 찾습니다.
        OVRCameraRig rig = Object.FindFirstObjectByType<OVRCameraRig>();

        if (rig != null)
        {
            // 2. 리그 내부에 정의된 centerEyeAnchor를 가져옵니다.
            centerEyeTransform = rig.centerEyeAnchor;
            
            if (centerEyeTransform != null)
            {
                centerEyeCamera = centerEyeTransform.GetComponent<Camera>();
            }
        }

        if (centerEyeCamera == null)
        {
            Debug.LogError("CenterEyeProxy: CenterEyeAnchor를 찾을 수 없습니다! Tag나 Hierarchy를 확인하세요.");
        }
    }
}
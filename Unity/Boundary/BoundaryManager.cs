using UnityEngine;

public class BoundaryManager : MonoBehaviour
{
    void Awake()
    {
        // 런타임에 직접 끄는 함수 대신, 현재 경계 상태를 확인하고 
        // 바운더리 시스템이 오작동하지 않도록 방어 코드만 작성합니다.
        if (OVRManager.boundary != null && OVRManager.boundary.GetConfigured())
        {
            Debug.Log("Boundary is configured. Make sure to disable 'Boundary Visibility' in OVRManager Inspector.");
        }
    }
}
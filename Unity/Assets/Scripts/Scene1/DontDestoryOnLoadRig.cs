// 스크립트 이름 : DontDestroyOnLoadRig.cs
// 스크립트 기능 : Scene 전환 시에도 특정 인스턴스를 파괴하지 않도록 설정.
//                 Inspector에서 컴포넌트로 부착하여 사용.
// 입력 파라미터 : 없음


using UnityEngine;

public class DontDestroyOnLoadRig : MonoBehaviour
{
    private static DontDestroyOnLoadRig _instance; // Singleton

    void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Destroy(gameObject);
            return;
        }
        _instance = this;
        DontDestroyOnLoad(gameObject);  
    }
}

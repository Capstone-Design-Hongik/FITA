// 최신화 260512
// 최신화내용: 최초 작성.
// 스크립트 이름 : PersistentRootManager.cs
// 스크립트 기능 : Scene2에 배치된 PersistentRoot GameObject에 부착.
//                 Awake에서 DontDestroyOnLoad를 호출하여 Scene3으로 넘어가도 파괴되지 않도록 유지.
//                 AnchorUtilizer 등 씬 간 공유 컴포넌트의 부모 역할.
// 입력 파라미터 : 없음

using UnityEngine;

public class PersistentRootManager : MonoBehaviour
{
    // 함수 이름 : Awake
    // 함수 기능 : 이 GameObject를 씬 전환 시 파괴되지 않도록 설정.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void Awake()
    {
        DontDestroyOnLoad(gameObject);
    }
}

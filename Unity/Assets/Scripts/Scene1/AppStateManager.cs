// 최신화 260512
// 스크립트 이름 : AppStateManager.cs
// 스크립트 기능 : Scene 간 공유되는 런타임 설정값(서버 URL, 플레이어 ID, 층)을 보관하는 싱글톤
// 입력 파라미터 : LaunchFlowController.cs에서 SetConfig() 호출

using UnityEngine;

public class AppStateManager : MonoBehaviour
{
    public static AppStateManager I { get; private set; } // Singleton

    [Header("Runtime Config")]
    public string serverBaseUrl; // 접속하는 서버 주소
    public string playerId;      // 접속하는 플레이어 ID.
                                 // Scene 1의 로그인 모달에서 입력받음

    [Header("Defaults")]
    public string defaultServerBaseUrl = "http://203.249.75.57:42066";  // 서버 주소 기본값
    public int initFloor;        // 접속한 플레이어의 최초 층수(현재 층수)
                                 // Scene 1의 로그인 모달에서 입력받음


    // 함수 이름 : Awake()
    // 함수 기능 : Singleton 초기화
    // 입력 파라미터 : 없음
    // 리턴 타입 : 없음
    void Awake()
    {
        if (I != null && I != this) { Destroy(gameObject); return; }
        I = this;
        DontDestroyOnLoad(gameObject); // 프로그램 종료 전까지 소멸 X

        // 서버 URL 형식 맞추기
        serverBaseUrl = NormalizeUrlOrDefault(serverBaseUrl);
    }


    // 함수 이름 : SetConfig()
    // 함수 기능 : URL, ID를 비워두고 로그인하면 디폴트값으로 등록
    // 입력 파라미터 : url(string), id(string)
    // 리턴 타입 : 없음
    public void SetConfig(string url, string id)
    {
        // 사용자가 URL을 비워두면 기본값으로 대체
        serverBaseUrl = NormalizeUrlOrDefault(url);
        playerId = id;
    }


    // 함수 이름 : NormalizaUrlOfDefault()
    // 함수 기능 : URL, ID 문자열 평탄화
    // 입력 파라미터 : url(string)
    // 리턴 타입 : string
    private string NormalizeUrlOrDefault(string url)
    {
        var trimmed = url?.Trim();
        return string.IsNullOrWhiteSpace(trimmed) ? defaultServerBaseUrl : trimmed;
    }
}
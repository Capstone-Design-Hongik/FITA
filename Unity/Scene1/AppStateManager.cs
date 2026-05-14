// 최신화 260512
// 최신화내용: playerId 타입 int → string. UserIdNormalizer 변환 불필요, 원본 문자열 그대로 보관.
// 스크립트 이름 : AppStateManager.cs
// 스크립트 기능 : 씬 간 공유되는 런타임 설정값(서버 URL, 플레이어 ID, 층)을 보관하는 싱글톤
// 입력 파라미터 : LaunchFlowController.cs에서 SetConfig() 호출

using UnityEngine;

public class AppStateManager : MonoBehaviour
{
    public static AppStateManager I { get; private set; }

    [Header("Runtime Config")]
    public string serverBaseUrl;
    public string playerId;

    [Header("Defaults")]
    public string defaultServerBaseUrl = "http://203.249.75.57:42066";
    public int initFloor;

    void Awake()
    {
        if (I != null && I != this) { Destroy(gameObject); return; }
        I = this;
        DontDestroyOnLoad(gameObject);

        // 런타임 값이 비어있다면 기본값으로 보정
        serverBaseUrl = NormalizeUrlOrDefault(serverBaseUrl);
    }

    public void SetConfig(string url, string id)
    {
        // 사용자가 URL을 비워두면 기본값으로 대체
        serverBaseUrl = NormalizeUrlOrDefault(url);
        playerId = id;
    }

    private string NormalizeUrlOrDefault(string url)
    {
        var trimmed = url?.Trim();
        return string.IsNullOrWhiteSpace(trimmed) ? defaultServerBaseUrl : trimmed;
    }
}

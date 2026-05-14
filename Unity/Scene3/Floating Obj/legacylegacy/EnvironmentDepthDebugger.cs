// 251201 최초생성 스크립트
// EnvironmentDepthDebugger 오브젝트에 컴포넌트로 붙이기.
// DepthManager 슬롯에 EnvironmentDepthManager 오브젝트 드래그앤드랍.

using Meta.XR.EnvironmentDepth;
using UnityEngine;

public class EnvironmentDepthDebugger : MonoBehaviour
{
    [Header("References")]
    public EnvironmentDepthManager depthManager;

    private bool _loggedSupported;
    private bool _loggedDepthAvailable;
    private int _lastLoggedFrame = -1;

    void Awake()
    {
        if (depthManager == null)
        {
            depthManager = FindFirstObjectByType<EnvironmentDepthManager>();
        }

        if (depthManager == null)
        {
            Debug.LogError("[DepthDebug] EnvironmentDepthManager를 씬에서 찾을 수 없습니다.");
        }
    }

    void Start()
    {
        if (!_loggedSupported)
        {
            Debug.Log($"[DepthDebug] IsSupported = {EnvironmentDepthManager.IsSupported}");
            _loggedSupported = true;
        }
    }

    void Update()
    {
        if (depthManager == null) return;

        // Depth 사용 가능해진 순간 한 번만 로그
        if (depthManager.IsDepthAvailable && !_loggedDepthAvailable)
        {
            Debug.Log("[DepthDebug] ✅ Depth textures are now available (IsDepthAvailable == true)");
            _loggedDepthAvailable = true;
        }

        if (!depthManager.IsDepthAvailable) return;

        // 프레임마다 한 번만 찍기
        if (Time.frameCount == _lastLoggedFrame) return;
        _lastLoggedFrame = Time.frameCount;

        // EnvironmentDepthManager가 Shader 글로벌로 올려준 텍스처
        var tex = Shader.GetGlobalTexture("_EnvironmentDepthTexture") as RenderTexture;
        if (tex != null)
        {
            Debug.Log($"[DepthDebug] Depth RT: {tex.width}x{tex.height}, " +
                      $"format={tex.graphicsFormat}, dim={tex.dimension}, volumeDepth={tex.volumeDepth}");
        }
    }
}

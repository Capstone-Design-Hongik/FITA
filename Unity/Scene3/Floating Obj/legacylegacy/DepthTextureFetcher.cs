using UnityEngine;

public class DepthTextureFetcher : MonoBehaviour
{
    public RenderTexture CurrentDepthRT { get; private set; }
    public Vector4 ZBufferParams { get; private set; }

    bool _nullLogged;
    bool _sizeLogged;

    void Update()
    {
        Debug.Log("[DepthFetcher] Update tick");

        var tex = Shader.GetGlobalTexture("_EnvironmentDepthTexture");

        if (tex == null)
        {
            if (!_nullLogged)
            {
                Debug.Log("[DepthFetcher] _EnvironmentDepthTexture is NULL");
                _nullLogged = true;
            }
            return;
        }

        // 여기까지 왔다는 건 텍스처는 있다는 뜻
        var rt = tex as RenderTexture;
        if (rt == null)
        {
            if (!_sizeLogged)
            {
                Debug.Log($"[DepthFetcher] _EnvironmentDepthTexture is NOT a RenderTexture. type = {tex.GetType().Name}");
                _sizeLogged = true;
            }
            return;
        }

        CurrentDepthRT = rt;
        ZBufferParams = Shader.GetGlobalVector("_EnvironmentDepthZBufferParams");

        if (!_sizeLogged)
        {
            Debug.Log($"[DepthFetcher] Depth RT size = {rt.width} x {rt.height}, ZBufferParams = {ZBufferParams}");
            _sizeLogged = true;
        }
    }
}

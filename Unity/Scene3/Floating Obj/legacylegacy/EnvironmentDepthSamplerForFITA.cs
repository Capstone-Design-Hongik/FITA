// 251201 최초생성 스크립트
// EnvironmentDepthSampler 오브젝트에 컴포넌트로 붙이기.
// DepthManager 슬롯에 EnvironmentDepthManager 붙이기

using Meta.XR.EnvironmentDepth;
using UnityEngine;
using UnityEngine.Rendering;
using TMPro;   // ← 추가

public class EnvironmentDepthSamplerForFITA : MonoBehaviour
{
    [Header("References")]
    public EnvironmentDepthManager depthManager;

    [Tooltip("CPU로 내려받을 다운샘플 해상도 (가로/세로)")]
    public int downsampleSize = 128;

    [Tooltip("디버그 로그 출력 여부")]
    public bool verboseLog = true;   // 👉 임시로 true로

    [Header("TMP Debug Output")]
    [Tooltip("min / max / center 등 통계 출력용 TMP")] 
    public TMP_Text debugStatsText;      // 예: DepthStatsText
    [Tooltip("마지막 TryGetDepthMeters 샘플 정보 출력용 TMP")]
    public TMP_Text debugSampleText;     // 예: DepthSampleText

    RenderTexture _sliceRT;
    float[] _depthBuffer;
    int _width;
    int _height;
    bool _hasData;
    bool _isReading;

    // 통계/샘플 디버그 값 저장용
    float _lastMin = 0f;
    float _lastMax = 0f;
    float _lastCenter = 0f;
    int _lastNonZeroCount = 0;
    bool _hasStats = false;

    Vector2 _lastSampleUV = Vector2.zero;
    int _lastSampleX = 0;
    int _lastSampleY = 0;
    float _lastSampleDepth = 0f;
    bool _hasSample = false;

    void Awake()
    {
        if (depthManager == null)
        {
            depthManager = FindFirstObjectByType<EnvironmentDepthManager>();
        }
    }

    void OnDestroy()
    {
        if (_sliceRT != null)
        {
            _sliceRT.Release();
            _sliceRT = null;
        }
    }

    void Update()
    {
        if (depthManager == null) return;
        if (!depthManager.IsDepthAvailable) return;
        if (_isReading) return;

        // EnvironmentDepthManager가 전역으로 올린 텍스처 가져오기
        var depthTexArray = Shader.GetGlobalTexture("_EnvironmentDepthTexture") as RenderTexture;
        if (depthTexArray == null)
        {
            if (verboseLog)
                Debug.Log("[DepthSampler] _EnvironmentDepthTexture is null");
            return;
        }

        // Tex2DArray → 2D 슬라이스용 RT 준비 (단순화: 한 눈만 사용)
        if (_sliceRT == null ||
            _sliceRT.width != downsampleSize ||
            _sliceRT.height != downsampleSize)
        {
            if (_sliceRT != null) _sliceRT.Release();

            // 단일 채널 float 포맷으로 고정
            _sliceRT = new RenderTexture(
                downsampleSize,
                downsampleSize,
                0,
                RenderTextureFormat.RFloat
            )
            {
                dimension = TextureDimension.Tex2D,
                volumeDepth = 1,
                name = "FITA_DepthSliceRT"
            };
            _sliceRT.Create();

            if (!_sliceRT.IsCreated())
            {
                Debug.LogError("[DepthSampler] Failed to create _sliceRT");
                return;
            }
        }

        // 간단히 Blit (대부분 slice 0 기준으로 샘플됨)
        Graphics.Blit(depthTexArray, _sliceRT);

        // GPU → CPU 비동기 읽기
        _isReading = true;
        AsyncGPUReadback.Request(_sliceRT, 0, request =>
        {
            _isReading = false;

            if (request.hasError)
            {
                _hasData = false;
                if (verboseLog)
                    Debug.LogWarning("[DepthSampler] AsyncGPUReadback error");
                return;
            }

            var data = request.GetData<float>();

            if (_depthBuffer == null || _depthBuffer.Length != data.Length)
            {
                _depthBuffer = new float[data.Length];
            }
            data.CopyTo(_depthBuffer);

            _width = _sliceRT.width;
            _height = _sliceRT.height;
            _hasData = true;

            // 👉 통계 계산
            float min = float.MaxValue;
            float max = float.MinValue;
            int nonZeroCount = 0;
            for (int i = 0; i < _depthBuffer.Length; i++)
            {
                float v = _depthBuffer[i];
                if (v > 0.0f)
                {
                    nonZeroCount++;
                    if (v < min) min = v;
                    if (v > max) max = v;
                }
            }

            // 중앙 픽셀 값
            int cx = _width / 2;
            int cy = _height / 2;
            int cIdx = cy * _width + cx;
            float center = (cIdx >= 0 && cIdx < _depthBuffer.Length) ? _depthBuffer[cIdx] : -1f;

            // 저장해서 Update()에서 TMP로 뿌릴 수 있게
            _lastMin = (nonZeroCount > 0) ? min : 0f;
            _lastMax = (nonZeroCount > 0) ? max : 0f;
            _lastCenter = center;
            _lastNonZeroCount = nonZeroCount;
            _hasStats = true;

            if (verboseLog)
            {
                Debug.Log($"[DepthSampler] Readback OK: {_width}x{_height}, nonZero={nonZeroCount}, min={min}, max={max}, center={center}");
            }

            // 여기서 바로 TMP 갱신해도 되지만,
            // 프레임마다 Update()에서 갱신하도록 두는 편이 안전해서
            // 텍스트 갱신은 아래 UpdateDebugTexts()에서 처리.
        });

        // 매 프레임 TMP에 텍스트 갱신
        UpdateDebugTexts();
    }

    void UpdateDebugTexts()
    {
        if (debugStatsText != null && _hasStats)
        {
            debugStatsText.text =
                $"Depth RT: {_width}x{_height}\n" +
                $"nonZero: {_lastNonZeroCount}\n" +
                $"min: {_lastMin:F3} m\n" +
                $"max: {_lastMax:F3} m\n" +
                $"center: {_lastCenter:F3} m";
        }

        if (debugSampleText != null && _hasSample)
        {
            debugSampleText.text =
                $"Sample UV: {_lastSampleUV}\n" +
                $"Pixel: ({_lastSampleX}, {_lastSampleY})\n" +
                $"Depth: {_lastSampleDepth:F3} m";
        }
    }

    /// <summary>
    /// Viewport(0~1, 좌하단 기준)에서 깊이(m 추정)를 얻는다.
    /// 성공 시 true, 실패 시 false.
    /// </summary>
    public bool TryGetDepthMeters(Vector2 viewportUV, out float depthMeters)
    {
        depthMeters = 0f;
        if (!_hasData || _depthBuffer == null || _width <= 0 || _height <= 0)
        {
            if (verboseLog)
                Debug.Log("[DepthSampler] TryGetDepthMeters: no data yet");
            return false;
        }

        int x = Mathf.Clamp(Mathf.RoundToInt(viewportUV.x * (_width - 1)), 0, _width - 1);
        int y = Mathf.Clamp(Mathf.RoundToInt(viewportUV.y * (_height - 1)), 0, _height - 1);
        int idx = y * _width + x;

        if (idx < 0 || idx >= _depthBuffer.Length)
        {
            if (verboseLog)
                Debug.Log($"[DepthSampler] TryGetDepthMeters: idx out of range ({idx})");
            return false;
        }

        depthMeters = _depthBuffer[idx];

        // 값이 너무 작거나 0이면 무효
        if (depthMeters <= 0.01f)
        {
            if (verboseLog)
                Debug.Log("[DepthSampler] depth <= 0.01 -> treated as invalid");
            return false;
        }

        if (verboseLog)
        {
            Debug.Log($"[DepthSampler] Sample at UV={viewportUV}, pixel=({x},{y}), depth={depthMeters}");
        }

        // 샘플 디버그 값 저장 → TMP에 표시
        _lastSampleUV = viewportUV;
        _lastSampleX = x;
        _lastSampleY = y;
        _lastSampleDepth = depthMeters;
        _hasSample = true;

        return true;
    }
}
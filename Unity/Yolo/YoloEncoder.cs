// 최신화 260508
// 최신화내용: Passthrough 캡처 기능 추가 — passthroughCameraAccess 연결 시 실제 패스스루 픽셀 인코딩,
//             미연결 또는 텍스처 null 시 captureCamera 렌더로 fallback.
// 스크립트 이름 : YoloEncoder.cs
// 스크립트 기능 : 패스스루 카메라(또는 가상 카메라) 프레임을 640×640 JPEG으로 캡처해 BASE64 문자열 반환.
//                 passthroughCameraAccess가 연결되어 있고 GetTexture()가 유효 텍스처를 반환하면
//                 Graphics.Blit으로 _rt에 복사 후 인코딩 (현실 세계 픽셀).
//                 연결이 없거나 텍스처가 null이면 captureCamera.Render()로 fallback (가상 씬 픽셀).
//                 반드시 메인 스레드에서 호출해야 함 (GPU 접근).
// 입력 파라미터 : captureCamera(Camera), passthroughCameraAccess(PassthroughCameraAccess, optional)

using System;
using Meta.XR;
using UnityEngine;

public class YoloEncoder : MonoBehaviour
{
    [Header("가상 씬 캡처용 (Passthrough 미사용 시 fallback)")]
    public Camera captureCamera;

    [Header("Passthrough Source (현실 카메라 캡처용, optional)")]
    [Tooltip("PassthroughCameraAccess를 연결하면 실제 Passthrough 픽셀을 캡처.\n" +
             "비워두면 captureCamera 렌더로 fallback.")]
    public PassthroughCameraAccess passthroughCameraAccess;

    [Header("Settings")]
    public int captureSize = 640;
    [Range(1, 100)]
    public int jpegQuality = 75;

    private RenderTexture _rt;
    private Texture2D _tex;


    // 함수 이름 : Awake
    // 함수 기능 : RenderTexture / Texture2D 캡처 버퍼 생성
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void Awake()
    {
        _rt  = new RenderTexture(captureSize, captureSize, 24, RenderTextureFormat.ARGB32);
        _tex = new Texture2D(captureSize, captureSize, TextureFormat.RGB24, false);
    }


    // 함수 이름 : OnDestroy
    // 함수 기능 : GPU 리소스 해제
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnDestroy()
    {
        if (_rt  != null) { _rt.Release();  Destroy(_rt);  }
        if (_tex != null) {                 Destroy(_tex); }
    }


    // 함수 이름 : CaptureBase64
    // 함수 기능 : Passthrough 또는 가상 카메라에서 640×640 프레임을 캡처해 JPEG BASE64 문자열 반환.
    //             passthroughCameraAccess가 연결되고 GetTexture()가 유효 텍스처를 반환하면 Passthrough 우선.
    //             그렇지 않으면 captureCamera 렌더로 fallback.
    //             반드시 메인 스레드에서 호출해야 함 (GPU 접근).
    // 입력 파라미터 : 없음
    // 리턴 타입 : string (BASE64 JPEG, 캡처 불가 시 string.Empty)
    public string CaptureBase64()
    {
        bool didCapture = false;

        // ── Passthrough 우선 경로 ──────────────────────────────────────
        if (passthroughCameraAccess != null && passthroughCameraAccess.IsPlaying)
        {
            Texture ptTex = passthroughCameraAccess.GetTexture();
            if (ptTex != null)
            {
                // GPU 텍스처를 _rt로 복사 (해상도 차이는 자동 스케일)
                Graphics.Blit(ptTex, _rt);
                ReadRTIntoTex();
                didCapture = true;
            }
        }

        // ── Fallback: 가상 카메라 렌더 ────────────────────────────────
        if (!didCapture)
        {
            if (captureCamera == null) return string.Empty;

            RenderTexture prevTarget = captureCamera.targetTexture;
            captureCamera.targetTexture = _rt;
            captureCamera.Render();
            captureCamera.targetTexture = prevTarget;

            ReadRTIntoTex();
        }

        byte[] jpg = _tex.EncodeToJPG(jpegQuality);
        return Convert.ToBase64String(jpg);
    }


    // 함수 이름 : ReadRTIntoTex
    // 함수 기능 : _rt(RenderTexture)에서 _tex(Texture2D)로 CPU 픽셀 읽기.
    //             CaptureBase64() 내부 공통 경로로 호출됨.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void ReadRTIntoTex()
    {
        RenderTexture prevActive = RenderTexture.active;
        RenderTexture.active = _rt;
        _tex.ReadPixels(new Rect(0, 0, captureSize, captureSize), 0, 0);
        _tex.Apply();
        RenderTexture.active = prevActive;
    }
}

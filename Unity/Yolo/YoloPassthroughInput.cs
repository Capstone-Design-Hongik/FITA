// 최신화 260308

// 스크립트 이름 : YoloPassthroughInput.cs
// 스크립트 기능 : Meta PassthroughCameraAccess(PCA)에서 매 프레임 텍스처를 받아 YOLO 추론(YoloDetector.RunDetection)을 호출한다.
//                 (옵션) runEveryNFrames 값을 통해 "N프레임당 1회"로 추론 호출 빈도를 낮춰 성능을 확보한다.
//                 (옵션) 카메라 권한 미허용 상태일 때 TMP Text로 안내 문구를 출력한다.
// 입력 파라미터 : yoloDetectorScript(YoloDetector.cs 스크립트 입력)
//                 cameraAccess(메인카메라 연결)
//                 permissionStatusText(TMP 텍스트 - 권한 안내)
// 리턴 타입 : 없음 (MonoBehaviour)
// 대상 오브젝트 : YoloSystem의 Component로 부착

using UnityEngine;
using Meta.XR;
using TMPro;

public class YoloPassthroughInput : MonoBehaviour
{
    [Header("YOLO Core")]
    public YoloDetector yoloDetectorScript;

    [Header("Meta XR Passthrough (PCA)")]
    public PassthroughCameraAccess cameraAccess;

    [Header("UI (optional)")]
    [Tooltip("카메라 권한이 없을 때 안내 문구를 출력할 TMP Text (없으면 로그만 사용)")]
    public TMP_Text permissionStatusText;

    [Header("Performance")]
    [Tooltip("YOLO 추론 호출 빈도 제어: N프레임당 1회 RunDetection 실행 (1 이상)")]
    public int runEveryNFrames = 36;

    private bool isYoloInitialized = false;

    // 내부 상태: 프레임 카운터 및 로그 스팸 방지 타이머
    private int _frameCount = 0;
    private float _nextWarnTime = 0f;

    // 권한 안내 문구(필요 시만 변경)
    private const string MSG_NO_CAMERA_PERMISSION = "Camera permission is required.";
    private const string MSG_CAMERA_PERMISSION_OK = "";



    // 함수 이름 : Start()
    // 함수 기능 : YOLO 초기화(YoloDetector.cs의 Initialize() 호출)
    //             Update()에서 패스스루(PCA) 텍스쳐를 받아 Rundetection(Texture)로 전달할 준비
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void Start()
    {
        Debug.Log("YoloPassthroughInput.Start() called (Using PCA API)");

        if (yoloDetectorScript == null)
        {
            Debug.LogError("'YoloDetector.cs' Script Not Connected");
            return;
        }

        if (cameraAccess == null)
        {
            Debug.LogError("'PassthroughCameraAccess' Component Not Connected.");
            return;
        }

        // runEveryNFrames 최소값 보정
        if (runEveryNFrames < 1) runEveryNFrames = 1;

        // 1) YOLO 모델 로드/초기화
        // [데이터 흐름] YoloPassthroughInput.cs(Start()) -> YoloDetector.cs(Initialize())
        // for. YOLO 추론 준비(모델 로드/Worker 생성/입력 레이아웃 파악/버퍼 생성)
        yoloDetectorScript.Initialize();
        isYoloInitialized = true;

        // 2) PCA 카메라 재생 로그 (패스스루를 컴포넌트 차원에서 관리함)
        Debug.Log("PCA Component Starting Aumatically.");
    }



    // 함수 이름 : Update()
    // 함수 기능 : Start() 이후 (PCA 재생 중) && (텍스처 유효) 시 프레임 단위로 Texture 확보
    //             확보한 Texture를 YoloDetector.cs의 RunDetection(Texture)로 전달
    //             전달된 Texture로 YOLO가 추론을 실행함.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void Update()
    {
        // 1. YOLO 초기화 확인
        if (!isYoloInitialized || cameraAccess == null) return;

        // 2. [수정] Meta Quest 전용 권한 체크 (OVRPermissionsRequester 사용)
        // 안드로이드 표준 Permission.Camera보다 Quest 전용 Passthrough 권한 확인이 더 정확합니다.
        bool hasPermission = OVRPermissionsRequester.IsPermissionGranted(OVRPermissionsRequester.Permission.PassthroughCameraAccess);
        if (!hasPermission)
        {
            SetPermissionText(MSG_NO_CAMERA_PERMISSION);
            return;
        }

        // 3. [추가] 권한은 있는데 카메라가 재생 중이 아닐 때의 예외 처리
        if (!cameraAccess.IsPlaying)
        {
            // 권한 허용 직후에는 카메라가 준비되는 시간이 필요할 수 있습니다.
            SetPermissionText("Waiting for Passthrough Camera to start...");
            return;
        }

        // 4. 모든 준비 완료 시 텍스트 제거
        SetPermissionText(MSG_CAMERA_PERMISSION_OK);

        // 5. 텍스처 확보
        Texture passthroughTexture = cameraAccess.GetTexture();
        if (passthroughTexture == null)
        {
            if (Time.time >= _nextWarnTime)
            {
                Debug.LogWarning("Waiting for PCA Texture (Texture is Null)...");
                _nextWarnTime = Time.time + 1.0f;
            }
            return;
        }

        // 6. YOLO 추론 빈도 제어 (N프레임당 1회)
        _frameCount++;
        if (_frameCount >= 1000000) _frameCount = 0; // _frameCount 오버플로우 방지.
        if (runEveryNFrames > 1 && (_frameCount % runEveryNFrames) != 0)
            return;

        // 7. 추론 실행
        Debug.LogWarning("Calling RunDetection()");
        yoloDetectorScript.RunDetection(passthroughTexture);
    }



    // 함수 이름 : SetPermissionText()
    // 함수 기능 : permissionStatusText가 연결되어 있을 때만 권한 상태 안내 문구를 출력/갱신한다.
    //             (텍스트가 동일하면 갱신하지 않아 불필요한 UI 업데이트를 줄임)
    // 입력 파라미터 : msg(string)
    // 리턴 타입 : void
    private void SetPermissionText(string msg)
    {
        if (permissionStatusText == null) return;
        if (permissionStatusText.text == msg) return;
        permissionStatusText.text = msg;
    }
}

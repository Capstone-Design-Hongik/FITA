// 최신화 260512
// 최신화 내용: 소화분말 파티클 지원 추가 — Step4B(391~525) 시작 시 재생, 종료 시 정지.
//             260512 이전: 단계 진행 방식 변경 — PinTouchArea/HoseTouchArea/HandleTouchArea 충돌 감지 제거.
//             Faucet/Hydrant와 동일하게 각 Modal의 버튼(buttonUse_2/3/4)을 눌러 단계 진행.
//             UpdateTouchAreas() 및 TouchArea 필드 제거.
//             OnPinTouchPressed → OnStep2UsePressed,
//             OnHoseTouchPressed → OnStep3UsePressed,
//             OnHandleGripStarted → OnStep4UsePressed 로 rename.

// 스크립트 이름 : CtrlRoot_Extinguisher.cs
// 스크립트 기능 : 소화기 인터랙티브 Prefab 전용 단계 컨트롤러
//                 1. 최초 생성 시 frame 1 정지 + Modal_1 활성화
//                 2. Modal_1 Button_Use → 1~35 재생 후 35에서 정지
//                 3. Modal_2 Button_Use → 36~150 재생 후 150에서 정지
//                 4. Modal_3 Button_Use → 151~280 재생 후, 이어서 281~390 자동 재생 후 390에서 정지
//                 5. Modal_4 Button_Use → 391~525 재생 후 1초 fade-out 뒤 제거
//                 6. 1단계 Use 전에는 4초 inactivity, Use 이후엔 8초 inactivity 적용
//                 7. Quit 버튼은 모든 Modal에서 공통으로 0.5초 지연 삭제
//                 8. Modal_1은 base 수직 정렬 이후 X축 45도 기울기 추가 적용 (나머지 Modal 및 FBX는 수직 유지)
// 입력 파라미터 : objectRoot, fbxRoot, guideClip, Modal_1~4, frame 구간값
// 리턴 타입 : 없음 (MonoBehaviour)

using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

public class CtrlRoot_Extinguisher : InteractableGuideControllerBase
{
    [Serializable]
    public struct FrameRange
    {
        public int startFrame;
        public int endFrame;
    }

    public enum ExtinguisherGuideState
    {
        Intro_WaitUse,          // frame 1 정지, Modal_1
        Step1_Playing,          // 1~35 재생
        Step1_WaitUse,          // 35 정지, Modal_2
        Step2_Playing,          // 36~150 재생
        Step2_WaitUse,          // 150 정지, Modal_3
        Step3_Playing,          // 151~280 재생
        Step4A_Playing,         // 281~390 자동 재생
        Step4_WaitUse,          // 390 정지, Modal_4
        Step4B_Playing,         // 391~525 재생
        Closed
    }

    [Header("Legacy Clip Playback")]
    public GameObject fbxRoot;              // AnimationClip.SampleAnimation을 적용할 루트
    public AnimationClip guideClip;         // 하나의 긴 FBX 애니메이션 클립
    public float fallbackFps = 25f;         // clip frameRate가 0일 때 사용할 fps

    [Header("Frame Ranges")]
    public FrameRange step1Frames = new FrameRange { startFrame = 1, endFrame = 150 }; // 1-35로 수정해야 함
    public FrameRange step2Frames = new FrameRange { startFrame = 151, endFrame = 280 }; // 36-150
    public FrameRange step3Frames = new FrameRange { startFrame = 281, endFrame = 390 }; // 151-280
    public FrameRange step4IntroFrames = new FrameRange { startFrame = 391, endFrame = 392 }; // 281-390
    public FrameRange step4SprayFrames = new FrameRange { startFrame = 393, endFrame = 525 }; //391-525

    [Header("Particle")]
    // FBX 내 호스 끝 위치에 자식으로 배치된 소화분말 파티클 시스템.
    // Play On Awake OFF, Looping ON으로 설정. Step4B 시작 시 재생, 종료 시 정지.
    public ParticleSystem powderParticle;

    [Header("UI References")]
    public Button buttonUse;             // Modal_1의 Use 버튼
    public Button buttonUse_2;           // Modal_2의 Use 버튼
    public Button buttonUse_3;           // Modal_3의 Use 버튼
    public Button buttonUse_4;           // Modal_4의 Use 버튼
    public Button buttonQuit_1;          // Modal_1의 Quit 버튼
    public Button buttonQuit_2;          // Modal_2의 Quit 버튼
    public Button buttonQuit_3;          // Modal_3의 Quit 버튼
    public Button buttonQuit_4;          // Modal_4의 Quit 버튼

    private ExtinguisherGuideState currentState = ExtinguisherGuideState.Intro_WaitUse;
    private Coroutine playRoutine;
    private float clipFps;


    // 함수 이름 : OnInitialized()
    // 함수 기능 : 공통 베이스 초기화 이후 소화기 상태머신 초기화
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    protected override void OnInitialized()
    {
        clipFps = (guideClip != null && guideClip.frameRate > 0f) ? guideClip.frameRate : fallbackFps;

        // 초기 상태: frame 1에 정지
        SampleFrame(step1Frames.startFrame);

        // Modal_1만 활성화
        SetCurrentModal(0);

        // 최초 1단계는 4초 inactivity 정책
        ArmIntroTimeout();

        // UI 버튼 리스너 연결
        if (buttonUse   != null) buttonUse.onClick.AddListener(OnUsePressed);
        if (buttonUse_2 != null) buttonUse_2.onClick.AddListener(OnStep2UsePressed);
        if (buttonUse_3 != null) buttonUse_3.onClick.AddListener(OnStep3UsePressed);
        if (buttonUse_4 != null) buttonUse_4.onClick.AddListener(OnStep4UsePressed);
        if (buttonQuit_1 != null) buttonQuit_1.onClick.AddListener(OnQuitPressed);
        if (buttonQuit_2 != null) buttonQuit_2.onClick.AddListener(OnQuitPressed);
        if (buttonQuit_3 != null) buttonQuit_3.onClick.AddListener(OnQuitPressed);
        if (buttonQuit_4 != null) buttonQuit_4.onClick.AddListener(OnQuitPressed);
    }


    // 함수 이름 : LateUpdate()
    // 함수 기능 : base의 수직 정렬(FaceCameraYawOnly)이 완료된 뒤,
    //             Modal_1(Intro_WaitUse 단계)에만 X축 45도 기울기를 추가로 적용.
    //             grab 중에는 base가 modal을 갱신하지 않으므로 여기서도 스킵.
    //             매 프레임 재계산하므로 소화기 위치가 바뀌어도 올바르게 유지됨.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    protected override void LateUpdate()
    {
        base.LateUpdate(); // objectRoot 수직 정렬 + modal 위치/yaw 정렬

        if (!initialized || isClosing || isObjectGrabbed) return;
        if (currentState != ExtinguisherGuideState.Intro_WaitUse) return;
        if (modals == null || modals.Length == 0 || modals[0] == null) return;

        // base가 yaw만 정렬한 후, Modal_1에만 X축 45도 기울기 덮어씀
        Vector3 euler = modals[0].transform.rotation.eulerAngles;
        modals[0].transform.rotation = Quaternion.Euler(45f, euler.y, euler.z);
    }


    // 함수 이름 : OnPassiveInteraction()
    // 함수 기능 : 단계는 안 넘어가지만 사용자가 실제로 상호작용한 경우 inactivity timer 갱신
    //             Intro 단계에서는 4초, Use 이후 단계에서는 8초 정책 적용
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    protected override void OnPassiveInteraction()
    {
        if (currentState == ExtinguisherGuideState.Intro_WaitUse ||
            currentState == ExtinguisherGuideState.Step1_Playing)
        {
            ArmIntroTimeout();
        }
        else if (currentState != ExtinguisherGuideState.Closed)
        {
            ArmActiveTimeout();
        }
    }


    // 함수 이름 : OnPinTouchPressed / OnHoseTouchPressed / OnHandleGripStarted
    // 함수 기능 : GuideTouchAreaRelay, GuideObjectGrabRelay 컴파일 참조 유지용.
    //             Touch/Grip 영역은 사용하지 않으므로 각 버튼 메서드로 위임만 함.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public void OnPinTouchPressed()   => OnStep2UsePressed();
    public void OnHoseTouchPressed()  => OnStep3UsePressed();
    public void OnHandleGripStarted() => OnStep4UsePressed();


    // 함수 이름 : OnUsePressed()
    // 함수 기능 : Modal_1의 Use 버튼이 눌리면 Step1(1~35) 재생 시작
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public void OnUsePressed()
    {
        if (isClosing) return;
        if (currentState != ExtinguisherGuideState.Intro_WaitUse) return;

        ArmActiveTimeout();
        PlayRange(step1Frames, ExtinguisherGuideState.Step1_Playing, OnStep1Finished);
    }


    // 함수 이름 : OnStep2UsePressed()
    // 함수 기능 : Modal_2의 Use 버튼이 눌리면 Step2(36~150) 재생
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public void OnStep2UsePressed()
    {
        if (isClosing) return;
        if (currentState != ExtinguisherGuideState.Step1_WaitUse) return;

        ArmActiveTimeout();
        PlayRange(step2Frames, ExtinguisherGuideState.Step2_Playing, OnStep2Finished);
    }


    // 함수 이름 : OnStep3UsePressed()
    // 함수 기능 : Modal_3의 Use 버튼이 눌리면
    //             Step3(151~280) 재생 후, 이어서 Step4A(281~390) 자동 재생
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public void OnStep3UsePressed()
    {
        if (isClosing) return;
        if (currentState != ExtinguisherGuideState.Step2_WaitUse) return;

        ArmActiveTimeout();

        // 151~280 후, 281~390 자동 재생으로 이어짐
        PlayRange(step3Frames, ExtinguisherGuideState.Step3_Playing, () =>
        {
            PlayRange(step4IntroFrames, ExtinguisherGuideState.Step4A_Playing, OnStep4IntroFinished);
        });
    }


    // 함수 이름 : OnStep4UsePressed()
    // 함수 기능 : Modal_4의 Use 버튼이 눌리면 마지막 분사 구간(391~525) 재생 시작
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public void OnStep4UsePressed()
    {
        if (isClosing) return;
        if (currentState != ExtinguisherGuideState.Step4_WaitUse) return;

        ArmActiveTimeout();
        powderParticle?.Play();
        PlayRange(step4SprayFrames, ExtinguisherGuideState.Step4B_Playing, OnFinalSegmentFinished);
    }


    // 함수 이름 : OnStep1Finished()
    // 함수 기능 : 1~35 재생 종료 후 frame 35에서 정지, Modal_2 활성화
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnStep1Finished()
    {
        currentState = ExtinguisherGuideState.Step1_WaitUse;
        SampleFrame(step1Frames.endFrame);
        SetCurrentModal(1);
        ArmActiveTimeout();
    }


    // 함수 이름 : OnStep2Finished()
    // 함수 기능 : 36~150 재생 종료 후 frame 150에서 정지, Modal_3 활성화
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnStep2Finished()
    {
        currentState = ExtinguisherGuideState.Step2_WaitUse;
        SampleFrame(step2Frames.endFrame);
        SetCurrentModal(2);
        ArmActiveTimeout();
    }


    // 함수 이름 : OnStep4IntroFinished()
    // 함수 기능 : 281~390 자동 재생 종료 후 frame 390에서 정지, Modal_4 활성화
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnStep4IntroFinished()
    {
        currentState = ExtinguisherGuideState.Step4_WaitUse;
        SampleFrame(step4IntroFrames.endFrame);
        SetCurrentModal(3);
        ArmActiveTimeout();
    }


    // 함수 이름 : OnFinalSegmentFinished()
    // 함수 기능 : 391~525 재생 종료 후 1초 fade-out으로 종료
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnFinalSegmentFinished()
    {
        currentState = ExtinguisherGuideState.Closed;
        powderParticle?.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        OnAllStepsCompleted?.Invoke(detectedClassId);
        CloseSelf(true, 1.0f);
    }


    // 함수 이름 : PlayRange()
    // 함수 기능 : 지정 프레임 구간을 재생하는 공통 진입 함수
    // 입력 파라미터 : range(FrameRange), playingState(ExtinguisherGuideState), onComplete(Action)
    // 리턴 타입 : void
    private void PlayRange(FrameRange range, ExtinguisherGuideState playingState, Action onComplete)
    {
        if (playRoutine != null)
            StopCoroutine(playRoutine);

        currentState = playingState;
        playRoutine = StartCoroutine(CoPlayFrameRange(range.startFrame, range.endFrame, onComplete));
    }


    // 함수 이름 : CoPlayFrameRange()
    // 함수 기능 : Legacy 방식으로 clip을 프레임 구간 단위 수동 샘플링하여 재생
    //             하나의 긴 FBX clip을 여러 단계로 나눠 deterministic하게 재생하기 위함
    // 입력 파라미터 : startFrame(int), endFrame(int), onComplete(Action)
    // 리턴 타입 : IEnumerator
    private IEnumerator CoPlayFrameRange(int startFrame, int endFrame, Action onComplete)
    {
        if (guideClip == null || fbxRoot == null) yield break;

        float startTime = FrameToTime(startFrame);
        float endTime = FrameToTime(endFrame);

        float currentTime = startTime;

        while (currentTime < endTime)
        {
            currentTime += Time.deltaTime;
            if (currentTime > endTime) currentTime = endTime;

            guideClip.SampleAnimation(fbxRoot, currentTime);
            yield return null;
        }

        // 마지막 프레임에 정확히 고정
        guideClip.SampleAnimation(fbxRoot, endTime);

        playRoutine = null;
        onComplete?.Invoke();
    }


    // 함수 이름 : FrameToTime()
    // 함수 기능 : frame 번호를 clip 내부 시간(sec)으로 변환
    // 입력 파라미터 : frame(int)
    // 리턴 타입 : float
    private float FrameToTime(int frame)
    {
        // frame 1 = time 0초로 맞추기 위해 (frame - 1) 사용
        return Mathf.Max(0f, (frame - 1) / clipFps);
    }


    // 함수 이름 : SampleFrame()
    // 함수 기능 : 특정 프레임에 즉시 정지 상태로 샘플링
    // 입력 파라미터 : frame(int)
    // 리턴 타입 : void
    private void SampleFrame(int frame)
    {
        if (guideClip == null || fbxRoot == null) return;
        guideClip.SampleAnimation(fbxRoot, FrameToTime(frame));
    }
}

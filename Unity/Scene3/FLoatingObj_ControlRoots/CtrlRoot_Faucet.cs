// 최신화 260430
// 최신화 내용: 신규 작성 - Faucet_FBX 인터랙티브 단계 컨트롤러
//              260430 수정: OnInitialized에 StopAllFbxAnimations 추가.
//                           Play Automatically 체크된 FBX Animation 컴포넌트가
//                           SampleAnimation 결과를 덮어쓰는 문제 방지.
//                           towelObject 추가 — 씬의 CenterEyeCamera 자식으로 사전 배치된
//                           Towel 오브젝트를 최종 완료 시 SetActive(true)로 활성화.

// 스크립트 이름 : CtrlRoot_Faucet.cs
// 스크립트 기능 : 소화전(Faucet) 인터랙티브 Prefab 전용 단계 컨트롤러
//                 1. 최초 생성 시 frame 0 정지 + Modal_1 활성화
//                 2. Modal_1 Button_Use → 0~50 프레임 재생 후 50에서 정지
//                 3. Modal_2 Button_Use → 51~235 프레임 재생 후 정지
//                    (각 FBX 클립 최대 프레임에서 자동 클램프됨:
//                     Fabric=235, FaucetBody/Head=173, Water=135)
//                 4. Modal_3 Button_Use → Faucet 전체 fade-out 후 제거
//                 5. 1단계 Use 전에는 4초 inactivity, Use 이후엔 8초 inactivity 적용
//                 6. Quit 버튼은 모든 Modal에서 공통으로 0.5초 지연 삭제
//                 7. 복수의 FBX 클립을 동일 타임라인으로 동기 샘플링
// 입력 파라미터 : objectRoot(Transform), fbxEntries(FbxEntry[]), modals(GameObject[]),
//                 buttonUse_1~3(Button), buttonQuit_1~3(Button)
// 리턴 타입 : 없음 (MonoBehaviour)

using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

public class CtrlRoot_Faucet : InteractableGuideControllerBase
{
    [Serializable]
    public struct FrameRange
    {
        public int startFrame;
        public int endFrame;
    }

    // 복수 FBX 클립을 Inspector에서 쌍으로 연결하기 위한 구조체
    [Serializable]
    public struct FbxEntry
    {
        public GameObject fbxRoot;   // AnimationClip.SampleAnimation을 적용할 FBX 루트
        public AnimationClip clip;   // 해당 FBX의 Legacy 애니메이션 클립
    }

    public enum FaucetGuideState
    {
        Intro_WaitUse,       // frame 0 정지, Modal_1
        Step1_Playing,       // 0~50 재생 중
        Step2_WaitUse,       // 50 정지, Modal_2
        Step2_Playing,       // 51~235 재생 중
        Step3_WaitComplete,  // 235 정지, Modal_3
        Closed
    }

    [Header("Legacy Clip Playback")]
    public FbxEntry[] fbxEntries;       // Fabric / FaucetBody / FaucetHead / Water 순서로 연결
    public float fallbackFps = 25f;     // clip frameRate가 0일 때 사용할 fps

    [Header("Frame Ranges")]
    public FrameRange step1Frames = new FrameRange { startFrame = 0, endFrame = 50 };
    public FrameRange step2Frames = new FrameRange { startFrame = 51, endFrame = 235 };

    [Header("Scene References")]
    // 씬의 CenterEyeCamera 자식으로 사전 배치된 Towel 오브젝트.
    // 위치/회전/스케일은 Editor에서 직접 설정. 최종 완료 시 SetActive(true).
    public GameObject towelObject;

    [Header("UI References")]
    public Button buttonUse_1;          // Modal_1의 Use 버튼
    public Button buttonUse_2;          // Modal_2의 Use 버튼
    public Button buttonUse_3;          // Modal_3의 Use 버튼 (최종 종료)
    public Button buttonQuit_1;         // Modal_1의 Quit 버튼
    public Button buttonQuit_2;         // Modal_2의 Quit 버튼
    public Button buttonQuit_3;         // Modal_3의 Quit 버튼

    private FaucetGuideState currentState = FaucetGuideState.Intro_WaitUse;
    private Coroutine playRoutine;
    private float clipFps;


    // 함수 이름 : OnInitialized()
    // 함수 기능 : 공통 베이스 초기화 이후 소화전 상태머신 초기화
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    protected override void OnInitialized()
    {
        // fps 결정: 첫 번째 유효 clip의 frameRate 사용, 없으면 fallbackFps
        clipFps = fallbackFps;
        if (fbxEntries != null)
        {
            foreach (FbxEntry entry in fbxEntries)
            {
                if (entry.clip != null && entry.clip.frameRate > 0f)
                {
                    clipFps = entry.clip.frameRate;
                    break;
                }
            }
        }

        // FBX Animation 컴포넌트의 자동 재생 중단
        // Play Automatically가 체크된 FBX는 매 프레임 LateUpdate에서 transform을 덮어씌워
        // SampleAnimation()으로 설정한 값을 무효화하므로 반드시 중단해야 함
        StopAllFbxAnimations();

        // 초기 상태: frame 0에 정지
        SampleAllFrames(step1Frames.startFrame);

        // Modal_1만 활성화
        SetCurrentModal(0);

        // 최초 1단계는 4초 inactivity 정책
        ArmIntroTimeout();

        // UI 버튼 리스너 연결
        if (buttonUse_1 != null) buttonUse_1.onClick.AddListener(OnStep1UsePressed);
        if (buttonUse_2 != null) buttonUse_2.onClick.AddListener(OnStep2UsePressed);
        if (buttonUse_3 != null) buttonUse_3.onClick.AddListener(OnStep3UsePressed);
        if (buttonQuit_1 != null) buttonQuit_1.onClick.AddListener(OnQuitPressed);
        if (buttonQuit_2 != null) buttonQuit_2.onClick.AddListener(OnQuitPressed);
        if (buttonQuit_3 != null) buttonQuit_3.onClick.AddListener(OnQuitPressed);
    }


    // 함수 이름 : StopAllFbxAnimations()
    // 함수 기능 : fbxEntries에 등록된 모든 FBX 오브젝트의 Legacy Animation 컴포넌트를 중단.
    //             FBX에 Play Automatically가 체크되어 있으면 매 프레임 LateUpdate에서
    //             transform을 덮어써 SampleAnimation() 결과를 무효화하므로 반드시 호출해야 함.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void StopAllFbxAnimations()
    {
        if (fbxEntries == null) return;

        foreach (FbxEntry entry in fbxEntries)
        {
            if (entry.fbxRoot == null) continue;
            entry.fbxRoot.GetComponent<Animation>()?.Stop();
        }
    }


    // 함수 이름 : OnPassiveInteraction()
    // 함수 기능 : 단계는 안 넘어가지만 사용자가 실제로 상호작용한 경우 inactivity timer 갱신
    //             Intro 단계에서는 4초, Use 이후 단계에서는 8초 정책 적용
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    protected override void OnPassiveInteraction()
    {
        if (currentState == FaucetGuideState.Intro_WaitUse ||
            currentState == FaucetGuideState.Step1_Playing)
        {
            ArmIntroTimeout();
        }
        else if (currentState != FaucetGuideState.Closed)
        {
            ArmActiveTimeout();
        }
    }


    // 함수 이름 : OnStep1UsePressed()
    // 함수 기능 : Modal_1의 Use 버튼이 눌리면 0~50 프레임 재생 시작
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public void OnStep1UsePressed()
    {
        if (isClosing) return;
        if (currentState != FaucetGuideState.Intro_WaitUse) return;

        ArmActiveTimeout();
        PlayRange(step1Frames, FaucetGuideState.Step1_Playing, OnStep1Finished);
    }


    // 함수 이름 : OnStep2UsePressed()
    // 함수 기능 : Modal_2의 Use 버튼이 눌리면 51~235 프레임 재생 시작
    //             각 FBX는 자신의 최대 프레임(Fabric:235, Body/Head:173, Water:135)에서 자동 클램프됨
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public void OnStep2UsePressed()
    {
        if (isClosing) return;
        if (currentState != FaucetGuideState.Step2_WaitUse) return;

        ArmActiveTimeout();
        PlayRange(step2Frames, FaucetGuideState.Step2_Playing, OnStep2Finished);
    }


    // 함수 이름 : OnStep3UsePressed()
    // 함수 기능 : Modal_3의 Use 버튼이 눌리면 Faucet 전체를 fade-out 후 제거
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public void OnStep3UsePressed()
    {
        if (isClosing) return;
        if (currentState != FaucetGuideState.Step3_WaitComplete) return;

        currentState = FaucetGuideState.Closed;
        OnFinalStepFinished();
    }


    // 함수 이름 : OnStep1Finished()
    // 함수 기능 : 0~50 재생 종료 후 frame 50에서 정지, Modal_2 활성화
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnStep1Finished()
    {
        currentState = FaucetGuideState.Step2_WaitUse;
        SampleAllFrames(step1Frames.endFrame);
        SetCurrentModal(1);
        ArmActiveTimeout();
    }


    // 함수 이름 : OnStep2Finished()
    // 함수 기능 : 51~235 재생 종료 후 frame 235에서 정지, Modal_3 활성화
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnStep2Finished()
    {
        currentState = FaucetGuideState.Step3_WaitComplete;
        SampleAllFrames(step2Frames.endFrame);
        SetCurrentModal(2);
        ArmActiveTimeout();
    }


    // 함수 이름 : OnFinalStepFinished()
    // 함수 기능 : 소화전 인터랙션 최종 완료 처리.
    //             씬의 CenterEyeCamera 자식으로 사전 배치된 towelObject를 활성화한 뒤
    //             Faucet Prefab을 fade-out 후 제거한다.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnFinalStepFinished()
    {
        towelObject?.SetActive(true);
        OnAllStepsCompleted?.Invoke(detectedClassId);
        CloseSelf(true, 1.0f);
    }


    // 함수 이름 : PlayRange()
    // 함수 기능 : 지정 프레임 구간을 재생하는 공통 진입 함수
    // 입력 파라미터 : range(FrameRange), playingState(FaucetGuideState), onComplete(Action)
    // 리턴 타입 : void
    private void PlayRange(FrameRange range, FaucetGuideState playingState, Action onComplete)
    {
        if (playRoutine != null)
            StopCoroutine(playRoutine);

        currentState = playingState;
        playRoutine = StartCoroutine(CoPlayFrameRange(range.startFrame, range.endFrame, onComplete));
    }


    // 함수 이름 : CoPlayFrameRange()
    // 함수 기능 : 복수의 FBX 클립을 동일 타임라인으로 프레임 구간 단위 동기 샘플링 재생
    //             SampleAnimation이 각 clip 길이를 초과하는 시간을 자동 클램프하므로
    //             클립 길이가 다른 FBX들도 별도 처리 없이 올바르게 동작함
    // 입력 파라미터 : startFrame(int), endFrame(int), onComplete(Action)
    // 리턴 타입 : IEnumerator
    private IEnumerator CoPlayFrameRange(int startFrame, int endFrame, Action onComplete)
    {
        if (fbxEntries == null || fbxEntries.Length == 0) yield break;

        float startTime = FrameToTime(startFrame);
        float endTime = FrameToTime(endFrame);
        float currentTime = startTime;

        while (currentTime < endTime)
        {
            currentTime += Time.deltaTime;
            if (currentTime > endTime) currentTime = endTime;

            SampleAllAtTime(currentTime);
            yield return null;
        }

        // 마지막 프레임에 정확히 고정
        SampleAllAtTime(endTime);

        playRoutine = null;
        onComplete?.Invoke();
    }


    // 함수 이름 : FrameToTime()
    // 함수 기능 : frame 번호(0-based)를 clip 내부 시간(sec)으로 변환
    // 입력 파라미터 : frame(int)
    // 리턴 타입 : float
    private float FrameToTime(int frame)
    {
        return Mathf.Max(0f, frame / clipFps);
    }


    // 함수 이름 : SampleAllFrames()
    // 함수 기능 : 특정 프레임에 모든 FBX를 즉시 정지 상태로 샘플링
    // 입력 파라미터 : frame(int)
    // 리턴 타입 : void
    private void SampleAllFrames(int frame)
    {
        SampleAllAtTime(FrameToTime(frame));
    }


    // 함수 이름 : SampleAllAtTime()
    // 함수 기능 : fbxEntries 배열의 모든 FBX 클립을 동일한 time으로 샘플링
    // 입력 파라미터 : time(float)
    // 리턴 타입 : void
    private void SampleAllAtTime(float time)
    {
        if (fbxEntries == null) return;

        foreach (FbxEntry entry in fbxEntries)
        {
            if (entry.clip == null || entry.fbxRoot == null) continue;
            entry.clip.SampleAnimation(entry.fbxRoot, time);
        }
    }
}

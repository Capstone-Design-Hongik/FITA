// 최신화 260512
// 최신화 내용: 물 파티클 지원 추가 — Step3 시작 시 활성화된 Nozzle의 WaterParticle 재생,
//             CoCloseFinal에서 정지.
// 260430 최초 작성 - Hydrant_FBX 인터랙티브 단계 컨트롤러
//              260430 수정: NozzleStatic 손 고정 방식 변경.
//                           런타임 SetParent 대신, 씬의 Left/RightHandAnchor에
//                           nozzleLeft/nozzleRight를 자식으로 사전 배치 후
//                           step3에서 가까운 쪽만 SetActive(true)로 활성화.
//                           손 판별 기준: buttonUse_3 위치 ↔ 각 nozzle parent(HandAnchor) 거리.
//                           AttachNozzleToHand/DetermineNearestHand/HandAnchor 필드 제거.
//                           Step1/2 구간에서 Hose FBX 샘플링 제외 (bone 변형으로 인한
//                           시각적 소멸 방지).

// 스크립트 이름 : CtrlRoot_Hydrant.cs
// 스크립트 기능 : 소화전(Hydrant) 인터랙티브 Prefab 전용 단계 컨트롤러
//                 1. 최초 생성 시 frame 0 정지 + Modal_1 활성화
//                    Hydrant_Hose_2, nozzleLeft, nozzleRight 비활성화 상태로 시작
//                 2. Modal_1 Button_Use → 0~40 프레임 재생 후 40에서 정지
//                 3. Modal_2 Button_Use → 41~100 프레임 재생 후 100에서 정지
//                 4. Modal_3 Button_Use →
//                    buttonUse_3에 가까운 손의 Nozzle SetActive(true),
//                    Hydrant_Hose 비활성화 / Hydrant_Hose_2 활성화,
//                    101~220 프레임 재생 후 finalCloseDelay 대기,
//                    Hydrant 전체 fade-out 후 제거 (Nozzle은 SetActive(false) 처리)
//                 5. 1단계 Use 전에는 4초 inactivity, Use 이후엔 8초 inactivity 적용
//                 6. Quit 버튼은 모든 Modal에서 0.5초 지연 삭제
//                    Step3 진행 중 Quit 시 활성화된 Nozzle도 비활성화
//                 7. 복수의 FBX 클립을 동일 타임라인으로 동기 샘플링
// 입력 파라미터 : objectRoot(Transform), fbxEntries(FbxEntry[]),
//                 hydrantHose(GameObject), hydrantHose2(GameObject),
//                 nozzleLeft(GameObject), nozzleRight(GameObject),
//                 modals(GameObject[]), buttonUse_1~3(Button), buttonQuit_1~3(Button)
// 리턴 타입 : 없음 (MonoBehaviour)

using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

public class CtrlRoot_Hydrant : InteractableGuideControllerBase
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

    public enum HydrantGuideState
    {
        Intro_WaitUse,      // frame 0 정지, Modal_1
        Step1_Playing,      // 0~40 재생 중
        Step2_WaitUse,      // 40 정지, Modal_2
        Step2_Playing,      // 41~100 재생 중
        Step3_WaitUse,      // 100 정지, Modal_3
        Step3_Playing,      // 101~220 재생 중
        Closed
    }

    [Header("Legacy Clip Playback")]
    public FbxEntry[] fbxEntries;       // Body / Door / Hose_2 / Hose / Valve / Nozzle 순서로 연결
    public float fallbackFps = 25f;     // clip frameRate가 0일 때 사용할 fps

    [Header("Frame Ranges")]
    public FrameRange step1Frames = new FrameRange { startFrame = 0,   endFrame = 40  };
    public FrameRange step2Frames = new FrameRange { startFrame = 41,  endFrame = 100 };
    public FrameRange step3Frames = new FrameRange { startFrame = 101, endFrame = 220 };

    [Header("Object References")]
    public GameObject hydrantHose;      // Hydrant_Hose_FBX — Step3에서 비활성화
    public GameObject hydrantHose2;     // Hydrant_Hose_2_FBX — 초기 비활성, Step3에서 활성화
    // 씬의 LeftHandAnchor / RightHandAnchor 자식으로 각각 사전 배치된 Nozzle 오브젝트.
    // 위치/회전/스케일은 Editor에서 직접 설정. Step3에서 가까운 쪽만 SetActive(true).
    public GameObject nozzleLeft;
    public GameObject nozzleRight;

    [Header("UI References")]
    public Button buttonUse_1;          // Modal_1의 Use 버튼
    public Button buttonUse_2;          // Modal_2의 Use 버튼
    public Button buttonUse_3;          // Modal_3의 Use 버튼
    public Button buttonQuit_1;         // Modal_1의 Quit 버튼
    public Button buttonQuit_2;         // Modal_2의 Quit 버튼
    public Button buttonQuit_3;         // Modal_3의 Quit 버튼

    [Header("Final Close")]
    public float finalCloseDelay = 2.0f; // Step3 애니메이션 종료 후 fade-out 시작까지 대기 시간

    [Header("Particle")]
    // nozzleLeft/nozzleRight 각각의 자식에 배치된 물 파티클 시스템.
    // Play On Awake OFF, Looping ON으로 설정. Step3 시작 시 활성 Nozzle 쪽만 재생.
    public ParticleSystem waterParticleLeft;
    public ParticleSystem waterParticleRight;

    private HydrantGuideState currentState = HydrantGuideState.Intro_WaitUse;
    private Coroutine playRoutine;
    private float clipFps;


    // 함수 이름 : OnInitialized()
    // 함수 기능 : 공통 베이스 초기화 이후 소화전 상태머신 초기화
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    protected override void OnInitialized()
    {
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

        // 초기 비활성화: Hose2와 양쪽 Nozzle은 해당 단계까지 보이지 않아야 함
        if (hydrantHose2 != null) hydrantHose2.SetActive(false);
        if (nozzleLeft   != null) nozzleLeft.SetActive(false);
        if (nozzleRight  != null) nozzleRight.SetActive(false);

        DisableAllFbxAnimations();
        SampleAllFrames(step1Frames.startFrame);
        SetCurrentModal(0);
        ArmIntroTimeout();

        if (buttonUse_1  != null) buttonUse_1.onClick.AddListener(OnStep1UsePressed);
        if (buttonUse_2  != null) buttonUse_2.onClick.AddListener(OnStep2UsePressed);
        if (buttonUse_3  != null) buttonUse_3.onClick.AddListener(OnStep3UsePressed);
        if (buttonQuit_1 != null) buttonQuit_1.onClick.AddListener(OnQuitPressed);
        if (buttonQuit_2 != null) buttonQuit_2.onClick.AddListener(OnQuitPressed);
        if (buttonQuit_3 != null) buttonQuit_3.onClick.AddListener(OnQuitPressed);
    }


    // 함수 이름 : Update()
    // 함수 기능 : base inactivity 타이머 감시 + 타임아웃 시 Nozzle 비활성화 후 종료
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    protected override void Update()
    {
        if (!initialized || isClosing) return;

        if (inactivityDeadline > 0f && Time.time >= inactivityDeadline)
        {
            CleanupNozzles();
            CloseSelf(true, 1.0f);
        }
    }


    // 함수 이름 : OnPassiveInteraction()
    // 함수 기능 : 단계는 안 넘어가지만 상호작용이 있었을 때 inactivity timer 갱신
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    protected override void OnPassiveInteraction()
    {
        if (currentState == HydrantGuideState.Intro_WaitUse ||
            currentState == HydrantGuideState.Step1_Playing)
        {
            ArmIntroTimeout();
        }
        else if (currentState != HydrantGuideState.Closed)
        {
            ArmActiveTimeout();
        }
    }


    // 함수 이름 : OnQuitPressed()
    // 함수 기능 : 모든 Modal의 Quit 버튼 공통 처리. 활성화된 Nozzle 비활성화 후 종료
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public override void OnQuitPressed()
    {
        if (isClosing) return;
        CleanupNozzles();
        CloseSelf(true, quitDelay);
    }


    // 함수 이름 : OnStep1UsePressed()
    // 함수 기능 : Modal_1의 Use 버튼 → 0~40 프레임 재생
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public void OnStep1UsePressed()
    {
        if (isClosing) return;
        if (currentState != HydrantGuideState.Intro_WaitUse) return;

        ArmActiveTimeout();
        PlayRange(step1Frames, HydrantGuideState.Step1_Playing, OnStep1Finished);
    }


    // 함수 이름 : OnStep2UsePressed()
    // 함수 기능 : Modal_2의 Use 버튼 → 41~100 프레임 재생
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public void OnStep2UsePressed()
    {
        if (isClosing) return;
        if (currentState != HydrantGuideState.Step2_WaitUse) return;

        ArmActiveTimeout();
        PlayRange(step2Frames, HydrantGuideState.Step2_Playing, OnStep2Finished);
    }


    // 함수 이름 : OnStep3UsePressed()
    // 함수 기능 : Modal_3의 Use 버튼 → 가까운 손의 Nozzle 활성화,
    //             Hose/Hose2 스왑, 101~220 프레임 재생
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public void OnStep3UsePressed()
    {
        if (isClosing) return;
        if (currentState != HydrantGuideState.Step3_WaitUse) return;

        ArmActiveTimeout();
        ActivateNozzleOnNearestHand();
        PlayWaterParticle();

        if (hydrantHose  != null) hydrantHose.SetActive(false);
        if (hydrantHose2 != null) hydrantHose2.SetActive(true);

        PlayRange(step3Frames, HydrantGuideState.Step3_Playing, OnStep3Finished);
    }


    // 함수 이름 : OnStep1Finished()
    // 함수 기능 : 0~40 재생 종료 후 frame 40 정지, Modal_2 활성화
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnStep1Finished()
    {
        currentState = HydrantGuideState.Step2_WaitUse;
        SampleAllFrames(step1Frames.endFrame);
        SetCurrentModal(1);
        ArmActiveTimeout();
    }


    // 함수 이름 : OnStep2Finished()
    // 함수 기능 : 41~100 재생 종료 후 frame 100 정지, Modal_3 활성화
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnStep2Finished()
    {
        currentState = HydrantGuideState.Step3_WaitUse;
        SampleAllFrames(step2Frames.endFrame);
        SetCurrentModal(2);
        ArmActiveTimeout();
    }


    // 함수 이름 : OnStep3Finished()
    // 함수 기능 : 101~220 재생 종료 후 CoCloseFinal 코루틴 시작
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnStep3Finished()
    {
        currentState = HydrantGuideState.Closed;
        StartCoroutine(CoCloseFinal());
    }


    // 함수 이름 : ActivateNozzleOnNearestHand()
    // 함수 기능 : buttonUse_3 위치 기준으로 nozzleLeft/nozzleRight의 parent(HandAnchor)까지
    //             거리를 비교하여 가까운 쪽의 Nozzle을 활성화한다.
    //             Nozzle은 씬의 HandAnchor 자식으로 사전 배치되어 있으므로 SetActive만 호출.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void ActivateNozzleOnNearestHand()
    {
        if (nozzleLeft == null && nozzleRight == null) return;

        GameObject target;

        if (nozzleLeft == null)
        {
            target = nozzleRight;
        }
        else if (nozzleRight == null)
        {
            target = nozzleLeft;
        }
        else if (buttonUse_3 == null || nozzleLeft.transform.parent == null || nozzleRight.transform.parent == null)
        {
            target = nozzleLeft;
        }
        else
        {
            Vector3 refPos  = buttonUse_3.transform.position;
            float leftDist  = Vector3.Distance(refPos, nozzleLeft.transform.parent.position);
            float rightDist = Vector3.Distance(refPos, nozzleRight.transform.parent.position);
            target = leftDist <= rightDist ? nozzleLeft : nozzleRight;
        }

        target.SetActive(true);
    }


    // 함수 이름 : PlayWaterParticle()
    // 함수 기능 : 현재 활성화된 Nozzle 쪽의 물 파티클 재생
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void PlayWaterParticle()
    {
        if (nozzleLeft  != null && nozzleLeft.activeInHierarchy)
            waterParticleLeft?.Play();
        else if (nozzleRight != null && nozzleRight.activeInHierarchy)
            waterParticleRight?.Play();
    }


    // 함수 이름 : StopWaterParticle()
    // 함수 기능 : 양쪽 물 파티클 정지 (withChildren: true로 하위 파티클도 함께 정지)
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void StopWaterParticle()
    {
        waterParticleLeft?.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        waterParticleRight?.Stop(true, ParticleSystemStopBehavior.StopEmitting);
    }


    // 함수 이름 : CleanupNozzles()
    // 함수 기능 : 활성화되어 있는 Nozzle을 비활성화한다.
    //             Nozzle은 씬 오브젝트이므로 Destroy하지 않고 SetActive(false)만 호출.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void CleanupNozzles()
    {
        if (nozzleLeft  != null) nozzleLeft.SetActive(false);
        if (nozzleRight != null) nozzleRight.SetActive(false);
    }


    // 함수 이름 : CoCloseFinal()
    // 함수 기능 : Step3 종료 전용 코루틴. finalCloseDelay 대기 후 Nozzle 비활성화,
    //             Hydrant Prefab 전체 fade-out 후 제거.
    // 입력 파라미터 : 없음
    // 리턴 타입 : IEnumerator
    private IEnumerator CoCloseFinal()
    {
        isClosing = true;
        ClearTimeout();
        StopWaterParticle();

        if (finalCloseDelay > 0f)
            yield return new WaitForSeconds(finalCloseDelay);

        OnAllStepsCompleted?.Invoke(detectedClassId);
        CleanupNozzles();
        yield return StartCoroutine(CoFadeOut());

        GameObject targetToDestroy = destroyRoot ?? transform.root.gameObject;
        ownerManager?.NotifyInstanceDestroyed(detectedClassId, targetToDestroy);
        Destroy(targetToDestroy);
    }


    // 함수 이름 : DisableAllFbxAnimations()
    // 함수 기능 : fbxEntries에 등록된 모든 FBX의 Legacy Animation 컴포넌트를 정지·비활성화.
    //             GetComponentInParent 사용으로 Animation 컴포넌트가 fbxRoot 부모에 있는
    //             경우도 대응.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void DisableAllFbxAnimations()
    {
        if (fbxEntries == null) return;

        foreach (FbxEntry entry in fbxEntries)
        {
            if (entry.fbxRoot == null) continue;
            Animation anim = entry.fbxRoot.GetComponentInParent<Animation>();
            if (anim == null) continue;
            anim.Stop();
            anim.enabled = false;
        }
    }


    // 함수 이름 : PlayRange()
    // 함수 기능 : 지정 프레임 구간을 재생하는 공통 진입 함수
    // 입력 파라미터 : range(FrameRange), playingState(HydrantGuideState), onComplete(Action)
    // 리턴 타입 : void
    private void PlayRange(FrameRange range, HydrantGuideState playingState, Action onComplete)
    {
        if (playRoutine != null)
            StopCoroutine(playRoutine);

        currentState = playingState;
        playRoutine  = StartCoroutine(CoPlayFrameRange(range.startFrame, range.endFrame, onComplete));
    }


    // 함수 이름 : CoPlayFrameRange()
    // 함수 기능 : 복수의 FBX 클립을 동일 타임라인으로 프레임 구간 단위 동기 샘플링 재생
    // 입력 파라미터 : startFrame(int), endFrame(int), onComplete(Action)
    // 리턴 타입 : IEnumerator
    private IEnumerator CoPlayFrameRange(int startFrame, int endFrame, Action onComplete)
    {
        if (fbxEntries == null || fbxEntries.Length == 0) yield break;

        float startTime   = FrameToTime(startFrame);
        float endTime     = FrameToTime(endFrame);
        float currentTime = startTime;

        while (currentTime < endTime)
        {
            currentTime += Time.deltaTime;
            if (currentTime > endTime) currentTime = endTime;
            SampleAllAtTime(currentTime);
            yield return null;
        }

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
    // 함수 기능 : fbxEntries 배열의 모든 FBX 클립을 동일한 time으로 샘플링.
    //             Step1/Step2 재생 중에는 hydrantHose 항목을 제외한다.
    //             해당 구간에서 Hose Armature 클립이 bone을 변형하여
    //             Hose가 시각적으로 사라지는 현상을 방지하기 위함.
    // 입력 파라미터 : time(float)
    // 리턴 타입 : void
    private void SampleAllAtTime(float time)
    {
        if (fbxEntries == null) return;

        bool skipHose = currentState == HydrantGuideState.Step1_Playing ||
                        currentState == HydrantGuideState.Step2_Playing;

        foreach (FbxEntry entry in fbxEntries)
        {
            if (entry.clip == null || entry.fbxRoot == null) continue;
            if (skipHose && hydrantHose != null && entry.fbxRoot == hydrantHose) continue;
            entry.clip.SampleAnimation(entry.fbxRoot, time);
        }
    }
}

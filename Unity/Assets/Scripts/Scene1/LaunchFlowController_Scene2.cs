// 최신화 260512
// 스크립트 이름 : AppStateManager.cs
// 스크립트 기능 : Scene2 -> Scene3으로의 전환 역할 담당
// 입력 파라미터 : requiredAngleEachSide, gaugeDistance, gaugeVerticalOffset,
//                 instructionLabel, msgNeedBoth, msgNeedRight, msgNeedLeft, msgDone, msgDoneDisplaySeconds, msgWaitingAnchors,
//                 blackoutHoldSeconds


using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;

public class LaunchFlowController_Scene2 : MonoBehaviour
{
    [Header("Scene")]
    public string nextSceneName = "Scene_Test"; // Scene2의 다음 Scene의 이름
                                                // 현재 지칭하는 Scene_Test는 Scene3의 파일 상 이름

    [Header("Head Tracking")]
    public Transform headTransform; // 시야 회전각을 측정할 중심 Camera Rig (CenterEyeAnchor)
    public float requiredAngleEachSide = 60f;   // 좌/우 clear 회전각

    [Header("Gauge UI")]
    public Image radialGaugeFill; // 원형 UI
    public Transform gaugeRoot; // 원형 UI를 담은 Canvas
    public bool followHead = true; // UI가 시야 회전을 따라감
    public float gaugeDistance = 2.0f; // 원형 UI와 시야의 거리
    public float gaugeVerticalOffset = -0.1f; // 시야 정면 평행으로부터 UI의 높이

    [Header("Instruction Text")]
    public TMP_Text instructionLabel; // UI 안내메시지가 뜨는 TMP_Text

    [Tooltip("둘 다 미완료일 때")]
    public string msgNeedBoth;

    [Tooltip("왼쪽 완료 / 오른쪽 미완료일 때")]
    public string msgNeedRight;

    [Tooltip("오른쪽 완료 / 왼쪽 미완료일 때")]
    public string msgNeedLeft;

    [Tooltip("둘 다 완료(블랙아웃 직전)")]
    public string msgDone;

    [Tooltip("MsgDone을 화면에 유지하는 시간(초)")]
    public float msgDoneDisplaySeconds = 2.0f;

    [Tooltip("앵커 복원 대기 중 표시할 메시지")]
    public string msgWaitingAnchors = "공간을 인식하는 중입니다...";

    [Header("Blackout (Object toggle)")]
    public GameObject blackoutObject;

    [Tooltip("블랙아웃 된 뒤 Scene 로드까지 대기(초)")]
    public float blackoutHoldSeconds = 2.0f;


    // Camera Rig 회전을 위한 내부 변수
    float _initialYaw;
    float _minDeltaYaw;
    float _maxDeltaYaw;

    // Spatial Anchor 복원 결과 변수
    bool _completed;
    bool _anchorsReady;


    // 함수 이름 : Awake()
    // 함수 기능 : 초기화 - Camera 할당, Blackout 오브젝트 설정 및 AnchorUtilizer 체크
    // 입력 파라미터 : 없음
    // 리턴 타입 : 없음
    void Awake()
    {
        if (headTransform == null && Camera.main != null)
            headTransform = Camera.main.transform;

        if (radialGaugeFill != null) radialGaugeFill.fillAmount = 0f;

        if (blackoutObject != null)
            blackoutObject.SetActive(false);

        SetInstruction(msgNeedBoth);

        // AnchorUtilizer가 이미 있으면 이벤트 구독, 없으면 조건 없이 통과
        if (AnchorUtilizer.Instance != null)
            AnchorUtilizer.Instance.OnFloorAnchorsReady += OnAnchorsReady;
        else
            _anchorsReady = true;
    }


    // 함수 이름 : OnDestroy()
    // 함수 기능 : AnchorUtilizer 인스턴스 체크 -> Anchor 준비 완료 여부 확인
    // 입력 파라미터 : 없음
    // 리턴 타입 : 없음
    void OnDestroy()
    {
        if (AnchorUtilizer.Instance != null)
            AnchorUtilizer.Instance.OnFloorAnchorsReady -= OnAnchorsReady;
    }

    void OnAnchorsReady() => _anchorsReady = true;


    // 함수 이름 : Start()
    // 함수 기능 : 주변 둘러보기를 위한 Camera 회전 초기화
    // 입력 파라미터 : 없음
    // 리턴 타입 : IEnumerator
    IEnumerator Start()
    {
        yield return null;

        if (headTransform == null) // Camera가 할당되어있지 않은 경우
        {
            Debug.LogError("[LaunchFlowController_Scene2] headTransform is null.");
            enabled = false;
            yield break;
        }

        _initialYaw = headTransform.eulerAngles.y;
        _minDeltaYaw = 0f; // 시야 회전각 초기 0도
        _maxDeltaYaw = 0f; // 최대 시야 회전각만큼 원형 UI를 채움
        _completed = false;
    }

    // 함수 이름 : Update()
    // 함수 기능 : 원형 UI 초기화 및 Camera 회전 각도 처리, 목표 달성 시 Scene 전환
    // 입력 파라미터 : 없음
    // 리턴 타입 : 없음
    void Update()
    {
        if (_completed) return;
        if (headTransform == null) return;

        if (followHead && gaugeRoot != null)
        {
            Vector3 forward = headTransform.forward;    // 현재 사용자 시야 기준으로 전방 각도 설정.
            forward.y = 0f;
            if (forward.sqrMagnitude < 1e-6f) forward = Vector3.forward;
            forward.Normalize();

            Vector3 targetPos = headTransform.position          // 설정된 gaugeDistance, gaugeVerticalOffset으로 원형 UI의 target Position 설정.
                                + forward * gaugeDistance
                                + Vector3.up * gaugeVerticalOffset;

            gaugeRoot.position = targetPos; // target Position에 원형 UI의 Canvas를 배치.

            Vector3 lookDir = gaugeRoot.position - headTransform.position; // (원형UI, Camera)가 이루는 벡터를 사용자 시야 각도로 계산.
            lookDir.y = 0f;                                                // 현재 사용자의 시야를 기준(0도)으로 처리
            if (lookDir.sqrMagnitude > 1e-6f)
                gaugeRoot.rotation = Quaternion.LookRotation(lookDir.normalized, Vector3.up);
        }

        float currentYaw = headTransform.eulerAngles.y;
        float deltaYaw = Mathf.DeltaAngle(_initialYaw, currentYaw);

        // 시야 회전각이 이전까지의 max 각도를 넘기면 max 값을 업데이트.
        if (deltaYaw < _minDeltaYaw) _minDeltaYaw = deltaYaw;
        if (deltaYaw > _maxDeltaYaw) _maxDeltaYaw = deltaYaw;

        // 좌,우 각각의 진행 상황(최대 회전각)
        float leftProgress = Mathf.Clamp01((-_minDeltaYaw) / requiredAngleEachSide);
        float rightProgress = Mathf.Clamp01((_maxDeltaYaw) / requiredAngleEachSide);

        // 좌, 우 각각의 완료 여부
        bool leftDone = leftProgress >= 1f;
        bool rightDone = rightProgress >= 1f;

        // 좌, 우 회전각을 합산하여 원형 Gauge를 채움
        float fill = Mathf.Clamp01((leftProgress + rightProgress) * 0.5f);

        if (radialGaugeFill != null)
            radialGaugeFill.fillAmount = fill;

        // 미완료 Case + 완료 및 Scene 전환 Case
        if (!leftDone && !rightDone)        // 미완료 1. 좌/우 모두 회전각을 채우지 않은 경우
        {
            SetInstruction(msgNeedBoth);
        }
        else if (leftDone && !rightDone)    // 미완료 2. 오른쪽 회전각을 채우지 않은 경우
        {
            SetInstruction(msgNeedRight);
        }
        else if (!leftDone && rightDone)    // 미완료 3. 왼쪽 회전각을 채우지 않은 경우
        {
            SetInstruction(msgNeedLeft);
        }
        else    // 완료 Case. 양쪽 모두 회전각을 채운 경우
        {
            if (!_completed)
            {
                _completed = true;  // 고개 돌리기 완료 체크
                SetInstruction(_anchorsReady ? msgDone : msgWaitingAnchors);
                StartCoroutine(WaitAnchorsAndTransition());     // 앵커 복원 대기 (코루틴 호출)
            }
            else if (_anchorsReady) 
            {
                SetInstruction(msgDone);    // 앵커 복원이 고개 돌리기 이후에 완료된 경우 메시지 갱신
            }
        }
    }

    // 함수 이름 : WaitAnchorsAndTransition
    // 함수 기능 : 고개 돌리기 완료 후 앵커 복원 완료(_anchorsReady)를 기다린 뒤 DoneFlow 진입.
    // 입력 파라미터 : 없음
    // 리턴 타입 : IEnumerator
    IEnumerator WaitAnchorsAndTransition()
    {
        yield return new WaitUntil(() => _anchorsReady);    // _anchorsReady가 true가 되기까지 기다림.
        SetInstruction(msgDone);
        yield return StartCoroutine(DoneFlow());    // 이후 DoneFLow() -> Scene3로 전환.
    }


    // 함수 이름 : DoneFlow()
    // 함수 기능 : 모든 조건(카메라 회전, Anchor 복원) 충족 후, Scene3로 전환.
    // 입력 파라미터 : 없음
    // 리턴 타입 : IEnumerator
    IEnumerator DoneFlow()
    {
        // 1) MsgDone 유지 시간
        if (msgDoneDisplaySeconds > 0f)
            yield return new WaitForSeconds(msgDoneDisplaySeconds);

        // 2) 블랙아웃
        if (blackoutObject != null)
            blackoutObject.SetActive(true);

        // 3) 블랙아웃 유지 후 씬 전환
        if (blackoutHoldSeconds > 0f)
            yield return new WaitForSeconds(blackoutHoldSeconds);

        SceneManager.LoadScene(nextSceneName);
    }

    // 함수 이름 : SetInstruction()
    // 함수 기능 : 현재 상태에 맞는 UI 메세지를 화면에 띄움
    // 입력 파라미터 : msg(string)
    // 리턴 타입 : 없음
    void SetInstruction(string msg)
    {
        if (instructionLabel == null) return;
        if (instructionLabel.text == msg) return;
        instructionLabel.text = msg;
    }
}

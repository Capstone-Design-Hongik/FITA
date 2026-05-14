// 최신화 260512
// 최신화내용: AnchorUtilizer.OnFloorAnchorsReady 구독 추가.
//             고개 돌리기 완료 + 앵커 복원 완료 두 조건 모두 충족 시 Scene3 전환.
//             앵커 복원 중엔 instructionLabel에 대기 메시지 표시.

using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;

public class LaunchFlowController_Scene2 : MonoBehaviour
{
    [Header("Scene")]
    public string nextSceneName = "Scene3";

    [Header("Head Tracking")]
    public Transform headTransform;
    public float requiredAngleEachSide = 60f;

    [Header("Gauge UI")]
    public Image radialGaugeFill;
    public Transform gaugeRoot;
    public bool followHead = true;
    public float gaugeDistance = 2.0f;
    public float gaugeVerticalOffset = -0.1f;

    [Header("Instruction Text")]
    public TMP_Text instructionLabel;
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

    float _initialYaw;
    float _minDeltaYaw;
    float _maxDeltaYaw;
    bool _completed;
    bool _anchorsReady;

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

    void OnDestroy()
    {
        if (AnchorUtilizer.Instance != null)
            AnchorUtilizer.Instance.OnFloorAnchorsReady -= OnAnchorsReady;
    }

    void OnAnchorsReady() => _anchorsReady = true;

    IEnumerator Start()
    {
        yield return null;

        if (headTransform == null)
        {
            Debug.LogError("[LaunchFlowController_Scene2] headTransform is null.");
            enabled = false;
            yield break;
        }

        _initialYaw = headTransform.eulerAngles.y;
        _minDeltaYaw = 0f;
        _maxDeltaYaw = 0f;
        _completed = false;
    }

    void Update()
    {
        if (_completed) return;
        if (headTransform == null) return;

        if (followHead && gaugeRoot != null)
        {
            Vector3 forward = headTransform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 1e-6f) forward = Vector3.forward;
            forward.Normalize();

            Vector3 targetPos = headTransform.position
                                + forward * gaugeDistance
                                + Vector3.up * gaugeVerticalOffset;

            gaugeRoot.position = targetPos;

            Vector3 lookDir = gaugeRoot.position - headTransform.position;
            lookDir.y = 0f;
            if (lookDir.sqrMagnitude > 1e-6f)
                gaugeRoot.rotation = Quaternion.LookRotation(lookDir.normalized, Vector3.up);
        }

        float currentYaw = headTransform.eulerAngles.y;
        float deltaYaw = Mathf.DeltaAngle(_initialYaw, currentYaw);

        if (deltaYaw < _minDeltaYaw) _minDeltaYaw = deltaYaw;
        if (deltaYaw > _maxDeltaYaw) _maxDeltaYaw = deltaYaw;

        float leftProgress = Mathf.Clamp01((-_minDeltaYaw) / requiredAngleEachSide);
        float rightProgress = Mathf.Clamp01((_maxDeltaYaw) / requiredAngleEachSide);

        bool leftDone = leftProgress >= 1f;
        bool rightDone = rightProgress >= 1f;

        float fill = Mathf.Clamp01((leftProgress + rightProgress) * 0.5f);

        if (radialGaugeFill != null)
            radialGaugeFill.fillAmount = fill;

        if (!leftDone && !rightDone)
        {
            SetInstruction(msgNeedBoth);
        }
        else if (leftDone && !rightDone)
        {
            SetInstruction(msgNeedRight);
        }
        else if (!leftDone && rightDone)
        {
            SetInstruction(msgNeedLeft);
        }
        else
        {
            // 고개 돌리기 완료. 앵커 복원도 완료됐으면 즉시 전환, 아니면 대기.
            if (!_completed)
            {
                _completed = true;
                SetInstruction(_anchorsReady ? msgDone : msgWaitingAnchors);
                StartCoroutine(WaitAnchorsAndTransition());
            }
            else if (_anchorsReady)
            {
                // 앵커 복원이 고개 돌리기 이후에 완료된 경우 메시지 갱신
                SetInstruction(msgDone);
            }
        }
    }

    // 함수 이름 : WaitAnchorsAndTransition
    // 함수 기능 : 고개 돌리기 완료 후 앵커 복원 완료(_anchorsReady)를 기다린 뒤 DoneFlow 진입.
    // 입력 파라미터 : 없음
    // 리턴 타입 : IEnumerator
    IEnumerator WaitAnchorsAndTransition()
    {
        yield return new WaitUntil(() => _anchorsReady);
        SetInstruction(msgDone);
        yield return StartCoroutine(DoneFlow());
    }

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

    void SetInstruction(string msg)
    {
        if (instructionLabel == null) return;
        if (instructionLabel.text == msg) return;
        instructionLabel.text = msg;
    }
}

// 스크립트 이름 : GuideObjectGrabRelay.cs
// 스크립트 기능 : Object 오브젝트의 이동/회전 변화를 감시하여
//                 grab 시작 / 종료를 추정하고 CtrlRoot_Extinguisher에 전달
//                 1. 사용자가 Object를 grab하여 움직이기 시작하면 OnObjectGrabStarted() 호출
//                 2. 일정 시간 이상 움직임이 멈추면 OnObjectGrabEnded() 호출
// 입력 파라미터 : controller(CtrlRoot_Extinguisher), watchedTransform(감시 대상 Transform)
// 리턴 타입 : 없음 (MonoBehaviour)

using UnityEngine;

public class GuideObjectGrabRelay : MonoBehaviour
{
    [Header("References")]
    public CtrlRoot_Extinguisher controller;

    // Object 자기 자신 Transform (비워도 자동으로 this.transform 사용)
    public Transform watchedTransform;

    // Handle 영역 안에 손이 들어와있는지 판별
    public GuideTouchAreaRelay handleRelay;

    [Header("Detection Tuning")]
    // 위치 변화량이 이 값보다 크면 오브젝트의 위치 이동으로 판정
    public float positionThreshold = 0.0005f;

    // 회전 변화량이 이 값보다 크면 오브젝트의 회전으로 판정
    public float rotationThreshold = 0.25f;

    // 움직임이 멈춘 뒤 이 시간 동안 추가 변화가 없으면 grab 종료로 판정
    public float releaseDelay = 0.15f;

    // 현재 grab 중 여부
    private bool isGrabActive = false;

    // 마지막으로 움직임이 감지된 시각
    private float lastMotionTime = -1f;

    // 이전 프레임 위치
    private Vector3 prevPosition;

    // 이전 프레임 회전
    private Quaternion prevRotation;


    // 함수 이름 : Awake()
    // 함수 기능 : 감시 대상 Transform 및 초기 pose 저장
    // 입력 파라미터 : 없음
    // 리턴 타입 : 없음
    private void Awake()
    {
        if (watchedTransform == null)
            watchedTransform = transform;

        prevPosition = watchedTransform.position; // 초기 위치값 저장
        prevRotation = watchedTransform.rotation; // 초기 회전값 저장
    }


    // 함수 이름 : Update()
    // 함수 기능 : 매 프레임마다 watchedTransform의 이동/회전 변화 감시 -> grab 시작 / 종료를 추정
    // 입력 파라미터 : 없음
    // 리턴 타입 :없음
    private void Update()
    {
        if (controller == null || watchedTransform == null)
            return;

        // Frame 단위로 위치값, 회전값 업데이트
        Vector3 currentPosition = watchedTransform.position;
        Quaternion currentRotation = watchedTransform.rotation;

        // 움직인 총 거리 및 회전값 저장
        float positionDelta = Vector3.Distance(currentPosition, prevPosition);  
        float rotationDelta = Quaternion.Angle(currentRotation, prevRotation);

        // 이동 판정
        bool moved =
            positionDelta > positionThreshold ||
            rotationDelta > rotationThreshold;

        // 움직임이 감지되면 현재 이동 중으로 판정
        if (moved)
        {
            lastMotionTime = Time.time;

            if (!isGrabActive)
            {
                isGrabActive = true;
                controller.OnObjectGrabStarted();

                if (handleRelay != null && handleRelay.IsHandInside)
                {
                    controller.OnHandleGripStarted();
                }
            }
        }
        else
        {
            // 이전에 grab, 일정 시간 동안 움직임이 없으면 놓은 것으로 판정
            if (isGrabActive && lastMotionTime > 0f && Time.time - lastMotionTime >= releaseDelay)
            {
                isGrabActive = false;
                controller.OnObjectGrabEnded();
            }
        }

        // 최종 위치, 회전 update
        prevPosition = currentPosition;
        prevRotation = currentRotation;
    }


    // 함수 이름 : ForceGrabStarted()
    // 함수 기능 : 필요 시 외부에서 강제로 grab 시작 상태를 통지할 때 사용
    // 입력 파라미터 : 없음
    // 리턴 타입 : 없음
    public void ForceGrabStarted()
    {
        if (controller == null) return;
        if (isGrabActive) return;

        isGrabActive = true;
        lastMotionTime = Time.time;
        controller.OnObjectGrabStarted();
    }


    // 함수 이름 : ForceGrabEnded()
    // 함수 기능 : 필요 시 외부에서 강제로 grab 종료 상태를 통지할 때 사용
    // 입력 파라미터 : 없음
    // 리턴 타입 : 없음
    public void ForceGrabEnded()
    {
        if (controller == null) return;
        if (!isGrabActive) return;

        isGrabActive = false;
        controller.OnObjectGrabEnded();
    }
}
// 스크립트 이름 : GuideTouchAreaRelay.cs
// 스크립트 기능 : Pin/Hose/Handle 터치 영역에서 손 collider 진입을 감지하고
//                 CtrlRoot_Extinguisher에 단계 진행 신호를 넘김
//                 1. Pin/Hose는 touch(Trigger Enter/Stay) 시 즉시 다음 단계 함수 호출
//                 2. Handle은 touch로는 단계 진행하지 않고, "현재 손이 닿아 있는지" 상태만 기록
// 입력 파라미터 : controller(CtrlRoot_Extinguisher), areaKind(영역 종류)
// 리턴 타입 : 없음 (MonoBehaviour)


// 가장 처음에 개발된 소화기(Extinguisher) 기준으로만 작성됨.

using UnityEngine;

public class GuideTouchAreaRelay : MonoBehaviour
{
    public enum AreaKind    // 소화기의 3가지 터치 영역 (안전핀, 호스, 손잡이)
    {
        Pin,
        Hose,
        Handle
    }

    [Header("References")]
    public CtrlRoot_Extinguisher controller;
    public AreaKind areaKind;


    [Header("Touch Filtering")]
    // hand interaction 사용, 손에 Collider를 사용하여 mesh 충돌 감지
    public LayerMask validTouchLayers = ~0;

    // HandleTouchArea 전용: 현재 손/손가락이 handle 영역 안에 있는지 기록
    public bool IsHandInside { get; private set; } = false;


    // 함수 이름 : OnTriggerEnter()
    // 함수 기능 : 사용자의 손 Collider가 터치 영역에 들어오는 것을 판정
    // 입력 파라미터 : other(Collider)
    // 리턴 타입 : 없음
    private void OnTriggerEnter(Collider other)
    {
        if (!IsValidTouch(other)) return;

        switch (areaKind)
        {
            case AreaKind.Pin:                      // Pin에 들어온 경우
                controller?.OnPinTouchPressed();    // Pin 터치 판정
                break;

            case AreaKind.Hose:                     // Hose에 들어온 경우
                controller?.OnHoseTouchPressed();   // Hose 터치 판정
                break;

            case AreaKind.Handle:                   // Handle에 들어온 경우
                IsHandInside = true;                // Handle 터치 판정
                break;
        }
    }


    // 함수 이름 : OnTriggerStay()
    // 함수 기능 : Handle을 잡고있는 상태를 유지하고 있는지 판정
    // 입력 파라미터 : other(Collider)
    // 리턴 타입 : 없음
    private void OnTriggerStay(Collider other)
    {
        if (!IsValidTouch(other)) return;

        // Handle은 overlap 유지 상태만 갱신
        if (areaKind == AreaKind.Handle)
            IsHandInside = true;
    }


    // 함수 이름 : OnTriggerExit()
    // 함수 기능 : Handle을 잡고있다가 손이 빠졌는지 판정
    // 입력 파라미터 : other(Collider)
    // 리턴 타입 : 없음
    private void OnTriggerExit(Collider other)
    {
        if (!IsValidTouch(other)) return;

        if (areaKind == AreaKind.Handle)
            IsHandInside = false;
    }



    private bool IsValidTouch(Collider other)
    {
        return ((1 << other.gameObject.layer) & validTouchLayers.value) != 0;
    }
}
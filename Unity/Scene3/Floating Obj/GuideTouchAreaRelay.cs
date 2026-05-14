using UnityEngine;

// 스크립트 이름 : GuideTouchAreaRelay.cs
// 스크립트 기능 : Pin/Hose/Handle 터치 영역에서 손 collider 진입을 감지하고
//                 CtrlRoot_Extinguisher에 단계 진행 신호를 넘김
//                 1. Pin/Hose는 touch(Trigger Enter/Stay) 시 즉시 다음 단계 함수 호출
//                 2. Handle은 touch로는 단계 진행하지 않고, "현재 손이 닿아 있는지" 상태만 기록
// 입력 파라미터 : controller(CtrlRoot_Extinguisher), areaKind(영역 종류)
// 리턴 타입 : 없음 (MonoBehaviour)

public class GuideTouchAreaRelay : MonoBehaviour
{
    public enum AreaKind
    {
        Pin,
        Hose,
        Handle
    }

    [Header("References")]
    public CtrlRoot_Extinguisher controller;
    public AreaKind areaKind;

    [Header("Touch Filtering")]
    // 손가락/손 collider가 있는 레이어를 쓰면 여기서 필터링 가능
    public LayerMask validTouchLayers = ~0;

    // HandleTouchArea 전용: 현재 손/손가락이 handle 영역 안에 있는지 기록
    public bool IsHandInside { get; private set; } = false;


    private void OnTriggerEnter(Collider other)
    {
        if (!IsValidTouch(other)) return;

        switch (areaKind)
        {
            case AreaKind.Pin:
                controller?.OnPinTouchPressed();
                break;

            case AreaKind.Hose:
                controller?.OnHoseTouchPressed();
                break;

            case AreaKind.Handle:
                IsHandInside = true;
                break;
        }
    }

    private void OnTriggerStay(Collider other)
    {
        if (!IsValidTouch(other)) return;

        // Handle은 overlap 유지 상태만 갱신
        if (areaKind == AreaKind.Handle)
            IsHandInside = true;
    }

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
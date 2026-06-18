// 최신화 260509
// 스크립트 이름 : ToastWarning.cs (GoldenTimeToastWarning)
// 스크립트 기능 : 서버에서 수신한 경고/안내 메시지를 Toast UI로 일정 시간 표시.
//                 ServerManager.HandleLocResponse / HandleTimeResponse에서 ShowServerMessage() 호출.
// 입력 파라미터 : toastPrefab(GameObject), toastSpawnPoint(Transform), toastDuration(float)

using System.Collections;
using TMPro;
using UnityEngine;

public class GoldenTimeToastWarning : MonoBehaviour
{
    [Header("Toast Prefab")]
    [SerializeField] private GameObject toastPrefab; // Toast Warning 프리팹 연결
                                                     // prefab은 UI 배경, TMP_Text로 구성됨
    [SerializeField] private Transform toastSpawnPoint; // Prefab 위치
    [SerializeField] private float toastDuration = 7f; // Toast Warning 떠있는 시간 (초)

    private GameObject  _activeToast;
    private Coroutine   _toastRoutine;



    // 함수 이름 : ShowServerMessage()
    // 함수 기능 : ServerManager.cs에 의해 호출됨.
    //             진행 중인 토스트를 중단하고 새 메시지로 재시작.
    // 입력 파라미터 : message(string) - 서버에서 받은 경고/안내 메시지
    // 리턴 타입 : void
    public void ShowServerMessage(string message)
    {
        if (_toastRoutine != null)          
        {
            StopCoroutine(_toastRoutine);
            _toastRoutine = null;
        }

        if (_activeToast != null) // 이미 Toast Warning이 떠있으면 기존 오브젝트를 파괴
        {
            Destroy(_activeToast);
            _activeToast = null;
        }

        _toastRoutine = StartCoroutine(CoShowToast(message)); // Tost Warning Pop-Up
    }


    // 함수 이름 : CoShowToast()
    // 함수 기능 : toastPrefab을 Instantiate, 서버로부터 받은 메시지를 표시, toastDuration만큼 지속 후 Instance 제거.
    // 입력 파라미터 : message(string)
    // 리턴 타입 : IEnumerator
    private IEnumerator CoShowToast(string message)
    {
        Transform parent = toastSpawnPoint != null ? toastSpawnPoint : transform; //알림 팝업 위치 설정
        _activeToast = Instantiate(toastPrefab, parent); // Inspector에서 연결한 Prefab을 인스턴스화.

        var label = _activeToast.GetComponentInChildren<TMP_Text>();
        if (label != null) label.text = message;    // 서버에서 받은 메세지로 Toast Warning 내용 구성

        yield return new WaitForSeconds(toastDuration);

        if (_activeToast != null)
        {
            Destroy(_activeToast);
            _activeToast = null;
        }
        _toastRoutine = null;
    }
}

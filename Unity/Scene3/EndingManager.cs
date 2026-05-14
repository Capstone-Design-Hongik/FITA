// 최신화 260511
// 최신화내용: 전면 재작성.
//             단일 resultPanel → SuccessEnding / FailEnding World-Lock Prefab 분기로 교체.
//             ShowResult() 시그니처 변경: obj(List<string>) 제거, eventCounts(int[]) / maxSeconds / userId 추가.
//             카메라 수평 forward 2M 앞 배치 (고개 위아래 무관).
//             EndingPanelController.Setup()으로 데이터 주입.
// 스크립트 이름 : EndingManager.cs
// 스크립트 기능 : 훈련 종료 결과를 World-Lock Prefab으로 표시.
//                 ServerManager.RequestTrainingEnd()에서 ShowResult()를 호출하면
//                 status에 따라 SuccessEnding 또는 FailEnding Prefab을 카메라 수평 전방 2M에 생성한다.
// 입력 파라미터 : successEndingPrefab, failEndingPrefab (Inspector 연결)

using System;
using UnityEngine;

public class EndingManager : MonoBehaviour
{
    public static EndingManager Instance;

    [Header("Ending Prefabs")]
    [Tooltip("대피 성공 시 생성할 World-Lock Prefab")]
    [SerializeField] private GameObject successEndingPrefab;
    [Tooltip("대피 실패 시 생성할 World-Lock Prefab")]
    [SerializeField] private GameObject failEndingPrefab;

    [Header("배치")]
    [SerializeField] private float spawnDistance = 2f; // 카메라로부터 생성 거리(m)


    // 함수 이름 : Awake
    // 함수 기능 : 싱글톤 초기화
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void Awake() { Instance = this; }


    // 함수 이름 : ShowResult
    // 함수 기능 : ServerManager.RequestTrainingEnd()에서 서버 응답 파싱 후 호출.
    //             status == "success" → successEndingPrefab, 그 외 → failEndingPrefab.
    //             카메라 수평 전방 spawnDistance(m) 앞에 Instantiate 후 EndingPanelController.Setup() 호출.
    // 입력 파라미터 : status(string)            — 서버 판정 ("success" / "fail")
    //                 message(string)           — 실패 원인 등 서버 메시지
    //                 elapsedSeconds(int)       — 실제 경과 시간(초), 골든타임 증감 무관한 벽시계 기준
    //                 maxSeconds(int)           — 최초 골든타임(초)
    //                 eventCounts(int[3])       — [0]=faucet, [1]=hydrant, [2]=extinguisher 완료 횟수
    //                 userId(string)            — 플레이어 ID
    // 리턴 타입 : void
    public void ShowResult(string status, string message, int elapsedSeconds,
                           int maxSeconds, int[] eventCounts, string userId)
    {
        bool isSuccess = status == "success";
        GameObject prefab = isSuccess ? successEndingPrefab : failEndingPrefab;

        if (prefab == null)
        {
            Debug.LogWarning($"[EndingManager] {(isSuccess ? "SuccessEnding" : "FailEnding")} Prefab이 연결되지 않음.");
            return;
        }

        // 카메라 수평 forward — Y 성분 제거 후 정규화 (고개 위아래 방향 무관)
        Camera cam = Camera.main;
        Vector3 forward = cam.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.001f)
            forward = cam.transform.right; // 정수리를 향할 때 fallback
        forward.Normalize();

        Vector3 spawnPos = cam.transform.position + forward * spawnDistance;
        GameObject panel = Instantiate(prefab, spawnPos, Quaternion.identity);

        // 사용자 방향으로 회전 (Y축만 — 수직 tilt 없이)
        panel.transform.rotation = Quaternion.LookRotation(forward);

        panel.GetComponent<EndingPanelController>()
            ?.Setup(userId, elapsedSeconds, maxSeconds, eventCounts,
                    isSuccess ? null : message);

        Debug.Log($"[EndingManager] 결과 표시 — status={status}, elapsed={elapsedSeconds}s, " +
                  $"max={maxSeconds}s, counts=[{string.Join(",", eventCounts ?? new int[0])}]");
    }
}

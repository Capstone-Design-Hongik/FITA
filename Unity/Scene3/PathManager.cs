// 최신화 260508
// 최신화내용: 최초 구현
// 스크립트 이름 : PathManager.cs
// 스크립트 기능 : loc.py에서 수신한 탈출 목표 Anchor UUID를 기반으로 경로 안내.
//                 1. SetGoal(uuid)       — 목표 Anchor 등록, 미로드 시 매 프레임 재시도
//                 2. CurrentGoalDist     — ServerManager.SendToLocPyLoop의 goalDist 값 제공
//                 3. 방향 화살표 (Head-lock UI) — centerEyeAnchor 기준 수평 각도로 화살표 회전
//                 4. 목표 Anchor 위 0.5m 마커 — goalMarkerPrefab Instantiate
// 입력 파라미터 : centerEyeAnchor(Transform), goalMarkerPrefab(GameObject), arrowRectTransform(RectTransform)

using UnityEngine;

public class PathManager : MonoBehaviour
{
    // 싱글톤
    public static PathManager Instance;

    [Header("플레이어 헤드 기준")]
    public Transform centerEyeAnchor;

    [Header("목표 Anchor 마커")]
    [Tooltip("목표 Anchor 위 0.5m 위치에 표시할 프리팹.")]
    public GameObject goalMarkerPrefab;

    [Header("방향 화살표 (Head-lock UI)")]
    [Tooltip("Head-lock UI 캔버스 내 화살표 RectTransform.\n" +
             "위쪽이 전방, Z축 회전으로 목표 방향을 가리킴.\n" +
             "비워두면 화살표 기능 비활성화.")]
    public RectTransform arrowRectTransform;

    // ── 상수 ──────────────────────────────────────────────
    private const float MarkerHeightOffset = 0.5f; // Anchor 위 마커 높이 (m)

    // ── 내부 상태 ──────────────────────────────────────────
    private OVRSpatialAnchor _goalAnchor;
    private string           _pendingGoalUuid = "";
    private GameObject       _activeMarker;

    // ServerManager.SendToLocPyLoop()에서 goalDist 필드로 사용
    public float CurrentGoalDist { get; private set; } = 0f;


    // 함수 이름 : Awake
    // 함수 기능 : 싱글톤 초기화
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void Awake() { Instance = this; }


    // 함수 이름 : Update
    // 함수 기능 : 목표 Anchor 재시도 / 거리 갱신 / 마커 위치 갱신 / 화살표 갱신
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void Update()
    {
        // 로드 대기 중인 UUID가 있으면 매 프레임 재조회
        if (!string.IsNullOrEmpty(_pendingGoalUuid) && _goalAnchor == null)
            TryResolveGoal();

        if (_goalAnchor == null || centerEyeAnchor == null) return;

        // 목표까지 거리 갱신
        CurrentGoalDist = Vector3.Distance(centerEyeAnchor.position, _goalAnchor.transform.position);

        // Anchor가 SLAM으로 미세 조정될 수 있으므로 마커 위치도 매 프레임 갱신
        if (_activeMarker != null)
            _activeMarker.transform.position =
                _goalAnchor.transform.position + Vector3.up * MarkerHeightOffset;

        // 방향 화살표 갱신
        UpdateArrow();
    }


    // =========================================================================
    // Public Interface
    // =========================================================================

    // 함수 이름 : SetGoal
    // 함수 기능 : ServerManager.HandleLocResponse()에서 호출.
    //             목표 Anchor UUID를 등록하고 즉시 AnchorUtilizer로 조회를 시도.
    //             조회 실패(Anchor 미로드) 시 _pendingGoalUuid에 저장해 Update()에서 재시도.
    // 입력 파라미터 : goalUuid(string) — loc.py가 전송한 탈출 목표 Anchor UUID
    // 리턴 타입 : void
    public void SetGoal(string goalUuid)
    {
        if (string.IsNullOrEmpty(goalUuid)) return;

        _pendingGoalUuid = goalUuid;
        _goalAnchor      = null;

        TryResolveGoal();
    }


    // =========================================================================
    // 내부 로직
    // =========================================================================

    // 함수 이름 : TryResolveGoal
    // 함수 기능 : _pendingGoalUuid로 AnchorUtilizer.GetAnchorByUUID 조회.
    //             성공 시 _goalAnchor 확정, _pendingGoalUuid 초기화, 마커 생성.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void TryResolveGoal()
    {
        var anchor = AnchorUtilizer.Instance?.GetAnchorByUUID(_pendingGoalUuid);
        if (anchor == null) return;

        _goalAnchor      = anchor;
        _pendingGoalUuid = "";
        Debug.Log($"[PathManager] 목표 Anchor 등록 완료: {anchor.Uuid}");

        SpawnMarker();
    }


    // 함수 이름 : SpawnMarker
    // 함수 기능 : 목표 Anchor 위 MarkerHeightOffset(0.5m) 위치에 goalMarkerPrefab 생성.
    //             이전에 생성된 마커가 있으면 파괴 후 재생성.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void SpawnMarker()
    {
        if (_activeMarker != null)
        {
            Destroy(_activeMarker);
            _activeMarker = null;
        }

        if (goalMarkerPrefab == null || _goalAnchor == null) return;

        Vector3 spawnPos = _goalAnchor.transform.position + Vector3.up * MarkerHeightOffset;
        _activeMarker = Instantiate(goalMarkerPrefab, spawnPos, Quaternion.identity);
        Debug.Log($"[PathManager] 마커 생성: {spawnPos}");
    }


    // 함수 이름 : UpdateArrow
    // 함수 기능 : centerEyeAnchor의 수평 전방 벡터와 목표 Anchor 방향 벡터의 부호 있는 각도를 계산해
    //             arrowRectTransform을 Z축으로 회전. (디폴트 위쪽 = 플레이어 전방)
    //             angle 양수(우) → Z 음수 회전(우측 가리킴), 음수(좌) → Z 양수 회전(좌측 가리킴).
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void UpdateArrow()
    {
        if (arrowRectTransform == null) return;

        // 수평 방향만 사용 (y 성분 제거)
        Vector3 dirToGoal = _goalAnchor.transform.position - centerEyeAnchor.position;
        dirToGoal.y = 0f;
        if (dirToGoal.sqrMagnitude < 0.01f) return; // 거의 동일 위치면 갱신 생략

        Vector3 headForward = centerEyeAnchor.forward;
        headForward.y = 0f;
        if (headForward.sqrMagnitude < 0.01f) return;

        // SignedAngle: 전방 대비 목표 방향, 시계 방향이 양수
        // → UI 화살표 Z 음의 방향으로 회전 = Unity UI 시계방향
        float angle = Vector3.SignedAngle(headForward.normalized, dirToGoal.normalized, Vector3.up);
        arrowRectTransform.localEulerAngles = new Vector3(0f, 0f, -angle);
    }


    // 함수 이름 : OnDestroy
    // 함수 기능 : 씬 종료 또는 오브젝트 파괴 시 마커 정리
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnDestroy()
    {
        if (_activeMarker != null) Destroy(_activeMarker);
    }
}

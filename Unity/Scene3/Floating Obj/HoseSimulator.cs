// 최신화 260414
// 최신화내용: 최초 작성. 바닥 Y 제약(floorY) 추가 — 노즐 이동 시 호스가 바닥에 끌리는 표현.
// 스크립트 이름 : HoseSimulator.cs
// 스크립트 기능 : Verlet 적분 기반 로프 시뮬레이션으로 소화전 호스를 표현.
//                 startPoint(소화전 포트)와 endPoint(노즐) 사이를 N개 세그먼트로 분할하여
//                 중력·감쇠·길이 제약·바닥 Y 제약을 매 프레임 계산. LineRenderer로 시각화.
//                 Step 2까지는 Blender 애니메이션 메시가 담당.
//                 Step 2 완료 후 이 컴포넌트가 활성화되어 이후 인터랙션을 처리.
// 입력 파라미터 : startPoint(소화전 포트 Transform), endPoint(노즐 Transform),
//                 lineRenderer(LineRenderer), segmentCount, totalHoseLength,
//                 gravity, damping, constraintIterations, useFloorConstraint, floorY

using UnityEngine;

public class HoseSimulator : MonoBehaviour
{
    [Header("연결 지점")]
    [Tooltip("소화전 함 포트 위치 (고정 끝점)")]
    public Transform startPoint;

    [Tooltip("노즐 위치 (손을 따라 이동하는 끝점)")]
    public Transform endPoint;

    [Header("렌더러")]
    public LineRenderer lineRenderer;

    [Header("시뮬레이션 설정")]
    [Tooltip("호스를 구성하는 세그먼트 수. 많을수록 부드럽고 연산 증가 (권장: 10~15)")]
    [Range(5, 30)]
    public int segmentCount = 12;

    [Tooltip("호스의 실제 총 길이(m). 세그먼트 간격 = totalHoseLength / segmentCount")]
    public float totalHoseLength = 2.5f;

    [Tooltip("중력 가속도. 음수일수록 아래로 더 많이 처짐")]
    public float gravity = -12f;

    [Tooltip("속도 감쇠. 1에 가까울수록 잘 흔들리고, 0.9 이하면 빠르게 안정됨")]
    [Range(0.8f, 0.999f)]
    public float damping = 0.96f;

    [Tooltip("길이 제약 반복 횟수. 많을수록 늘어짐 없이 정확해지나 연산 증가 (권장: 8~15)")]
    [Range(4, 20)]
    public int constraintIterations = 10;

    [Header("바닥 제약")]
    [Tooltip("활성화 시 각 노드의 Y값을 floorY 아래로 내려가지 않도록 제한.\n" +
             "노즐을 잡고 이동할 때 호스가 바닥에 끌리는 표현에 사용.")]
    public bool useFloorConstraint = true;

    [Tooltip("바닥 Y 월드 좌표. 소화전이 배치된 층의 바닥 높이로 맞출 것.")]
    public float floorY = 0f;

    [Tooltip("시뮬레이션 비활성화 시 호스를 숨길지 여부")]
    public bool hideWhenDisabled = true;


    // 세그먼트 위치 (0: startPoint 고정, segmentCount: endPoint 고정)
    private Vector3[] positions;
    private Vector3[] prevPositions;

    private float segmentLength;
    private bool initialized = false;


    // 함수 이름 : OnEnable
    // 함수 기능 : 활성화 시 초기 위치를 startPoint~endPoint 직선으로 초기화.
    //             재활성화 시에도 자연스럽게 리셋됨.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnEnable()
    {
        if (startPoint == null || endPoint == null) return;

        segmentLength = totalHoseLength / segmentCount;

        int nodeCount = segmentCount + 1;
        positions     = new Vector3[nodeCount];
        prevPositions = new Vector3[nodeCount];

        // startPoint ~ endPoint 직선으로 초기 배치
        for (int i = 0; i <= segmentCount; i++)
        {
            float t = (float)i / segmentCount;
            positions[i]     = Vector3.Lerp(startPoint.position, endPoint.position, t);
            prevPositions[i] = positions[i];
        }

        if (lineRenderer != null)
        {
            lineRenderer.positionCount = nodeCount;
            lineRenderer.enabled = true;
        }

        initialized = true;
    }


    // 함수 이름 : OnDisable
    // 함수 기능 : 비활성화 시 LineRenderer를 숨김
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnDisable()
    {
        if (hideWhenDisabled && lineRenderer != null)
            lineRenderer.enabled = false;

        initialized = false;
    }


    // 함수 이름 : Update
    // 함수 기능 : 매 프레임 Verlet 적분 → 길이 제약 → LineRenderer 업데이트 순서로 처리
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void Update()
    {
        if (!initialized) return;
        if (startPoint == null || endPoint == null) return;

        StepVerlet();
        ApplyFloorConstraint();
        SolveConstraints();
        UpdateLineRenderer();
    }


    // 함수 이름 : StepVerlet
    // 함수 기능 : 각 노드에 Verlet 적분으로 속도·중력을 적용.
    //             0번(startPoint)과 마지막(endPoint)은 외부 Transform을 따라 고정.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void StepVerlet()
    {
        float dt = Time.deltaTime;

        for (int i = 1; i < segmentCount; i++)
        {
            // 이전 프레임 속도 추출 후 감쇠
            Vector3 velocity = (positions[i] - prevPositions[i]) * damping;

            prevPositions[i] = positions[i];

            // 위치 = 현재 + 속도 + 중력 가속도 (dt² 스케일)
            positions[i] += velocity + Vector3.up * gravity * dt * dt;
        }

        // 양 끝점은 외부 Transform에 고정
        positions[0]            = startPoint.position;
        positions[segmentCount] = endPoint.position;

        // prevPositions도 끝점은 동기화 (끝점이 빠르게 이동할 때 진동 방지)
        prevPositions[0]            = positions[0];
        prevPositions[segmentCount] = positions[segmentCount];
    }


    // 함수 이름 : ApplyFloorConstraint
    // 함수 기능 : 각 노드의 Y값이 floorY 아래로 내려가지 않도록 클램프.
    //             바닥과의 충돌 없이도 호스가 바닥에 쌓이는 표현을 구현.
    //             prevPositions도 같이 조정하여 바닥에서 튀어오르는 현상 방지.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void ApplyFloorConstraint()
    {
        if (!useFloorConstraint) return;

        for (int i = 1; i < segmentCount; i++)
        {
            if (positions[i].y < floorY)
            {
                positions[i].y     = floorY;
                prevPositions[i].y = floorY; // 반발력 없애기 위해 prev도 클램프
            }
        }
    }


    // 함수 이름 : SolveConstraints
    // 함수 기능 : 인접 노드 간 거리를 segmentLength로 유지하는 제약 반복 적용.
    //             끝점은 항상 고정. 중간 노드만 보정.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void SolveConstraints()
    {
        for (int iter = 0; iter < constraintIterations; iter++)
        {
            // 끝점 재고정 (적분 중 drift 방지)
            positions[0]            = startPoint.position;
            positions[segmentCount] = endPoint.position;

            for (int i = 0; i < segmentCount; i++)
            {
                Vector3 delta    = positions[i + 1] - positions[i];
                float   dist     = delta.magnitude;
                if (dist < 0.0001f) continue;

                float   error      = dist - segmentLength;
                Vector3 correction = delta.normalized * (error * 0.5f);

                // 끝점은 고정이므로 중간 노드에만 보정 적용
                bool isStart = (i == 0);
                bool isEnd   = (i + 1 == segmentCount);

                if (!isStart && !isEnd)
                {
                    positions[i]     += correction;
                    positions[i + 1] -= correction;
                }
                else if (isStart && !isEnd)
                {
                    // i=0 고정 → 다음 노드만 전량 보정
                    positions[i + 1] -= correction * 2f;
                }
                else if (!isStart && isEnd)
                {
                    // i+1=마지막 고정 → 이전 노드만 전량 보정
                    positions[i] += correction * 2f;
                }
                // 둘 다 끝점이면 보정 없음
            }
        }
    }


    // 함수 이름 : UpdateLineRenderer
    // 함수 기능 : 시뮬레이션된 positions 배열을 LineRenderer에 반영
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void UpdateLineRenderer()
    {
        if (lineRenderer == null) return;
        lineRenderer.SetPositions(positions);
    }


    // 함수 이름 : ResetToStraight
    // 함수 기능 : 호스를 startPoint~endPoint 직선으로 즉시 리셋.
    //             오브젝트 재배치 후 호스가 튀는 것을 방지할 때 외부에서 호출.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public void ResetToStraight()
    {
        if (!initialized || startPoint == null || endPoint == null) return;

        for (int i = 0; i <= segmentCount; i++)
        {
            float t = (float)i / segmentCount;
            positions[i]     = Vector3.Lerp(startPoint.position, endPoint.position, t);
            prevPositions[i] = positions[i];
        }
    }


    // 함수 이름 : ResetToFloor
    // 함수 기능 : Step 2 → Step 3 전환 시 호출. 호스 전체를 바닥(floorY) 위에 쌓인 상태로 초기화.
    //             Blender 애니메이션 메시를 숨기고 이 컴포넌트를 활성화할 때 사용.
    //             모든 중간 노드를 floorY + heapHeight 범위 내 랜덤 Y로 배치하여
    //             호스가 바닥에 쌓여있는 것처럼 보이게 함.
    //             XZ는 startPoint ~ endPoint 사이 XZ를 따라 분산 배치.
    // 입력 파라미터 : heapHeight — 바닥 위 쌓임 높이 범위(m). 기본 0.05f
    // 리턴 타입 : void
    public void ResetToFloor(float heapHeight = 0.05f)
    {
        if (!initialized || startPoint == null || endPoint == null) return;

        // 양 끝점 고정
        positions[0]            = startPoint.position;
        positions[segmentCount] = endPoint.position;
        prevPositions[0]            = positions[0];
        prevPositions[segmentCount] = positions[segmentCount];

        // 중간 노드: XZ는 start~end 사이 랜덤 분산, Y는 floorY 근처
        Vector3 startXZ = new Vector3(startPoint.position.x, 0f, startPoint.position.z);
        Vector3 endXZ   = new Vector3(endPoint.position.x,   0f, endPoint.position.z);

        for (int i = 1; i < segmentCount; i++)
        {
            float t = (float)i / segmentCount;

            // XZ: 직선 보간에 약간의 랜덤 흔들림 추가 (호스가 쌓인 느낌)
            Vector3 baseXZ = Vector3.Lerp(startXZ, endXZ, t);
            float   jitter = segmentLength * 0.3f;
            float   rx     = Random.Range(-jitter, jitter);
            float   rz     = Random.Range(-jitter, jitter);

            float y = floorY + Random.Range(0f, heapHeight);

            positions[i]     = new Vector3(baseXZ.x + rx, y, baseXZ.z + rz);
            prevPositions[i] = positions[i];
        }
    }
}

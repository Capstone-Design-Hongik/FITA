// 최신화 260430
// 최신화내용: FaceCameraYawOnly를 AngleAxis 기반으로 변경(X/Z 기울기 원천 차단).
//             Initialize에서 CacheModalOffsets 호출 전 FaceCameraYawOnly(objectRoot)를 선행 적용,
//             objectRoot 초기 회전(FBX import X축 등) 영향 없이 올바른 로컬 오프셋 캐시.

// 스크립트 이름 : InteractableGuideControllerBase.cs
// 스크립트 기능 : 인터랙티브 가이드 Prefab이 공통으로 사용하는 베이스 컨트롤러
//                 1. InteractableManager로부터 초기화 정보(class id, camera, ownerManager) 전달받음
//                 2. inactivity timer(4초/8초) 공통 관리
//                 3. Quit 버튼 지연 삭제(0.5초) 처리
//                 4. 마지막 종료 시 manager에 unregister 요청
//                 5. Canvas / FBX fade-out 공통 처리
//                 6. XZ 평면에서 사용자 정면 바라보기(Yaw only) 공통 처리
// 입력 파라미터 : Initialize(ownerManager, classId, centerEyeCamera)
// 리턴 타입 : 없음 (MonoBehaviour)

using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public abstract class InteractableGuideControllerBase : MonoBehaviour
{
    [Header("Common References")]
    public Transform objectRoot;            // 실제 grab으로 움직이는 루트 (현재 Hierarchy의 Object)
    public GameObject[] modals;             // Modal_1 ~ Modal_n
    public Renderer[] fadeRenderers;        // FBX 쪽 fade 대상 Renderer들

    [Header("Timeout Settings")]
    public float introTimeout = 4.0f;       // 1단계(Use 전) inactivity timeout
    public float activeTimeout = 8.0f;      // Use 이후 단계 inactivity timeout
    public float quitDelay = 0.5f;          // Quit 버튼 후 삭제 지연
    public float fadeOutDuration = 1.0f;    // 마지막 종료 시 fade-out 시간

    [Header("Destroy Root")]
    public GameObject destroyRoot;


    // 모든 단계 완료 시 발동 (classId 전달). ServerManager가 구독하여 이벤트 카운트 갱신.
    public System.Action<int> OnAllStepsCompleted;

    protected InteractableManager ownerManager;
    protected Camera centerEyeCamera;
    protected int detectedClassId = -1;

    protected bool initialized = false;
    protected bool isClosing = false;
    protected bool isObjectGrabbed = false;

    // inactivity 타이머는 "deadline 시각"을 저장하는 방식으로 관리
    protected float inactivityDeadline = -1f;

    // 각 Modal의 "Object 기준 로컬 오프셋" 캐시
    // 사용자가 grab으로 소화기를 옮긴 뒤 놓았을 때, 이 오프셋을 기준으로 다시 붙게 됨
    protected Vector3[] modalLocalOffsets;

    // Prefab에서 설정한 각 Modal의 초기 X 기울기(world euler X) 캐시.
    // FaceCameraYawOnly는 X=0으로 만들지만, Prefab 디자이너가 의도한 X tilt를 매 프레임 복원한다.
    protected float[] modalInitialXTilts;

    // 현재 활성화된 Modal index
    protected int currentModalIndex = -1;

    // Canvas fade를 위해 CanvasGroup 캐시
    protected CanvasGroup[] modalCanvasGroups;

    // Renderer material alpha 제어를 위한 런타임 material 캐시
    protected readonly List<Material> runtimeFadeMaterials = new List<Material>();
    protected readonly List<Color> runtimeBaseColors = new List<Color>();


    // 함수 이름 : Initialize()
    // 함수 기능 : InteractableManager가 Prefab 생성 직후 호출하는 초기화 함수.
    //             CacheModalOffsets 전에 FaceCameraYawOnly(objectRoot)를 먼저 적용하여
    //             objectRoot의 FBX 임포트 X축 회전 등 초기 회전을 제거한 상태에서
    //             Modal 로컬 오프셋을 캐시한다. 이를 통해 런타임 RefreshCurrentModalTransform
    //             에서 TransformPoint가 올바른 월드 위치를 생성하고 Modal X 기울기를 방지.
    // 입력 파라미터 : owner(InteractableManager), classId(int), cam(Camera)
    // 리턴 타입 : void
    public virtual void Initialize(InteractableManager owner, int classId, Camera cam)
    {
        ownerManager = owner;
        detectedClassId = classId;
        centerEyeCamera = cam;
        initialized = true;

        // objectRoot를 카메라 방향 기준 Y축 전용 회전으로 사전 정렬 후 오프셋 캐시.
        // FBX 임포트로 인한 X/Z 초기 회전이 남아있더라도 올바른 로컬 오프셋을 보장한다.
        FaceCameraYawOnly(objectRoot);
        CacheModalOffsets();
        CacheCanvasGroups();
        CacheFadeMaterials();

        OnInitialized();
    }


    // 함수 이름 : OnInitialized()
    // 함수 기능 : 하위 클래스에서 초기화 마무리용으로 override하는 함수
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    protected abstract void OnInitialized();


    protected virtual void Update()
    {
        if (!initialized || isClosing) return;

        if (inactivityDeadline > 0f && Time.time >= inactivityDeadline)
        {
            CloseSelf(true, 1.0f);
        }
    }


    protected virtual void LateUpdate()
    {
        if (!initialized || isClosing) return;
        if (objectRoot == null || centerEyeCamera == null) return;

        // grab 중에는 face-camera를 하지 않음
        // grab 해제 상태일 때만 Object가 XZ 평면 기준으로 사용자 정면을 보게 함
        if (!isObjectGrabbed)
        {
            FaceCameraYawOnly(objectRoot);
            RefreshCurrentModalTransform();
        }
    }


    // 함수 이름 : CacheModalOffsets()
    // 함수 기능 : 각 Modal의 초기 위치를 Object 기준 로컬 좌표로 저장.
    //             아울러 Prefab에서 지정한 초기 X 기울기(world euler X)도 함께 캐시한다.
    //             이 캐시는 RefreshCurrentModalTransform에서 FaceCameraYawOnly 이후
    //             X tilt를 복원하는 데 사용된다.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    protected void CacheModalOffsets()
    {
        if (modals == null || objectRoot == null)
            return;

        modalLocalOffsets  = new Vector3[modals.Length];
        modalInitialXTilts = new float[modals.Length];

        for (int i = 0; i < modals.Length; i++)
        {
            if (modals[i] == null) continue;
            modalLocalOffsets[i]  = objectRoot.InverseTransformPoint(modals[i].transform.position);
            modalInitialXTilts[i] = modals[i].transform.eulerAngles.x;
        }
    }


    // 함수 이름 : CacheCanvasGroups()
    // 함수 기능 : 각 Modal root에 CanvasGroup을 확보하여 alpha fade에 사용
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    protected void CacheCanvasGroups()
    {
        if (modals == null) return;

        modalCanvasGroups = new CanvasGroup[modals.Length];

        for (int i = 0; i < modals.Length; i++)
        {
            if (modals[i] == null) continue;

            CanvasGroup cg = modals[i].GetComponent<CanvasGroup>();
            if (cg == null) cg = modals[i].AddComponent<CanvasGroup>();
            modalCanvasGroups[i] = cg;
        }
    }


    // 함수 이름 : CacheFadeMaterials()
    // 함수 기능 : FBX Renderer들의 runtime material을 캐시하고, 이후 alpha fade에 사용
    //             주의: 실제 alpha fade가 보이려면 material/shader가 투명 alpha 변경을 허용해야 함
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    protected void CacheFadeMaterials()
    {
        runtimeFadeMaterials.Clear();
        runtimeBaseColors.Clear();

        if (fadeRenderers == null) return;

        foreach (Renderer r in fadeRenderers)
        {
            if (r == null) continue;

            // renderer.materials 접근 시 runtime 복제본을 사용하게 됨
            Material[] mats = r.materials;
            foreach (Material mat in mats)
            {
                if (mat == null) continue;

                runtimeFadeMaterials.Add(mat);
                runtimeBaseColors.Add(GetMaterialColor(mat));
            }
        }
    }


    // 함수 이름 : SetCurrentModal()
    // 함수 기능 : 하나의 Modal만 활성화하고 나머지는 비활성화
    // 입력 파라미터 : modalIndex(int)
    // 리턴 타입 : void
    protected void SetCurrentModal(int modalIndex)
    {
        currentModalIndex = modalIndex;

        for (int i = 0; i < modals.Length; i++)
        {
            if (modals[i] == null) continue;
            modals[i].SetActive(i == modalIndex);
        }

        RefreshCurrentModalTransform();
    }


    // 함수 이름 : RefreshCurrentModalTransform()
    // 함수 기능 : 현재 활성화된 Modal을 Object 주변의 캐시된 위치로 다시 붙여줌.
    //             FaceCameraYawOnly로 Y 방향만 정렬한 뒤, Prefab에서 지정한 초기 X 기울기를
    //             복원하여 디자이너 의도(예: X=50°)를 유지한다.
    //             grab 중에는 따라가지 않으며, grab 해제 후 다시 최신 위치로 스냅됨
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    protected void RefreshCurrentModalTransform()
    {
        if (currentModalIndex < 0 || modals == null || modalLocalOffsets == null) return;
        if (currentModalIndex >= modals.Length) return;
        if (modals[currentModalIndex] == null || objectRoot == null) return;

        Transform modalTr = modals[currentModalIndex].transform;

        // Object 기준 초기 배치 오프셋을 현재 Object 위치/회전에 맞춰 다시 계산
        Vector3 worldPos = objectRoot.TransformPoint(modalLocalOffsets[currentModalIndex]);
        modalTr.position = worldPos;

        // Y축만 카메라 방향으로 정렬 (X=0, Z=0이 수학적으로 보장됨)
        FaceCameraYawOnly(modalTr);

        // Prefab에서 지정한 초기 X 기울기 복원.
        // FaceCameraYawOnly가 X=0으로 만들기 때문에, 캐시한 원래 X tilt를 다시 덮어씀.
        if (modalInitialXTilts != null && currentModalIndex < modalInitialXTilts.Length)
        {
            Vector3 euler = modalTr.rotation.eulerAngles;
            modalTr.rotation = Quaternion.Euler(modalInitialXTilts[currentModalIndex], euler.y, euler.z);
        }
    }


    // 함수 이름 : ArmIntroTimeout()
    // 함수 기능 : 1단계(Use 이전) inactivity timer를 4초로 설정
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    protected void ArmIntroTimeout()
    {
        inactivityDeadline = Time.time + introTimeout;
    }


    // 함수 이름 : ArmActiveTimeout()
    // 함수 기능 : Use 이후 단계 inactivity timer를 8초로 설정
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    protected void ArmActiveTimeout()
    {
        inactivityDeadline = Time.time + activeTimeout;
    }


    // 함수 이름 : ClearTimeout()
    // 함수 기능 : inactivity timer를 비활성화
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    protected void ClearTimeout()
    {
        inactivityDeadline = -1f;
    }


    // 함수 이름 : FaceCameraYawOnly()
    // 함수 기능 : target이 XZ 평면 기준으로만 사용자 정면을 보도록 회전.
    //             AngleAxis(yaw, Vector3.up)을 사용하여 X=0, Z=0을 수학적으로 보장한다.
    //             LookRotation 대비 수치 오차로 인한 X축 기울기 발생 가능성 제거.
    // 입력 파라미터 : target(Transform)
    // 리턴 타입 : void
    protected void FaceCameraYawOnly(Transform target)
    {
        if (target == null || centerEyeCamera == null) return;

        Vector3 dir = centerEyeCamera.transform.position - target.position;
        dir.y = 0f;

        if (dir.sqrMagnitude < 0.0001f) return;

        // Atan2(-dir.x, -dir.z): 카메라→target 방향(XZ)의 yaw 각도.
        // AngleAxis는 순수 Y축 회전만 생성하므로 X/Z 성분이 0으로 보장됨.
        float yaw = Mathf.Atan2(-dir.x, -dir.z) * Mathf.Rad2Deg;
        target.rotation = Quaternion.AngleAxis(yaw, Vector3.up);
    }


    // 함수 이름 : CloseSelf()
    // 함수 기능 : delay 후 Prefab을 종료하며, 옵션에 따라 fade-out도 수행
    // 입력 파라미터 : useFade(bool), delay(float)
    // 리턴 타입 : void
    protected void CloseSelf(bool useFade, float delay)
    {
        if (isClosing) return;
        StartCoroutine(CoCloseSelf(useFade, delay));
    }


    // 함수 이름 : CoCloseSelf()
    // 함수 기능 : 실제 종료 코루틴
    // 입력 파라미터 : useFade(bool), delay(float)
    // 리턴 타입 : IEnumerator
    protected IEnumerator CoCloseSelf(bool useFade, float delay)
    {
        isClosing = true;
        ClearTimeout();

        if (delay > 0f)
            yield return new WaitForSeconds(delay);

        if (useFade)
            yield return StartCoroutine(CoFadeOut());

        GameObject targetToDestroy = destroyRoot != null ? destroyRoot : transform.root.gameObject;

        ownerManager?.NotifyInstanceDestroyed(detectedClassId, targetToDestroy);
        Destroy(targetToDestroy);
    }

    // 함수 이름 : CoFadeOut()
    // 함수 기능 : Modal(Canvas)과 FBX Renderer들의 alpha를 1초 동안 줄여서 fade-out
    // 입력 파라미터 : 없음
    // 리턴 타입 : IEnumerator
    protected IEnumerator CoFadeOut()
    {
        float t = 0f;

        while (t < fadeOutDuration)
        {
            t += Time.deltaTime;
            float k = 1f - Mathf.Clamp01(t / fadeOutDuration);

            // Modal alpha
            if (modalCanvasGroups != null)
            {
                foreach (CanvasGroup cg in modalCanvasGroups)
                {
                    if (cg != null) cg.alpha = k;
                }
            }

            // FBX material alpha
            for (int i = 0; i < runtimeFadeMaterials.Count; i++)
            {
                Material mat = runtimeFadeMaterials[i];
                if (mat == null) continue;

                Color baseColor = runtimeBaseColors[i];
                Color newColor = baseColor;
                newColor.a = baseColor.a * k;
                SetMaterialColor(mat, newColor);
            }

            yield return null;
        }
    }


    // 함수 이름 : GetMaterialColor()
    // 함수 기능 : material의 대표 색상 프로퍼티(_BaseColor 또는 _Color)를 읽음
    // 입력 파라미터 : mat(Material)
    // 리턴 타입 : Color
    protected Color GetMaterialColor(Material mat)
    {
        if (mat.HasProperty("_BaseColor")) return mat.GetColor("_BaseColor");
        if (mat.HasProperty("_Color")) return mat.GetColor("_Color");
        return Color.white;
    }


    // 함수 이름 : SetMaterialColor()
    // 함수 기능 : material의 대표 색상 프로퍼티(_BaseColor 또는 _Color)에 값을 씀
    // 입력 파라미터 : mat(Material), color(Color)
    // 리턴 타입 : void
    protected void SetMaterialColor(Material mat, Color color)
    {
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
    }


    // 함수 이름 : OnObjectGrabStarted()
    // 함수 기능 : Object를 grab 시작했을 때 외부 인터랙션 이벤트에서 호출
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public virtual void OnObjectGrabStarted()
    {
        if (isClosing) return;
        isObjectGrabbed = true;
        OnPassiveInteraction();
    }


    // 함수 이름 : OnObjectGrabEnded()
    // 함수 기능 : Object를 grab 해제했을 때 외부 인터랙션 이벤트에서 호출
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public virtual void OnObjectGrabEnded()
    {
        if (isClosing) return;
        isObjectGrabbed = false;

        // 놓는 순간 최신 위치 기준으로 face-camera + modal 재배치
        FaceCameraYawOnly(objectRoot);
        RefreshCurrentModalTransform();

        OnPassiveInteraction();
    }


    // 함수 이름 : OnQuitPressed()
    // 함수 기능 : 모든 Modal의 Quit 버튼에서 공통으로 호출
    //             0.5초 지연 후 Prefab 종료
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public virtual void OnQuitPressed()
    {
        if (isClosing) return;
        CloseSelf(true, quitDelay);
    }


    // 함수 이름 : OnPassiveInteraction()
    // 함수 기능 : 잡기/포크 등 "단계는 안 넘어가지만 상호작용은 한 것"으로 간주될 때 호출
    //             현재 단계 정책에 맞게 inactivity timer를 갱신하도록 하위 클래스에서 구현
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    protected abstract void OnPassiveInteraction();
}
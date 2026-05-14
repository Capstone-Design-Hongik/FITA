// 스크립트 이름 : YoloVisualizer.cs
// 스크립트 기능 : YoloDetector.cs에서 탐지결과(Det 리스트)를 전달받아 Bounding Box를 표시
//                 a) 풀링방식 3D Bounding Box - 3D 공간에 박스 프리팹을 배치
//                 b) 풀링방식 2D Bounding Box - Canvas UI 상에 2D Bounding Box(RectTransform)를 배치
//                 c) (선택) YOLO 입력 원본 텍스처(srcTex)를 RawImage(debugRawImage)에 출력
// 입력 파라미터 : yoloDetector(YoloDetector.cs 참조), mainCam(Camera), detectionsRoot(Transform),
//                 boxPrefab3D(GameObject), label(TextMeshProUGUI),
//                 bboxRoot(RectTransform), bboxPrefab2D(RectTransform), debugRawImage(RawImage)
// 리턴 타입 : 없음 (MonoBehaviour)

using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class YoloVisualizer : MonoBehaviour
{
    [Header("Dependencies")]
    public YoloDetector yoloDetector;       // (선택) 라벨링/임계값 등을 받아오는 곳
    public Camera mainCam;                  // 3D 박스 배치 시 FOV/Aspect 참조
    public Transform detectionsRoot;        // 3D 박스 프리팹 인스턴스 부모
    public GameObject boxPrefab3D;          // 3D Bounding Box 프리팹(비워둘 시 label만 업데이트)

    [Header("Display (optional)")]
    public TextMeshProUGUI label;           // 탐지 상태 로그 출력

    [Header("3D Placement")]
    public float depthMeters = 1.5f;        // 3D 박스 카메라 전방 배치 거리
    public bool fitWidthAndHeight = true;   // 3D 박스 크기 스케일링 여부

    [Header("2D Bounding Boxes")]
    public RectTransform bboxRoot;          // 2D 박스 프리팹 인스턴스 부모(UI)
    public RectTransform bboxPrefab2D;      // 2D 박스 프리팹(UI)

    [Header("Debug View")]
    public RawImage debugRawImage;          // YOLO 입력 원본 프레임 표시(디버그용)

    [Header("2D Box Styling (Per Class)")]
    [Tooltip("해당 클래스 ID에 매핑되는 2D 박스 색상")]
    public Class2DStyle[] class2DStyles;

    [Tooltip("매핑이 없을 때 사용할 기본 색상")]
    public Color default2DBoxColor = Color.white;

    [Header("Class Names (optional)")]
    [Tooltip("cls id -> 표시 이름. 인스펙터에서 설정한 순서대로 faucet, hydrant, extinguisher 등을 입력하세요.")]
    public string[] classNames = new[] { "faucet", "hydrant", "extinguisher" };

    [Serializable]
    public struct Class2DStyle
    {
        public int classId;   // 0=faucet, 1=hydrant, 2=extinguisher ...
        public Color color;
    }

    // 3D 박스 풀(재사용)
    private readonly List<Transform> pool = new();

    // 2D 박스 풀(재사용)
    private readonly List<RectTransform> bboxPool = new();

    // classId -> Color 매핑
    private Dictionary<int, Color> _clsColorMap;

    // 함수 이름 : Awake()
    // 함수 기능 : 인스펙터 설정 기반으로 classId->Color 매핑 테이블을 초기화
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void Awake()
    {
        BuildClassColorMap();
    }

    // 함수 이름 : OnValidate()
    // 함수 기능 : 에디터에서 값 변경 시 classId->Color 매핑 테이블을 재구성
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnValidate()
    {
        BuildClassColorMap();
    }

    // 함수 이름 : BuildClassColorMap()
    // 함수 기능 : class2DStyles 배열을 Dictionary로 변환하여 빠른 색상 조회가 가능하게 구성
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void BuildClassColorMap()
    {
        _clsColorMap = new Dictionary<int, Color>();
        if (class2DStyles == null) return;

        foreach (var s in class2DStyles)
        {
            // 중복 classId가 있으면 마지막 값이 우선
            _clsColorMap[s.classId] = s.color;
        }
    }

    // 함수 이름 : Apply2DBoxColor()
    // 함수 기능 : 2D 박스 프리팹(Image/Outline)에 클래스별 색상을 적용 (알파는 프리팹 설정 유지)
    // 입력 파라미터 : rt(RectTransform), cls(int)
    // 리턴 타입 : void
    private void Apply2DBoxColor(RectTransform rt, int cls)
    {
        if (rt == null) return;

        Color target = default2DBoxColor;
        if (_clsColorMap != null && _clsColorMap.TryGetValue(cls, out var mapped))
            target = mapped;

        // 1) bboxPrefab2D 루트 또는 자식에 Image가 있을 경우
        var img = rt.GetComponent<Image>();
        if (img == null) img = rt.GetComponentInChildren<Image>(true);

        if (img != null)
        {
            float a = img.color.a;
            img.color = new Color(target.r, target.g, target.b, a);
        }

        // 2) Outline 기반 테두리라면 Outline 색도 같이 맞춤
        var outline = rt.GetComponent<Outline>();
        if (outline == null) outline = rt.GetComponentInChildren<Outline>(true);

        if (outline != null)
        {
            float a = outline.effectColor.a;
            outline.effectColor = new Color(target.r, target.g, target.b, a);
        }
    }

    // 함수 이름 : Draw3DBoxes()
    // 함수 기능 : YoloDetector.cs에서 Det 리스트를 전달받아 3D 박스 프리팹을 풀링 방식으로 배치.
    //             boxPrefab3D(또는 detectionsRoot) 없을 시 label만 갱신
    // 입력 파라미터 : dets(List<Det>), imgW(int), imgH(int)
    // 리턴 타입 : void
    // 260128 기준 필요하지 않기에 주석처리(삭제)함.

    // public void Draw3DBoxes(List<Det> dets, int imgW, int imgH)
    // {
    //     // boxPrefab3D(또는 detectionsRoot) 없을 시 3D 바운딩박스 배치 없이 label만 갱신
    //     if (boxPrefab3D == null || detectionsRoot == null || mainCam == null)
    //     {
    //         UpdateLabelOnly(dets);
    //         return;
    //     }

    //     // 라벨 업데이트(선택)
    //     UpdateLabelOnly(dets);

    //     // 풀 확보 및 활성/비활성 관리
    //     int detCount = (dets != null) ? dets.Count : 0;
    //     EnsurePool(detCount);

    //     for (int i = 0; i < pool.Count; i++)
    //         pool[i].gameObject.SetActive(i < detCount);

    //     // 3D 배치에 필요한 카메라 시야각 계산
    //     float vFOV = mainCam.fieldOfView * Mathf.Deg2Rad;                       // 수직 FOV(rad)
    //     float hFOV = 2f * Mathf.Atan(Mathf.Tan(vFOV * 0.5f) * mainCam.aspect);  // 수평 FOV(rad)

    //     for (int i = 0; i < detCount; i++)
    //     {
    //         Det d = dets[i];
    //         Transform boxTf = pool[i];

    //         float boxW = d.x2 - d.x1;
    //         float boxH = d.y2 - d.y1;

    //         float cx = d.x1 + boxW * 0.5f;
    //         float cy = d.y1 + boxH * 0.5f;

    //         float u = cx / imgW;   // 0~1 (좌 → 우)
    //         float v = cy / imgH;   // 0~1 (상 → 하)

    //         float xAngle = (u - 0.5f) * hFOV;
    //         float yAngle = (0.5f - v) * vFOV; // Y 반전

    //         Vector3 dir =
    //             mainCam.transform.forward +
    //             Mathf.Tan(xAngle) * mainCam.transform.right +
    //             Mathf.Tan(yAngle) * mainCam.transform.up;

    //         dir.Normalize();

    //         Vector3 worldPos = mainCam.transform.position + dir * depthMeters;
    //         boxTf.position = worldPos;

    //         boxTf.rotation = Quaternion.LookRotation(
    //             boxTf.position - mainCam.transform.position,
    //             Vector3.up
    //         );

    //         if (fitWidthAndHeight)
    //         {
    //             float worldW = 2f * depthMeters * Mathf.Tan((boxW / imgW) * hFOV * 0.5f);
    //             float worldH = 2f * depthMeters * Mathf.Tan((boxH / imgH) * vFOV * 0.5f);

    //             boxTf.localScale = new Vector3(worldW, worldH, boxTf.localScale.z);
    //         }
    //     }
    // }

    // 함수 이름 : Draw2DBoxes()
    // 함수 기능 : YoloDetector.cs에서 전달받은 Det 리스트를 Canvas 상의 2D UI 박스로 표시.
    //             각 박스의 프리팹 내 텍스트를 탐지된 클래스 이름과 점수로 갱신함.
    // 입력 파라미터 : dets(List<Det>), imgW(int), imgH(int), srcTex(Texture, optional)
    // 리턴 타입 : void
    public void Draw2DBoxes(List<Det> dets, int imgW, int imgH, Texture srcTex = null)
    {
        UpdateLabelOnly(dets);
        
        if (debugRawImage != null && srcTex != null)
            debugRawImage.texture = srcTex;

        if (bboxRoot == null || bboxPrefab2D == null || dets == null)
            return;

        while (bboxPool.Count < dets.Count)
        {
            RectTransform rt = Instantiate(bboxPrefab2D, bboxRoot);
            bboxPool.Add(rt);
        }

        for (int i = 0; i < bboxPool.Count; i++)
        {
            bool active = i < dets.Count;
            if (bboxPool[i].gameObject.activeSelf != active)
                bboxPool[i].gameObject.SetActive(active);
        }

        float rootW = bboxRoot.rect.width;
        float rootH = bboxRoot.rect.height;

        for (int i = 0; i < dets.Count; i++)
        {
            Det d = dets[i];
            RectTransform rt = bboxPool[i];

            float boxW = d.x2 - d.x1;
            float boxH = d.y2 - d.y1;
            float cx = d.x1 + boxW * 0.5f;
            float cy = d.y1 + boxH * 0.5f;

            float u = cx / imgW;
            float v = cy / imgH;

            float uiX = (u - 0.5f) * rootW;
            float uiY = ((1f - v) - 0.5f) * rootH;

            float uiW = (boxW / imgW) * rootW;
            float uiH = (boxH / imgH) * rootH;

            rt.anchoredPosition = new Vector2(uiX, uiY);
            rt.sizeDelta = new Vector2(uiW, uiH);

            // --- [수정된 부분] 2D 박스에 클래스 이름 및 점수 표시 ---
            string cname = (d.cls >= 0 && d.cls < classNames.Length) ? classNames[d.cls] : $"cls{d.cls}";
            var txt = rt.GetComponentInChildren<TextMeshProUGUI>();
            if (txt != null)
                txt.text = $"{cname} {d.score:P0}"; // 예: hydrant 95%

            Apply2DBoxColor(rt, d.cls);
        }
    }

    // 함수 이름 : EnsurePool()
    // 함수 기능 : dets 개수(n)에 맞춰 3D 박스 풀을 확장
    // 입력 파라미터 : n(int)
    // 리턴 타입 : void
    private void EnsurePool(int n)
    {
        while (pool.Count < n)
        {
            GameObject go = Instantiate(boxPrefab3D, detectionsRoot);
            pool.Add(go.transform);
        }
    }

    // 함수 이름 : UpdateLabelOnly()
    // 함수 기능 : 가장 높은 점수를 가진 탐지체의 클래스 이름과 점수로 화면 상단 라벨 텍스트 갱신.
    //             classNames 배열을 참조하여 숫자 ID 대신 실제 이름을 출력함.
    // 입력 파라미터 : dets(List<Det>)
    // 리턴 타입 : void
    private void UpdateLabelOnly(List<Det> dets)
    {
        if (label == null) return;

        if (dets != null && dets.Count > 0)
        {
            Det best = dets[0];
            for (int i = 1; i < dets.Count; i++)
                if (dets[i].score > best.score) best = dets[i];

            // --- [수정된 부분] classNames 배열을 사용하여 실제 이름 가져오기 ---
            string cname = (best.cls >= 0 && best.cls < classNames.Length) 
                ? classNames[best.cls] 
                : $"cls{best.cls}";

            label.text = $"Detected: {cname} ({best.score:P0}) • total {dets.Count}";
        }
        else
        {
            label.text = "Detected: (none)";
        }
    }
}

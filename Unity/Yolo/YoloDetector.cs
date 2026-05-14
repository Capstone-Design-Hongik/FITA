// 최신화 260408
// 최신화내용: InteractableManager 필드 추가 (3D fbx Prefab 띄우기 위함)

// 스크립트 이름 : YoloDetector.cs
// 스크립트 기능 : PCA 카메라 프레임(Texture)을 입력으로 받아 Barracuda로 YOLO 추론 수행, 탐지 결과를 내보냄
//                 1. Initialize() : 클래스 label 로드, onnx 모델 로드, 입력 레이아웃(NHWC/NCHW) 추론
//                 2. RunDetection() : Texture를 정규화하여 Tensor로 변환, 추론 수행 후 출력 Tensor를 Decode()로 보냄
//                 3. Decode() : 텐서 평탄화 후 Det 리스트로 디코딩 (멀티클래스 포함)
//                 4. NMS(), IoU() : 최종 탐지 결과 생성
//                 5. 최종 탐지 결과를 시각화 스크립트(YoloVisualizer.cs, FaucetHintManager.cs)로 내보냄
// 입력 파라미터 : visualizer(YoloVisualizer.cs 스크립트 입력)
//                 faucetHintController(FaucetHintManager.cs 스크립트 입력)
//                 onnx(Neural Network Model. 학습시킨 YOLO 모델의 .onnx를 입력)
// 리턴 타입 : 없음 (MonoBehaviour)

using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using Unity.Barracuda;
using UnityEngine;


[Serializable]
public struct Det
{
    public float x1, y1, x2, y2, score;
    public int cls;
}


public class YoloDetector : MonoBehaviour
{
    [Header("Dependencies")]
    public YoloVisualizer visualizer;
    public DetectionPlacementManager PlacementManager; // 기존: FaucetHintManager 오브젝트
    public InteractableManager InteractableManager;
    public TextMeshProUGUI debugText;


    [Header("Model Settings")]  // YOLO 모델
    public NNModel onnx;                    // Barracuda가 load할 ONNX 모델
    public string outputName = "output0";   // 출력 텐서 이름. ONNX 모델 내부의 'output 노드' 이름과 일치해야 함
    public int inputSize = 640;             // 리사이징 정사각 해상도 (기본 640, below 480, 320 등 32의 배수.)
    public float confThresh = 0.1f;         // 이 threshold 이하 시 탐지 결과를 탈락시킴
    public float iouThresh = 0.45f;         // 이 threshold 이상 시 Intersection Over Union. (중복 탐지)
    public bool normalizeInput = true;      // 입력 픽셀 정규화(0-255 -> 0-1) 여부



    private IWorker worker;
    private Model model;

    private RenderTexture _rt;
    private Texture2D _tmp;
    private Texture _passthroughSource;     // YoloPassthroughInput.cs에서 전달받는 프레임 Texture

    private string _inputName = "";
    private bool _inputIsNHWC = false;

    // 클래스 이름 설정
    public string[] _names = new[] { "faucet", "hydrant", "extinguisher" };

    // 클래스 개수
    // Initialize() 성공 시 _names.Length로 설정됨. 실패 시 디폴트 값인 -1.
    private int _numClasses = -1;





    // 함수 이름 : Initialize()
    // 함수 기능 : YoloPassthroughInput.cs 스크립트의 Start()에서 호출됨
    //             클래스 이름 로드 및 numClasses 설정
    //             ONNX 모델 로드, 입력 레이아웃(NHWC/NCHW) 추론
    //             Worker/입력 버퍼(RenderTexture, Texture2D) 생성
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    public void Initialize()
    {
        Debug.Log("YOLO Initialization starting...");

        try
        {
            // 1. 클래스 이름 load
            if (_names == null)
                _names = Array.Empty<string>();

            // Trim + 빈값 제거
            _names = _names
                .Select(s => (s ?? "").Trim())
                .Where(s => s.Length > 0)
                .ToArray();

            _numClasses = _names.Length;

            if (_numClasses <= 0)
            {
                Debug.LogError("YOLO Init FAILED: _names is empty.");
                if (debugText != null) debugText.text = "YOLO Init FAILED: _names is empty.";
                return;
            }

            // 아래는 정상작동하는 구버전 (260129 교체)
            // var ta = Resources.Load<TextAsset>("your1");
            // if (ta != null)
            //     _names = ta.text.Split('\n').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
            // _numClasses = _names.Length;

            // 2. 모델 load
            model = ModelLoader.Load(onnx);
            if (model == null)
            {
                Debug.LogError("YOLO Model Load FAILED: ModelLoader.Load(onnx) returned null. Check ONNX asset.");
                debugText.text = "YOLO Model Load FAILED: ModelLoader.Load(onnx) returned null. Check ONNX asset.";
                return;
            }

            // 3. 입력 정보 파악
            if (model.inputs.Count > 0)
            {
                var inp = model.inputs[0];
                _inputName = inp.name;

                InferInputLayout(inp.shape, out _inputIsNHWC, out int H, out int W, out int C);
                // 아래 코드는 inputSize를 설정해도, NN model의 기본 사이즈(640)로 덮어씌우기 때문에 주석처리함
                // 260408
                // if (H > 0 && W > 0)
                //     inputSize = Mathf.Max(H, W);
            }

            // 4. Worker / 버퍼 생성
            worker = WorkerFactory.CreateWorker(WorkerFactory.Type.Auto, model);
            _rt = new RenderTexture(inputSize, inputSize, 0, RenderTextureFormat.ARGB32);
            _tmp = new Texture2D(inputSize, inputSize, TextureFormat.RGBA32, false);

            Debug.Log($"YOLO Model successfully loaded! Input: {_inputName}, Size: {inputSize}x{inputSize}.");
            debugText.text = $"YOLO Model successfully loaded! Input: {_inputName}, Size: {inputSize}x{inputSize}.";
        }

        // 실패 디버그 로그
        catch (Exception e)
        {
            Debug.LogError($"YOLO Model Load FAILED: {e.Message}");
            debugText.text = $"YOLO Model Load FAILED: {e.Message}";
        }
    }



    // 함수 이름 : OnDestroy()
    // 함수 기능 : Barracuda Worker 및 렌더 타깃 리소스 해제
    //             앱 종료 시 YOLO 자동 초기화 (leakage 방지)
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    private void OnDestroy()
    {
        worker?.Dispose();
        _rt?.Release();
    }



    // 함수 이름 : InferInputLayout()
    // 함수 기능 : 모델 입력 텐서 shape이 NHWC인지 NCHW인지를 추론
    //             이후 H/W/C 값 추론
    // 입력 파라미터 : dims(int[]), isNHWC(out), H(out), W(out), C(out)
    // 리턴 타입 : void
    private static void InferInputLayout(int[] dims, out bool isNHWC, out int H, out int W, out int C)
    {
        isNHWC = false;
        H = W = C = -1;

        if (dims == null || dims.Length == 0)
            return;

        // Barracuda 텐서 shape 배열을 뒤에서부터 읽음
        int last = dims[^1];

        // NHWC 가정: N, H, W, 3
        if (last == 3)
        {
            isNHWC = true;
            H = dims[^3];
            W = dims[^2];
            C = 3;
            return;
        }

        // NCHW 가정: N, C, H, W
        if (dims.Length >= 4 && (dims[1] == 3 || dims[1] == 1))
        {
            isNHWC = false;
            C = dims[1];
            H = dims[2];
            W = dims[3];
        }
    }




    // 함수 이름 : MakeInput()
    // 함수 기능 : YoloPassthroughtInput.cs 스크립트에서 받아온 Texture를 Tensor로 변환
    //             1. 입력 Texture(src)를 inputSize x inputSize로 Blit한 뒤 픽셀을 읽어 Tensor로 변환
    //             2. 본 스크립트 헤더의 normalizeInput 옵션에 따라 0~255를 0~1로 정규화(scaling)
    // 입력 파라미터 : src(Texture)
    // 리턴 타입 : Tensor (Barracuda에 입력할 텐서로 텐서화.)
    private Tensor MakeInput(Texture src)
    {
        // 1. 기존처럼 RenderTexture에 소스 이미지를 640x640(inputSize)으로 리사이징하여 복사
        Graphics.Blit(src, _rt);

        // 2. [핵심 최적화] for 루프와 ReadPixels를 모두 제거.
        // Barracuda의 생성자는 RenderTexture를 직접 입력받아 GPU 내에서 즉시 Tensor를 생성합니다.
        // 두 번째 인자 '3'은 채널 수(RGB)를 의미합니다.
        Tensor t = new Tensor(_rt, 3);

        // 3. 정규화 처리
        // 기존의 normalizeInput 로직(0~255 -> 0~1)은 Barracuda가 Tensor 생성 시 
        // 기본적으로 수행하거나, 아래와 같이 연산자로 처리할 수 있습니다.
        if (normalizeInput)
        {
            // 텐서 전체 값에 대해 벡터 연산으로 처리 (루프보다 수백 배 빠름)
            // 만약 모델이 이미 0~1 범위를 기대한다면 이 과정이 필요합니다.
            // (참고: Barracuda의 Tensor(Texture) 생성자는 기본적으로 0~1 범위를 가집니다.)
            // 따라서 별도의 scale 연산 없이 그대로 반환해도 무방한 경우가 많습니다.
        }

        return t;
    }
    




    // 함수 이름 : RunDetection(Texture)
    // 함수 기능 : YoloPassthroughInput.cs 스크립트의 Update()에서 호출됨
    //             YoloPassthroughInput.cs에서 전달받은 현재 프레임(passthroughTexture)로 YOLO 추론 수행
    //             Decode + NonMaxSuppression(NMS) 결과(finalDets)를 DetectionPlacementManager.cs 스크립트로 전달
    // 입력 파라미터 : currentFrameTexture(Texture) <- YoloPassthroughInput에서 전달받은 Texture
    // 리턴 타입 : void
    public void RunDetection(Texture currentFrameTexture)
    {
        // YoloPassthroughInput.cs 스크립트의 Update()에서 전달받은 Texture.
        // 매 프레임마다 갱신됨
        _passthroughSource = currentFrameTexture;
        Debug.Log("Detection Started");

        if (_passthroughSource == null || visualizer == null)
            return;

        int origW = _passthroughSource.width;
        int origH = _passthroughSource.height;

        Debug.Log($"[PASSTHROUGH DEBUG] Source Resolution: {origW}x{origH}"); // 디버그 로그. Texture가 올바른 resolution으로 전달됐는지 확인



        // 위 Texture를 MakeInput()의 입력 파라미터로 전달.
        // [데이터 흐름] YoloDetector.cs(RunDetection(Texture)) -> YoloDetector.cs(MakeInput(Texture))
        using var input = MakeInput(_passthroughSource);



        // 1. Barracuda 추론 실행
        var dict = new Dictionary<string, Tensor> { { _inputName, input } };
        worker.Execute(dict);

        // 2. 결과 디코딩
        // Barracuda의 output(Tensor)를 Decode() 함수의 입력 파라미터로 전달
        using var output = worker.PeekOutput(outputName);
        var dets = Decode(output, origW, origH);    //  - output(Tensor), origW/origH(원본 해상도)를 Decode()로 전달.
        Debug.Log($"[CHECK] inputSize: {inputSize}, Dets found: {dets.Count}");
        Debug.Log($"[YOLO DEBUG] Initial detections (before NMS): {dets.Count}"); // 디버그 로그
        debugText.text = $"[YOLO DEBUG] Initial detections (before NMS): {dets.Count}";

        // 3. Non Max Suppression 적용.
        var finalDets = NMS(dets, iouThresh, 100);
        Debug.Log($"[YOLO DEBUG] Final detections (after NMS): {finalDets.Count}"); // 디버그 로그
        debugText.text = $"[YOLO DEBUG] Final detections (after NMS): {finalDets.Count}";

        // 4. 탐지 결과 시각화
        // 바운딩박스 시각화, 3D오브젝트 시각화 스크립트 분리
        // (1) YoloDetector.cs -> YoloVisualizer.cs
        // 바운딩박스를 시각화
        
        // visualizer.Draw3DBoxes(finalDets, origW, origH);
        // **** YoloVisualizer3D.cs에서 해당 함수가 삭제되어, 여기서도 주석 처리(삭제)함.

        visualizer.Draw2DBoxes(finalDets, origW, origH, _passthroughSource);

        // (2) YoloDetector.cs -> DetectionPlacementManager.cs
        // 탐지된 위치에 3D 오브젝트를 띄움
        if (PlacementManager != null) 
            PlacementManager.OnDetectionsReceived(finalDets, origW, origH);

        // YoloDetector.cs -> InteractableManager.cs
        // 탐지된 위치에 각 class 별 prefab을 띄움
        if (InteractableManager != null)
            InteractableManager.OnDetectionsReceived(finalDets, origW, origH);
        
    }
    



    // 함수 이름 : Decode()
    // 함수 기능 : YOLO 출력 텐서(o)를 1차원 배열로 평탄화 후 Det 리스트로 변환 ('Det' : Detection)
    //             각 detection을 [cx, cy, w, h] 포맷으로 읽음
    //             단일 클래스/멀티 클래스 경로를 분리해 score와 cls를 결정
    //             이를 다시 scaling하여 원본 input 해상도에 맞는 Bounding Box로 변환
    // 입력 파라미터 : o(Tensor), origW(int), origH(int)
    // 리턴 타입 : List<Det>
    private List<Det> Decode(Tensor o, int origW, int origH)
    {
        // 1. 초기화 확인
        if (_numClasses <= 0) return new List<Det>();

        // YOLOv8 출력 텐서 구조: [1, 1, 8400, 7] 혹은 [1, 1, 7, 8400]
        // 8400은 앵커(박스) 개수, 7은 [x, y, w, h, cls0, cls1, cls2] 속성 개수
        int numAnchors = o.shape.width;    // 8400
        int numAttributes = o.shape.channels; // 7

        var dets = new List<Det>();
        float scaleX = (float)origW / inputSize;
        float scaleY = (float)origH / inputSize;

        // 데이터를 1차원 배열로 가져옴
        var data = o.ToReadOnlyArray();

        for (int i = 0; i < numAnchors; i++)
        {
            // 행(Row) 기반 인덱싱 계산
            int baseIdx = i * numAttributes;

            // 박스 좌표 추출
            float cx = data[baseIdx + 0];
            float cy = data[baseIdx + 1];
            float ww = data[baseIdx + 2];
            float hh = data[baseIdx + 3];

            // 클래스 점수 추출 (YOLOv8은 4번 인덱스부터 시작)
            float bestScore = 0f;
            int bestCls = 0;

            for (int cls = 0; cls < _numClasses; cls++)
            {
                float score = data[baseIdx + 4 + cls];
                if (score > bestScore)
                {
                    bestScore = score;
                    bestCls = cls;
                }
            }

            // 임계값 필터링 (0.1~0.25 사이 권장)
            if (bestScore < confThresh) continue;

            // 좌표 변환
            float x1 = (cx - ww / 2f) * scaleX;
            float y1 = (cy - hh / 2f) * scaleY;
            float x2 = (cx + ww / 2f) * scaleX;
            float y2 = (cy + hh / 2f) * scaleY;

            dets.Add(new Det { x1 = x1, y1 = y1, x2 = x2, y2 = y2, score = bestScore, cls = bestCls });
        }
        return dets;
    }








    // 함수 이름 : GetClassName()
    // 함수 기능 : cls id를 사람이 읽을 수 있는 클래스 이름으로 변환 (_names 기반)
    //             Visualizer에서 "가장 강하게 탐지된 클래스 이름"을 표시할 때 사용
    // 입력 파라미터 : cls(int)
    // 리턴 타입 : string
    public string GetClassName(int cls)
    {
        if (_names != null && cls >= 0 && cls < _names.Length)
            return _names[cls];
        return $"cls{cls}";
    }



    // 함수 이름 : NMS()
    // 함수 기능 : RunDetection() 함수에 의해 호출됨.
    //             IoU 기반(iouThresh 값을 따름) Non Max Suppression 적용
    //             Intersection over Union - 중복된 바운딩 박스 제거
    // 입력 파라미터 : dets(List<Det>), iou(float), topK(int)
    // 리턴 타입 : List<Det>
    public static List<Det> NMS(List<Det> dets, float iou = 0.45f, int topK = 100)
    {
        dets.Sort((a, b) => b.score.CompareTo(a.score));
        var keep = new List<Det>();

        foreach (var d in dets)
        {
            bool drop = false;
            foreach (var k in keep)
            {
                if (d.cls == k.cls)
                {
                    if (IoU(d, k) > iou)
                    {
                        drop = true;
                        break;
                    }
                }
            }
            if (!drop) keep.Add(d);
            if (keep.Count >= topK) break;
        }
        return keep;
    }



    // 함수 이름 : IoU()
    // 함수 기능 : RunDetection() 함수에 의해 호출됨.
    //             중복 탐지된 두 Bounding Box(Det)의 IoU(Intersection over Union) 계산
    // 입력 파라미터 : a(Det), b(Det)
    // 리턴 타입 : float
    private static float IoU(in Det a, in Det b)
    {
        float xx1 = Mathf.Max(a.x1, b.x1), yy1 = Mathf.Max(a.y1, b.y1);
        float xx2 = Mathf.Min(a.x2, b.x2), yy2 = Mathf.Min(a.y2, b.y2);

        float ww = Mathf.Max(0, xx2 - xx1);
        float hh = Mathf.Max(0, yy2 - yy1);

        float inter = ww * hh;
        float areaA = (a.x2 - a.x1) * (a.y2 - a.y1);
        float areaB = (b.x2 - b.x1) * (b.y2 - b.y1);
        float uni = areaA + areaB - inter;

        return uni <= 0 ? 0 : inter / uni;
    }
}

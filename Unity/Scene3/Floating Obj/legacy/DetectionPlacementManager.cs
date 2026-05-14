// 최신화 260308

using System.Collections.Generic;
using UnityEngine;
using TMPro;
using Meta.XR;

public class DetectionPlacementManager : MonoBehaviour
{
    [Header("Dependencies")]
    public EnvironmentRaycastManager raycastManager;
    public Camera centerEyeCamera;

    [Header("Prefab Settings")]
    public GameObject interactionBoxPrefab; 

    [Header("YOLO Mapping")]
    public float minScore; // 최소 Confidence Score of YOLO

    // 중복 생성을 너무 빈번하게 하지 않기 위한 최소 쿨타임 (선택 사항)
    private Dictionary<int, float> lastSpawnTime = new Dictionary<int, float>();
    public float spawnInterval = 5.0f; 

    public void OnDetectionsReceived(List<Det> dets, int frameWidth, int frameHeight)
    {
        if (raycastManager == null || !raycastManager.enabled) return;
        if (dets == null || dets.Count == 0) return;

        foreach (var d in dets)
        {
            if (d.score < minScore) continue;

            // 특정 클래스가 방금 생성되었다면 연사 방지를 위해 패스 (최신화 방지 로직의 보조)
            if (lastSpawnTime.ContainsKey(d.cls) && Time.time - lastSpawnTime[d.cls] < spawnInterval)
                continue;

            float cx = (d.x1 + d.x2) * 0.5f;
            float cy = (d.y1 + d.y2) * 0.5f;
            Vector2 viewportUV = new Vector2(cx / (float)frameWidth, 1.0f - (cy / (float)frameHeight));

            Ray ray = centerEyeCamera.ViewportPointToRay(viewportUV);
            
            if (raycastManager.Raycast(ray, out EnvironmentRaycastHit hit, 3.0f))
            {
                Vector3 toCamera = (centerEyeCamera.transform.position - hit.point).normalized;
                Vector3 spawnPos = hit.point
                    + Vector3.up * 0.20f      // HitPoint 위로 15cm
                    + toCamera * 0.05f;       // 사용자쪽으로 5cm만큼 offset 시킴

                CreateTemporaryBox(d.cls, spawnPos);
            }
        }
    }

    private void CreateTemporaryBox(int classId, Vector3 position)
    {
        // 1. 오브젝트 생성 (위치는 Hit 지점에서 사용자 쪽으로 아주 살짝 띄움)
        Vector3 spawnPos = position;
        GameObject newBox = Instantiate(interactionBoxPrefab, spawnPos, Quaternion.identity);

        // 2. 카메라를 바라보게 설정 (기존 SceneMeshRaycaster의 기능)
        // 박스의 앞면이 카메라를 향하도록 회전시킵니다.
        Vector3 directionToCamera = centerEyeCamera.transform.position - newBox.transform.position;
        directionToCamera.y = 0; // 박스가 위아래로 기울어지지 않게 하려면 Y축 고정
        newBox.transform.rotation = Quaternion.LookRotation(-directionToCamera); 

        // 3. 텍스트 설정
        SetupBox(newBox, classId);

        // 4. 생성된 Hint Object는 5초 뒤에 자동으로 파괴되도록 설정
        Destroy(newBox, 5.0f);

        // 생성 시간 기록 (너무 많은 박스가 겹쳐 생성되는 것을 방지)
        if (lastSpawnTime.ContainsKey(classId)) lastSpawnTime[classId] = Time.time;
        else lastSpawnTime.Add(classId, Time.time);
    }

    // 함수 이름 : SetupBox()
    // 함수 기능 : CreateTemporaryBox()에서 호출됨.
    //             YOLO가 감지한 class에 따라 서로 다른 Text 내용
    //             Object Prefab의 TMP Text 내용을 변경
    // 입력 파라미터 : GameObject(대상 Prefab), int(YOLO가 감지한 사물)
    // 리턴 타입 : void
    private void SetupBox(GameObject box, int classId)
    {
        string printedLetter = classId switch {
            0 => "Prepare a wet towel?",
            1 => "Connect the hydrant hose?", 
            2 => "Use the extinguisher?",
            _ => "NONE"
        };

        Transform printedTextTr = box.transform.Find("Canvas/PrintedText");
        TextMeshProUGUI tmp = printedTextTr.GetComponent<TextMeshProUGUI>();
        tmp.text = printedLetter;
    }
}
// 최신화 260413
// 스크립트 이름 : AnchorRecord.cs
// 스크립트 기능 : Anchor 저장 스키마.
//                 Anchor 스키마(UUID + 메타데이터), FloorGroup 스키마(floor + Anchor 리스트), Wrapper로 구성.
//                 로컬 json에 저장되는 형태. 서버 DB와 포맷 통일.
// 입력 파라미터 : 없음



using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class AnchorRecord
{
    public string uuid;         // Anchor의 고유 식별 수단 UUID (Meta Cloud에는 이 UUID만 업로드됨)
    public int floor;           // Anchor가 설치된 층 (Run Time 시점에, AnchorManager.cs의 currentFloor 변수 값으로 설정됨)
    public string roomId;       // Anchor가 설치된 방 번호 (최종 ver에서는 사용하지 않았음. Unity Inspector에서 사전설정 또는 json에서 사후설정 필요)
    public int anchorNUM;       // UUID 대신 가독성있는 형태로 Anchor를 식별하기 위한, 각 층 내에서의 Anchor 식별자. 층마다 반복됨.
    public string anchorTYPE;   // Anchor의 타입 - 복도/방/계단/EV 등 화재확산 및 Toast Warning 이벤트를 위해 구분됨. Unity Inspector에서 사전설정 또는 json에서 사후설정 필요.
    public string FireDt;       // Anchor의 현재 발화 여부. 저장 단계에서 사용하지 않고, Run Time에 DB에서 Update 됨.

    
    public string lastSharedAt; // Meta Cloud 앵커 만료 관리: 마지막 ShareAsync 성공 시각 (ISO 8601 UTC)
                                // Meta Cloud는 마지막 공유로부터 30일 경과 시 앵커를 자동으로 삭제하는 정책.
                                // 이 시점으로부터 현 시점이 25일 경과 시, Meta Cloud에서의 삭제 방지를 위해 AnchorManager.cs에서 자동 갱신(ShareAsync 재호출).


    public float posX, posY, posZ;       // 위치(Position)값 -> Scene_Admin에서 Anchor 복원 및 Prefab/TMP_Text 표시에 사용됨
    public float rotX, rotY, rotZ, rotW; // 회전(Rotation) -> Scene_Admin에서 Anchor 복원에 사용됨
                                         // 위 둘은 Serialize 가능하도록 float으로 저장.

    // 편의를 위한 Getter
    public Vector3 LocalPos => new Vector3(posX, posY, posZ);
    public Quaternion LocalRot => new Quaternion(rotX, rotY, rotZ, rotW);
}


[Serializable]
public class FloorGroup // 각 floor에 대한 Anchor 리스트를 대응시키기 위한 저장 구조
{
    public int floor;
    public List<AnchorRecord> anchors = new List<AnchorRecord>();
}


[Serializable]
public class AnchorDataWrapper // floor:1, floor:2 형태로 관리하기 위한 리스트
{
    public List<FloorGroup> floorGroups = new List<FloorGroup>();
}
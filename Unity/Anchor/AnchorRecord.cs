using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class AnchorRecord
{
    public string uuid;
    public int floor;
    public string roomId;
    public int anchorNUM;
    public string anchorTYPE;
    public string FireDt;

    // Meta Cloud 앵커 만료 관리: 마지막 ShareAsync 성공 시각 (ISO 8601 UTC)
    // Meta Cloud는 마지막 공유로부터 30일 경과 시 앵커 자동 삭제.
    // AnchorManager가 25일 경과 시 자동 갱신(ShareAsync 재호출).
    public string lastSharedAt;

    // 위치 및 회전 데이터 (직렬화 가능하도록 float으로 저장)
    public float posX, posY, posZ;
    public float rotX, rotY, rotZ, rotW;

    // 편의를 위한 Getter
    public Vector3 LocalPos => new Vector3(posX, posY, posZ);
    public Quaternion LocalRot => new Quaternion(rotX, rotY, rotZ, rotW);
}

[Serializable]
public class FloorGroup
{
    public int floor;
    public List<AnchorRecord> anchors = new List<AnchorRecord>();
}

[Serializable]
public class AnchorDataWrapper
{
    // floor:1, floor:2 형태로 관리하기 위한 리스트
    public List<FloorGroup> floorGroups = new List<FloorGroup>();
}
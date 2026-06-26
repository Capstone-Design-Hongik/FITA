// 최신화 260514
// 스크립트 이름 : FireManager.cs
// 스크립트 기능 : 화재 상태 관리.
//                 서버의 fire state 목록과 로컬 activeFires를 동기화하여
//                 화재 시작(StartIgnitionByUuid) 및 진압(SyncFireState)을 처리.
// 입력 파라미터 : firePrefab, smokePrefab, spreadThreshold, burnSpeed

using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

public class FireManager : MonoBehaviour
{
    [System.Serializable]
    public class BurningState
    {
        public string uuid;
        public float burnProgress;
        public GameObject fireEffectInstance;
        public GameObject smokeEffectInstance;
        public float igniteTime;
        public AnchorRecord record;     // Host 기기: JSON 레코드 포함 / Guest 기기: null
        public bool hasSpread = false;
    }

    [Header("설정")]
    public GameObject firePrefab;
    public GameObject smokePrefab;
    public float spreadThreshold = 1.0f;
    public float burnSpeed = 0.05f;

    private List<AnchorRecord> allAnchorRecords = new List<AnchorRecord>();
    private Dictionary<string, BurningState> activeFires = new Dictionary<string, BurningState>();
    private Dictionary<(int floor, int num), AnchorRecord> anchorLookup = new Dictionary<(int floor, int num), AnchorRecord>();
    private readonly Dictionary<string, OVRSpatialAnchor> _anchorCache = new Dictionary<string, OVRSpatialAnchor>();
    private string SavePath => Path.Combine(Application.persistentDataPath, "anchors.json");

    void Start()
    {
        LoadAllRecords();
    }

    void Update()
    {
        SimulateFireSpread();
        UpdateFireVisuals();
    }

    void LoadAllRecords()
    {
        if (!File.Exists(SavePath)) return; // Guest 기기: anchors.json 없음 → UUID만으로 동작
        string json = File.ReadAllText(SavePath);

        AnchorDataWrapper wrapper = JsonUtility.FromJson<AnchorDataWrapper>(json);
        if (wrapper?.floorGroups == null) return;

        allAnchorRecords.Clear();
        anchorLookup.Clear();

        foreach (var group in wrapper.floorGroups)
        {
            foreach (var a in group.anchors)
            {
                allAnchorRecords.Add(a);
                var key = (a.floor, a.anchorNUM);
                if (!anchorLookup.ContainsKey(key))
                    anchorLookup.Add(key, a);
            }
        }
        Debug.Log($"[FireManager] {allAnchorRecords.Count} Anchors Loaded and Indexed.");
    }


    // 함수 이름 : SyncFireState
    // 함수 기능 : 서버의 fire state 목록과 로컬 activeFires를 동기화.
    //             isFloorChange=true : ExtinguishAll 후 서버 목록 전체를 진행된 상태로 복원.
    //             isFloorChange=false: 서버 목록에 없는 uuid 진압, 새 uuid만 추가.
    // 입력 파라미터 : serverUuids(List<string>), isFloorChange(bool)
    // 리턴 타입 : 없음
    public void SyncFireState(List<string> serverUuids, bool isFloorChange)
    {
        if (isFloorChange)
        {
            ExtinguishAll();
            foreach (string uuid in serverUuids)
                StartIgnitionByUuid(uuid, true);
        }
        else
        {
            // 서버 목록에 없는 앵커 진압 (소화기/소화전으로 진압된 경우)
            var toExtinguish = activeFires.Keys
                .Where(uuid => !serverUuids.Contains(uuid))
                .ToList();
            foreach (string uuid in toExtinguish)
                Extinguish(uuid);

            // 새로 확산된 앵커만 추가 (기존 uuid는 ContainsKey 체크로 무시됨)
            foreach (string uuid in serverUuids)
                StartIgnitionByUuid(uuid, false);
        }
    }


    // 함수 이름 : Extinguish
    // 함수 기능 : 단일 앵커의 화재 이펙트를 파괴하고 activeFires에서 제거.
    // 입력 파라미터 : uuid(string)
    // 리턴 타입 : 없음
    private void Extinguish(string uuid)
    {
        if (!activeFires.TryGetValue(uuid, out BurningState state)) return;
        if (state.fireEffectInstance != null)  Destroy(state.fireEffectInstance);
        if (state.smokeEffectInstance != null) Destroy(state.smokeEffectInstance);
        activeFires.Remove(uuid);
        _anchorCache.Remove(uuid);
        Debug.Log($"<color=cyan>[FIRE]</color> {uuid} 진압됨");
    }


    // 함수 이름 : ExtinguishAll
    // 함수 기능 : 모든 화재 이펙트를 파괴하고 activeFires를 전체 초기화. 층 이동 시 사용.
    // 입력 파라미터 : 없음
    // 리턴 타입 : 없음
    private void ExtinguishAll()
    {
        foreach (var kv in activeFires)
        {
            if (kv.Value.fireEffectInstance != null)  Destroy(kv.Value.fireEffectInstance);
            if (kv.Value.smokeEffectInstance != null) Destroy(kv.Value.smokeEffectInstance);
        }
        activeFires.Clear();
        _anchorCache.Clear();
        Debug.Log("[FireManager] 전체 화재 초기화.");
    }


    // 함수 이름 : StartIgnitionByUuid
    // 함수 기능 : 서버 응답의 화재 UUID를 받아 발화 시작.
    //             immediate=true : 층 진입 시 이미 진행된 화재 상태로 복원 (불이 크게 시작)
    //             immediate=false: 현재 층에서 새로 확산된 앵커 (작게 시작해서 커짐)
    //             Host 기기: allAnchorRecords에서 record 매핑. Guest 기기: record 없이 UUID만으로 발화.
    // 입력 파라미터 : uuid(string), immediate(bool)
    // 리턴 타입 : 없음
    public void StartIgnitionByUuid(string uuid, bool immediate = false)
    {
        if (activeFires.ContainsKey(uuid)) return;

        var record = allAnchorRecords.Find(r => r.uuid == uuid);
        if (record == null)
            Debug.Log($"[FireManager] {uuid} — 레코드 없음(게스트 기기). UUID만으로 발화.");

        StartCoroutine(IgniteAfterFrame(uuid, record, immediate));
    }

    // 한 프레임 대기 후 발화 — activeFires 중복 등록 방지용
    IEnumerator IgniteAfterFrame(string uuid, AnchorRecord record, bool immediate)
    {
        yield return null;
        Ignite(uuid, record, immediate);
    }

    void Ignite(string uuid, AnchorRecord record, bool immediate)
    {
        if (activeFires.ContainsKey(uuid)) return;

        activeFires.Add(uuid, new BurningState
        {
            uuid         = uuid,
            burnProgress = immediate ? spreadThreshold : 0f,
            igniteTime   = immediate ? Time.time - 30f : Time.time,
            record       = record
        });

        if (record != null)
            Debug.Log($"<color=red>[FIRE]</color> {record.floor}F #{record.anchorNUM} 점화됨 (immediate={immediate})");
        else
            Debug.Log($"<color=red>[FIRE]</color> {uuid} 점화됨 (immediate={immediate}, 레코드 없음)");
    }



    // 함수 이름 : UpdateFireVisuals
    // 함수 기능 : activeFires를 순회하며 각 UUID의 앵커를 캐시에서 조회하고 Fire/Smoke 이펙트를 생성·갱신.
    //             FindObjectsByType 매 프레임 호출 대신 _anchorCache 사용.
    //             앵커 첫 발견 시에만 AnchorUtilizer.GetAnchorByUUID()를 호출하여 캐싱.
    // 입력 파라미터 : 없음
    // 리턴 타입 : void
    void UpdateFireVisuals()
    {
        foreach (var kv in activeFires)
        {
            BurningState state = kv.Value;
            string uuid = kv.Key;

            // Fire scale은 이펙트가 이미 생성된 경우 항상 갱신
            if (state.fireEffectInstance != null)
            {
                float scale = 0.5f + (state.burnProgress * 2.5f);
                state.fireEffectInstance.transform.localScale = Vector3.one * scale;
            }

            // Fire + Smoke 모두 처리 완료된 경우 앵커 조회 불필요
            bool needSmoke = smokePrefab != null
                          && state.smokeEffectInstance == null
                          && Time.time - state.igniteTime >= 5f;
            if (state.fireEffectInstance != null && !needSmoke) continue;

            // 캐시에서 앵커 조회 → 없거나 파괴된 경우 AnchorUtilizer에서 탐색 후 캐싱
            if (!_anchorCache.TryGetValue(uuid, out OVRSpatialAnchor sa) || sa == null)
            {
                sa = AnchorUtilizer.Instance?.GetAnchorByUUID(uuid);
                if (sa == null) continue;
                _anchorCache[uuid] = sa;
            }

            if (state.fireEffectInstance == null)
            {
                state.fireEffectInstance = Instantiate(firePrefab, sa.transform);
                state.fireEffectInstance.transform.localPosition = Vector3.zero;
                float scale = 0.5f + (state.burnProgress * 2.5f);
                state.fireEffectInstance.transform.localScale = Vector3.one * scale;
            }

            if (needSmoke)
            {
                state.smokeEffectInstance = Instantiate(smokePrefab, sa.transform);
                state.smokeEffectInstance.transform.position = sa.transform.position + Vector3.up * 2.2f;
            }
        }
    }


    //======================================================================//
    //========================= 로컬 테스트용 함수 =========================//
    //======================================================================//


    // 함수 이름 : SimulateFireSpread()
    // 함수 기능 : Recursive 화재 확산 알고리즘 시뮬레이션
    //             로컬 테스트용.
    //             로컬 json에 UUID를 가지고 있는 Host 기기에서만 사용
    // 입력 파라미터 : 없음
    // 리턴 타입 : 없음
    void SimulateFireSpread()
    {
        var newIgnitions = new List<AnchorRecord>();
        var currentBurningFires = activeFires.Values.ToList();

        foreach (var fire in currentBurningFires)
        {
            if (fire.burnProgress < spreadThreshold)
            {
                fire.burnProgress += burnSpeed * Time.deltaTime;
            }
            else if (!fire.hasSpread)
            {
                // Guest 기기: record 없으면 확산 스킵
                if (fire.record != null)
                {
                    foreach (var neighbor in GetNeighbors(fire.record))
                    {
                        if (!activeFires.ContainsKey(neighbor.uuid))
                            newIgnitions.Add(neighbor);
                    }
                }
                fire.hasSpread = true;
            }
        }

        foreach (var n in newIgnitions) Ignite(n.uuid, n, false);
    }



    // 함수 이름 : GetNeighbors()
    // 함수 기능 : 로컬 테스트용.
    //             사전에 정의한 Anchor 그래프를 따라, 특정 Anchor의 Neighbor Anchor들을 정의.
    //             서버 연결 시에는 사용하지 않음.
    // 입력 파라미터 : current(AnchorRecord)
    // 리턴 타입 : List<AnchorRecord>
    List<AnchorRecord> GetNeighbors(AnchorRecord current)
    {
        var neighbors = new List<AnchorRecord>();
        int f = current.floor;
        int n = current.anchorNUM;

        void AddIfExist(int floor, int num)
        {
            if (anchorLookup.TryGetValue((floor, num), out AnchorRecord target))
                neighbors.Add(target);
        }

        if      (n == 35 || n >= 39 && n <= 52) { AddIfExist(f, n - 1); AddIfExist(f, n + 1); }
        else if (n == 36) { AddIfExist(f, 54); AddIfExist(f, 35); AddIfExist(f, 37); }
        else if (n == 37) { AddIfExist(f, 36); AddIfExist(f, 38); AddIfExist(f, 55); }
        else if (n == 38) { AddIfExist(f, 57); AddIfExist(f, 39); AddIfExist(f, 55); }
        else if (n == 54) { AddIfExist(f, 36); }
        else if (n == 55) { AddIfExist(f, 69); AddIfExist(f, 37); AddIfExist(f, 38); }
        else if (n == 53) { AddIfExist(f, 67); }
        else if (n == 67) { AddIfExist(f, 53); }
        else if (n == 69) { AddIfExist(f, 55); }

        if (n == 92) AddIfExist(f + 1, 91);

        return neighbors;
    }
}

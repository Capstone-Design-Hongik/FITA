using UnityEngine;

public class QuestPassthroughFeed : MonoBehaviour {
    Texture2D _tex;

    // Quest 3용 Frame Access API 사용 시 이 부분 교체
    public bool TryGetRGBA32(out Texture2D tex) {
#if UNITY_EDITOR
        // 에디터 테스트용 (dummy)
        if (_tex == null)
            _tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        tex = _tex;
        return true;
#else
        // Meta Quest 3에서는 Meta XR Frame Access 기능 필요
        tex = null;
        return false;
#endif
    }
}

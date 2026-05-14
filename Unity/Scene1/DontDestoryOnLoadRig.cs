using UnityEngine;

public class DontDestroyOnLoadRig : MonoBehaviour
{
    private static DontDestroyOnLoadRig _instance;

    void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Destroy(gameObject);
            return;
        }
        _instance = this;
        DontDestroyOnLoad(gameObject);
    }
}

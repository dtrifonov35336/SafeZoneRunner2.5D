using UnityEngine;

/// <summary>
/// Android-контроллер ручного жизненного цикла штатных сессий AppMetrica.
///
/// Создаётся только в Android-сборке. При уходе в фон и возврате
/// вызывает AppMetricaBootstrap.HandleApplicationPause, который с учётом
/// согласия и состояния SDK делает PauseSession()/ResumeSession().
/// В Editor не создаётся, чтобы тесты не получали фоновые события;
/// логика проверяется через AppMetricaBootstrap.HandleApplicationPause.
/// </summary>
public sealed class AppMetricaSessionController : MonoBehaviour
{
    private static AppMetricaSessionController instance;

    [RuntimeInitializeOnLoadMethod(
        RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (instance != null)
            return;

        GameObject go = new GameObject(
            "[AppMetricaSessionController]");

        DontDestroyOnLoad(go);
        instance = go.AddComponent<AppMetricaSessionController>();
#endif
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;
    }

    private void OnApplicationPause(bool paused)
    {
        AppMetricaBootstrap.HandleApplicationPause(paused);
    }

    private void OnApplicationQuit()
    {
        RunAnalyticsTracker.FinishOnQuit();
        AppMetricaBootstrap.HandleApplicationQuit();
    }

    private void OnDestroy()
    {
        if (instance == this)
            instance = null;
    }
}

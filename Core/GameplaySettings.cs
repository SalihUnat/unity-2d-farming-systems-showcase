using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;

/// <summary>
/// Runtime-readable flags for the three Gameplay toggles in the settings menu
/// (Highlight, Screen Shake, Hit Indicators).
///
/// The settings UI (<see cref="SettingToggle"/>) writes these flags and persists
/// them to PlayerPrefs; gameplay systems only READ them, so toggling a setting
/// takes effect immediately without any extra scene or component wiring.
///
/// The flags are (re)loaded from PlayerPrefs at startup so they are already
/// correct before the journal / settings menu has been opened for the first time.
/// </summary>
public static class GameplaySettings
{
    public enum DialogueSpeedType
    {
        Slow = 0,
        Normal = 1,
        Fast = 2,
        Instant = 3   // Renders in a single frame without typewriter effect
    }

    public static bool HighlightEnabled = true;
    public static bool ScreenShakeEnabled = true;
    public static bool HitIndicatorsEnabled = true;
    public static DialogueSpeedType CurrentDialogueSpeed = DialogueSpeedType.Normal;
    public static float ZoomMultiplier { get; private set; } = 1.0f;

    private const string HighlightKey = "Setting_Highlight";
    private const string ScreenShakeKey = "Setting_ScreenShake";
    private const string HitIndicatorsKey = "Setting_HitIndicators";
    private const string DialogueSpeedKey = "Setting_DialogueSpeed";
    public const string ZoomLevelKey = "Setting_Dropdown_ZoomLevel";

    private static readonly float[] ZoomMultipliers = { 1.0f, 1.25f, 1.5f };
    private static readonly Dictionary<CinemachineCamera, float> BaseCameraOrthoSizes = new Dictionary<CinemachineCamera, float>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void LoadFromPrefs()
    {
        BaseCameraOrthoSizes.Clear();
        HighlightEnabled = PlayerPrefs.GetInt(HighlightKey, 1) == 1;
        ScreenShakeEnabled = PlayerPrefs.GetInt(ScreenShakeKey, 1) == 1;
        HitIndicatorsEnabled = PlayerPrefs.GetInt(HitIndicatorsKey, 1) == 1;
        CurrentDialogueSpeed = (DialogueSpeedType)PlayerPrefs.GetInt(DialogueSpeedKey, (int)DialogueSpeedType.Normal);

        int savedZoomIdx = Mathf.Clamp(PlayerPrefs.GetInt(ZoomLevelKey, 0), 0, ZoomMultipliers.Length - 1);
        ZoomMultiplier = ZoomMultipliers[savedZoomIdx];
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void ApplyZoomAfterSceneLoad()
    {
        BaseCameraOrthoSizes.Clear();
        ApplyZoomToAllCameras();
    }

    public static void SetZoomLevelIndex(int index, float fallbackBaseSize = 8f)
    {
        int clamped = Mathf.Clamp(index, 0, ZoomMultipliers.Length - 1);
        ZoomMultiplier = ZoomMultipliers[clamped];
        PlayerPrefs.SetInt(ZoomLevelKey, clamped);
        PlayerPrefs.Save();
        ApplyZoomToAllCameras(fallbackBaseSize);
    }

    public static void ApplyZoomToAllCameras(float fallbackBaseSize = 8f)
    {
        float safeMultiplier = Mathf.Max(0.25f, ZoomMultiplier);
        CinemachineCamera[] cameras = Object.FindObjectsByType<CinemachineCamera>(FindObjectsInactive.Include);

        CinemachineCamera highestActiveCam = null;
        int highestPriority = int.MinValue;

        for (int i = 0; i < cameras.Length; i++)
        {
            CinemachineCamera cam = cameras[i];
            if (cam == null) continue;

            if (!BaseCameraOrthoSizes.TryGetValue(cam, out float baseSize))
            {
                baseSize = cam.Lens.OrthographicSize > 0.01f ? cam.Lens.OrthographicSize : fallbackBaseSize;
                BaseCameraOrthoSizes[cam] = baseSize;
            }

            float targetSize = baseSize / safeMultiplier;
            if (!Mathf.Approximately(safeMultiplier, 1f))
            {
                var lens = cam.Lens;
                lens.OrthographicSize = targetSize;
                cam.Lens = lens;
            }

            if (cam.TryGetComponent(out CinemachineConfiner2D confiner))
            {
                confiner.InvalidateBoundingShapeCache();
            }

            if (cam.gameObject.activeInHierarchy && cam.Priority >= highestPriority)
            {
                highestPriority = cam.Priority;
                highestActiveCam = cam;
            }
        }

        if (Camera.main != null && highestActiveCam != null)
        {
            Camera.main.orthographicSize = highestActiveCam.Lens.OrthographicSize;
        }
    }

    /// <summary>
    /// Returns the per-character delay in seconds for the active dialogue speed setting.
    /// </summary>
    public static float GetDialogueCharDelay()
    {
        switch (CurrentDialogueSpeed)
        {
            case DialogueSpeedType.Slow: return 0.045f;
            case DialogueSpeedType.Normal: return 0.025f;
            case DialogueSpeedType.Fast: return 0.010f;
            case DialogueSpeedType.Instant: return 0f;
            default: return 0.025f;
        }
    }

    public static void SetDialogueSpeed(int index)
    {
        CurrentDialogueSpeed = (DialogueSpeedType)Mathf.Clamp(index, 0, 3);
        PlayerPrefs.SetInt(DialogueSpeedKey, (int)CurrentDialogueSpeed);
        PlayerPrefs.Save();
    }
}
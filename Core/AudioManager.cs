using System.Collections;
using UnityEngine;

/// <summary>
/// Persistent singleton managing BGM crossfades, SFX playback, volume preferences, and streak-based pickup pitch scaling.
/// </summary>
public class AudioManager : MonoBehaviour
{
    public static AudioManager Instance { get; private set; }

    [Header("Audio Sources")]
    [SerializeField] private AudioSource bgmSource;
    [SerializeField] private AudioSource sfxSource;

    [Header("Volume Levels (0.0 - 1.0)")]
    [Range(0f, 1f)] [SerializeField] private float masterVolume = 1f;
    [Range(0f, 1f)] [SerializeField] private float musicVolume = 0.8f;
    [Range(0f, 1f)] [SerializeField] private float sfxVolume = 1f;

    [Header("Default Test Music (Optional)")]
    [SerializeField] private AudioClip defaultBgm;
    [SerializeField] private bool playOnStart = true;

    [Header("Item Pickup SFX & Pitch Settings")]
    [Tooltip("Default item pickup bubble sound.")]
    [SerializeField] private AudioClip defaultPickupSFX;

    [Tooltip("Base pitch for the first picked-up item (1.0 = original pitch).")]
    [SerializeField] private float basePickupPitch = 1.0f;

    [Tooltip("Pitch increment per consecutive item picked up.")]
    [SerializeField] private float pitchStep = 0.06f;

    [Tooltip("Maximum pitch cap for consecutive pickups.")]
    [SerializeField] private float maxPickupPitch = 1.6f;

    [Tooltip("Silence duration (seconds) before the pickup streak resets.")]
    [SerializeField] private float streakResetTimeout = 1.2f;

    [Header("Gameplay & Interaction SFX (Optional)")]
    [SerializeField] private AudioClip sleepSFX;
    [SerializeField] private AudioClip morningJingleSFX;
    [SerializeField] private AudioClip faintSFX;
    [SerializeField] private AudioClip furniturePlaceSFX;
    [SerializeField] private AudioClip furnitureRemoveSFX;
    [SerializeField] private AudioClip doorTransitionSFX;
    [SerializeField] private AudioClip footstepSFX;
    [SerializeField] private AudioClip chestOpenSFX;
    [SerializeField] private AudioClip chestCloseSFX;

    [Header("UI, Shop & Quest SFX (Optional)")]
    [SerializeField] private AudioClip uiClickSFX;
    [SerializeField] private AudioClip shopTransactionSFX;
    [SerializeField] private AudioClip questAcceptedSFX;
    [SerializeField] private AudioClip questCompletedSFX;

    [Header("Puzzle & World SFX (Optional)")]
    [SerializeField] private AudioClip iceSlideSFX;
    [SerializeField] private AudioClip iceBlockLockSFX;
    [SerializeField] private AudioClip puzzleSolvedSFX;
    [SerializeField] private AudioClip campfireIgniteSFX;
    [SerializeField] private AudioClip itemPopSFX;

    private int pickupStreak = 0;
    private float lastPickupTime = -10f;

    private const string MasterVolKey = "Setting_MasterVolume";
    private const string MusicVolKey = "Setting_MusicVolume";
    private const string SfxVolKey = "Setting_SFXVolume";

    private Coroutine bgmFadeCoroutine;

    public float MasterVolume => masterVolume;
    public float MusicVolume => musicVolume;
    public float SfxVolume => sfxVolume;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }
        else
        {
            Destroy(gameObject);
            return;
        }

        EnsureAudioSources();
        LoadVolumesFromPrefs();
    }

    private void Start()
    {
        if (playOnStart && defaultBgm != null)
        {
            PlayBGM(defaultBgm, fadeDuration: 1.5f);
        }
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void EnsureAudioSources()
    {
        if (bgmSource == null)
        {
            GameObject bgmObj = new GameObject("BGM_Source");
            bgmObj.transform.SetParent(transform);
            bgmSource = bgmObj.AddComponent<AudioSource>();
            bgmSource.loop = true;
            bgmSource.playOnAwake = false;
        }

        if (sfxSource == null)
        {
            GameObject sfxObj = new GameObject("SFX_Source");
            sfxObj.transform.SetParent(transform);
            sfxSource = sfxObj.AddComponent<AudioSource>();
            sfxSource.loop = false;
            sfxSource.playOnAwake = false;
        }
    }

    private void LoadVolumesFromPrefs()
    {
        masterVolume = PlayerPrefs.GetFloat(MasterVolKey, 1f);
        musicVolume = PlayerPrefs.GetFloat(MusicVolKey, 0.8f);
        sfxVolume = PlayerPrefs.GetFloat(SfxVolKey, 1f);
        ApplyVolumes();
    }

    public void SetMasterVolume(float value)
    {
        masterVolume = Mathf.Clamp01(value);
        PlayerPrefs.SetFloat(MasterVolKey, masterVolume);
        ApplyVolumes();
    }

    public void SetMusicVolume(float value)
    {
        musicVolume = Mathf.Clamp01(value);
        PlayerPrefs.SetFloat(MusicVolKey, musicVolume);
        ApplyVolumes();
    }

    public void SetSFXVolume(float value)
    {
        sfxVolume = Mathf.Clamp01(value);
        PlayerPrefs.SetFloat(SfxVolKey, sfxVolume);
        ApplyVolumes();
    }

    private void ApplyVolumes()
    {
        if (bgmSource != null && bgmFadeCoroutine == null)
        {
            bgmSource.volume = masterVolume * musicVolume;
        }

        if (sfxSource != null)
        {
            sfxSource.volume = masterVolume * sfxVolume;
        }
    }

    public void PlayBGM(AudioClip clip, float fadeDuration = 1f, bool loop = true)
    {
        if (clip == null || bgmSource == null) return;
        if (bgmSource.clip == clip && bgmSource.isPlaying) return;

        if (bgmFadeCoroutine != null) StopCoroutine(bgmFadeCoroutine);
        bgmFadeCoroutine = StartCoroutine(FadeToNewBgmRoutine(clip, fadeDuration, loop));
    }

    public void StopBGM(float fadeDuration = 1f)
    {
        if (bgmSource == null || !bgmSource.isPlaying) return;
        if (bgmFadeCoroutine != null) StopCoroutine(bgmFadeCoroutine);
        bgmFadeCoroutine = StartCoroutine(FadeOutBgmRoutine(fadeDuration));
    }

    private IEnumerator FadeToNewBgmRoutine(AudioClip newClip, float duration, bool loop)
    {
        float targetVol = masterVolume * musicVolume;

        if (bgmSource.isPlaying && bgmSource.volume > 0.01f)
        {
            float startVol = bgmSource.volume;
            float t = 0f;
            while (t < duration * 0.5f)
            {
                t += Time.unscaledDeltaTime;
                bgmSource.volume = Mathf.Lerp(startVol, 0f, t / (duration * 0.5f));
                yield return null;
            }
        }

        bgmSource.Stop();
        bgmSource.clip = newClip;
        bgmSource.loop = loop;
        bgmSource.Play();

        float inTimer = 0f;
        while (inTimer < duration * 0.5f)
        {
            inTimer += Time.unscaledDeltaTime;
            bgmSource.volume = Mathf.Lerp(0f, targetVol, inTimer / (duration * 0.5f));
            yield return null;
        }

        bgmSource.volume = targetVol;
        bgmFadeCoroutine = null;
    }

    private IEnumerator FadeOutBgmRoutine(float duration)
    {
        float startVol = bgmSource.volume;
        float t = 0f;
        while (t < duration)
        {
            t += Time.unscaledDeltaTime;
            bgmSource.volume = Mathf.Lerp(startVol, 0f, t / duration);
            yield return null;
        }

        bgmSource.Stop();
        bgmSource.clip = null;
        bgmSource.volume = masterVolume * musicVolume;
        bgmFadeCoroutine = null;
    }

    /// <summary>
    /// Plays a one-shot sound effect at the specified base pitch with optional random jitter.
    /// </summary>
    public void PlaySFX(AudioClip clip, float volumeScale = 1f, float pitchJitter = 0f, float pitch = 1f)
    {
        if (clip == null || sfxSource == null) return;
        float effectiveVolume = masterVolume * sfxVolume * volumeScale;

        float jitter = pitchJitter > 0f ? Random.Range(-pitchJitter, pitchJitter) : 0f;
        sfxSource.pitch = Mathf.Clamp(pitch + jitter, 0.3f, 2f);
        sfxSource.PlayOneShot(clip, effectiveVolume);
    }

    /// <summary>
    /// Plays a pickup SFX with progressively higher pitch for items collected within the streak timeout.
    /// </summary>
    public void PlayPickupSFX(AudioClip customClip = null, float volumeScale = 1f)
    {
        AudioClip clipToPlay = customClip != null ? customClip : defaultPickupSFX;
        if (clipToPlay == null || sfxSource == null) return;

        float effectiveVolume = masterVolume * sfxVolume * volumeScale;

        if (Time.time - lastPickupTime > streakResetTimeout)
        {
            pickupStreak = 0;
        }

        float currentPitch = Mathf.Min(basePickupPitch + (pickupStreak * pitchStep), maxPickupPitch);
        pickupStreak++;
        lastPickupTime = Time.time;

        sfxSource.pitch = currentPitch;
        sfxSource.PlayOneShot(clipToPlay, effectiveVolume);
    }

    public void PlaySleepSFX() => PlaySFX(sleepSFX, 0.9f, 0f);
    public void PlayMorningJingleSFX() => PlaySFX(morningJingleSFX, 0.9f, 0f);
    public void PlayFaintSFX() => PlaySFX(faintSFX, 1f, 0f);
    public void PlayFurniturePlaceSFX() => PlaySFX(furniturePlaceSFX, 0.85f, 0.06f);
    public void PlayFurnitureRemoveSFX() => PlaySFX(furnitureRemoveSFX, 0.85f, 0.06f);
    public void PlayDoorTransitionSFX() => PlaySFX(doorTransitionSFX, 0.9f, 0.04f);
    public void PlayFootstepSFX() => PlaySFX(footstepSFX, 0.45f, 0.1f);
    public void PlayChestOpenSFX() => PlaySFX(chestOpenSFX, 0.85f, 0.04f);
    public void PlayChestCloseSFX() => PlaySFX(chestCloseSFX, 0.85f, 0.04f);
    public void PlayUiClick() => PlaySFX(uiClickSFX, 0.8f, 0.03f);
    public void PlayShopTransaction() => PlaySFX(shopTransactionSFX, 0.9f, 0.04f);
    public void PlayQuestAccepted() => PlaySFX(questAcceptedSFX, 0.95f, 0f);
    public void PlayQuestCompleted() => PlaySFX(questCompletedSFX, 1f, 0f);
    public void PlayIceSlide() => PlaySFX(iceSlideSFX, 0.85f, 0.05f);
    public void PlayIceBlockLock() => PlaySFX(iceBlockLockSFX, 0.9f, 0.03f);
    public void PlayPuzzleSolved() => PlaySFX(puzzleSolvedSFX, 1f, 0f);
    public void PlayCampfireIgnite() => PlaySFX(campfireIgniteSFX, 0.95f, 0.04f);
    public void PlayChestOpen() => PlayChestOpenSFX();
    public void PlayItemPop() => PlaySFX(itemPopSFX, 0.85f, 0.08f);
}
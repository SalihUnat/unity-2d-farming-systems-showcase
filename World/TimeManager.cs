using System;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public enum SeasonType
{
    Spring = 0,
    Summer = 1,
    Autumn = 2,
    Winter = 3
}

/// <summary>
/// Drives the in-game clock, calendar progression (days, months, seasons), and pass-out time triggers.
/// </summary>
public class TimeManager : MonoBehaviour
{
    public static TimeManager Instance { get; private set; }

    public static event Action OnMinuteChanged;
    public static event Action OnHourChanged;
    public static event Action OnDayChanged;
    public static event Action<SeasonType, SeasonType> OnSeasonChanged;
    public static event Action OnPassOutTimeReached;

    [Header("Time Settings")]
    [Tooltip("Real-world seconds per in-game minute.")]
    [SerializeField] private float realSecondsPerGameMinute = 1f;

    [Header("UI References (Legacy HUD - Optional)")]
    [SerializeField] private Image dialImage;
    [SerializeField] private TextMeshProUGUI timeText;
    [SerializeField] private TextMeshProUGUI dateText;

    [Header("UI Time Sprites")]
    [SerializeField] private Sprite morningSprite;
    [SerializeField] private Sprite afternoonSprite;
    [SerializeField] private Sprite eveningSprite;
    [SerializeField] private Sprite nightSprite;
    [SerializeField] private Sprite midnightSprite;

    public int Minute { get; private set; } = 0;
    public int Hour { get; private set; } = 6;
    public int Day { get; private set; } = 1;
    public int Month { get; private set; } = 1;
    public int TotalDays { get; private set; } = 1;

    private static readonly string[] DayKeys = { "day.monday", "day.tuesday", "day.wednesday", "day.thursday", "day.friday", "day.saturday", "day.sunday" };

    public string CurrentDayName
    {
        get
        {
            int dayNameIndex = ((TotalDays - 1) % _dayNames.Length + _dayNames.Length) % _dayNames.Length;
            if (LocalizationManager.Instance != null && dayNameIndex >= 0 && dayNameIndex < DayKeys.Length)
            {
                return LocalizationManager.Get(DayKeys[dayNameIndex], _dayNames[dayNameIndex]);
            }
            return _dayNames[dayNameIndex];
        }
    }

    public SeasonType CurrentSeason => (SeasonType)((Month - 1) % 4);
    public int CurrentYear => ((Month - 1) / 4) + 1;
    public bool IsTimeStopped => isTimeStopped;

    private float timer;
    private bool isTimeStopped = false;
    private Sprite _lastAppliedSprite;
    private SeasonType _lastSeason = SeasonType.Spring;
    private readonly string[] _dayNames = { "MON", "TUE", "WED", "THU", "FRI", "SAT", "SUN" };

    private const int MaxCatchUpMinutes = 120;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            if (Time.timeScale <= 0f) Time.timeScale = 1f;
        }
        else Destroy(gameObject);
    }

    private void Start()
    {
        _lastSeason = CurrentSeason;
        UpdateAllUI();
    }

    private void Update()
    {
        bool buildModeActive = InteriorBuildController.Instance != null && InteriorBuildController.Instance.IsBuildModeActive;
        if (isTimeStopped || buildModeActive || realSecondsPerGameMinute <= 0f)
        {
            if (buildModeActive) timer = 0f;
            return;
        }

        timer += Time.deltaTime;
        int minutesAdvanced = 0;

        while (timer >= realSecondsPerGameMinute && minutesAdvanced < MaxCatchUpMinutes)
        {
            timer -= realSecondsPerGameMinute;
            minutesAdvanced++;
            AdvanceMinute();
            if (isTimeStopped) break;
        }

        if (minutesAdvanced >= MaxCatchUpMinutes || isTimeStopped)
        {
            timer = 0f;
        }
    }

    /// <summary>
    /// Advances time by one minute and triggers pass-out at 02:00.
    /// </summary>
    private void AdvanceMinute()
    {
        Minute++;

        // Roll over before invoking events so listeners never observe Minute == 60.
        if (Minute >= 60)
        {
            Minute = 0;
            Hour++;

            if (Hour >= 24)
            {
                Hour = 0;
            }

            if (Hour == 2)
            {
                isTimeStopped = true;
                OnMinuteChanged?.Invoke();
                OnHourChanged?.Invoke();
                UpdateTimeUI();
                Debug.LogWarning("[TimeManager] Saat 02:00 oldu! Oyuncu yorgunluktan bayılıyor...");
                OnPassOutTimeReached?.Invoke();
                return;
            }

            OnHourChanged?.Invoke();
        }

        OnMinuteChanged?.Invoke();
        UpdateTimeUI();
    }

    /// <summary>
    /// Returns normalized active-day progress (0.0 - 1.0) between 06:00 and 02:00.
    /// </summary>
    public float GetNormalizedTime()
    {
        // Map post-midnight hours (00:00-02:00) to 24..26 so the 20-hour day remains continuous.
        int effectiveHour = (Hour < 6) ? Hour + 24 : Hour;
        float currentMinutes = (effectiveHour - 6) * 60f + Minute;
        float totalActiveMinutes = 20f * 60f;

        return Mathf.Clamp01(currentMinutes / totalActiveMinutes);
    }

    public void ChangeToNextDay()
    {
        Day++;
        TotalDays++;

        if (Day > 30)
        {
            Day = 1;
            Month++;

            SeasonType newSeason = CurrentSeason;
            if (newSeason != _lastSeason)
            {
                OnSeasonChanged?.Invoke(_lastSeason, newSeason);
                _lastSeason = newSeason;
            }
        }

        Hour = 6;
        Minute = 0;
        isTimeStopped = false;
        timer = 0f;

        OnDayChanged?.Invoke();
        UpdateAllUI();
    }

    private void UpdateAllUI()
    {
        UpdateTimeUI();
        UpdateDateUI();
    }

    private void UpdateTimeUI()
    {
        if (timeText != null)
        {
            timeText.text = $"{Hour:D2}:{Minute:D2}";
        }

        if (dialImage != null)
        {
            Sprite newSprite = GetTimeSprite(Hour);
            if (newSprite != null && newSprite != _lastAppliedSprite)
            {
                dialImage.sprite = newSprite;
                _lastAppliedSprite = newSprite;
            }
        }
    }

    private void UpdateDateUI()
    {
        if (dateText != null)
        {
            string dayStr = (LocalizationManager.Instance != null)
                ? LocalizationManager.Get("hud.day", Day)
                : $"DAY {Day}";
            dateText.text = $"{CurrentDayName} {dayStr}";
        }
    }

    private Sprite GetTimeSprite(int currentHour)
    {
        if (currentHour >= 6 && currentHour < 10) return morningSprite;
        if (currentHour >= 10 && currentHour < 14) return afternoonSprite;
        if (currentHour >= 14 && currentHour < 18) return eveningSprite;
        if (currentHour >= 18 && currentHour < 22) return nightSprite;
        return midnightSprite;
    }

    public void LoadTimeFromSaveData(SaveData saveData)
    {
        if (saveData == null) return;

        Day = Mathf.Clamp(saveData.day, 1, 30);
        Month = Mathf.Max(1, saveData.month);
        TotalDays = Mathf.Max(1, saveData.totalDays);
        Hour = Mathf.Clamp(saveData.hour, 0, 23);
        Minute = Mathf.Clamp(saveData.minute, 0, 59);

        // Loading a save should always resume normal clock flow (unless literally at pass-out hour >= 24),
        // preventing UI pause states from freezing time on load.
        isTimeStopped = saveData.hour >= 24;

        _lastSeason = CurrentSeason;
        UpdateAllUI();
    }

    public void SetTimePause(bool isPaused)
    {
        isTimeStopped = isPaused;
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        OnMinuteChanged = null;
        OnHourChanged = null;
        OnDayChanged = null;
        OnSeasonChanged = null;
        OnPassOutTimeReached = null;
        Instance = null;
    }
}
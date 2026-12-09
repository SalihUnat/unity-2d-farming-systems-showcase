using System;
using UnityEngine;
using UnityEngine.Tilemaps;

public enum WeatherType
{
    Sunny,
    Cloudy,
    Rain,
    Storm,
    Snow,
    Fog,
    Windy
}

/// <summary>
/// Manages daily weather rolls, forecasts, persistence, and automatic farmland watering during rain or storms.
/// </summary>
public class WeatherManager : MonoBehaviour
{
    public static WeatherManager Instance { get; private set; }

    public static event Action<WeatherType> OnWeatherChanged;

    [Header("Current State")]
    [SerializeField] private WeatherType currentWeather = WeatherType.Sunny;
    [SerializeField] private WeatherType tomorrowWeather = WeatherType.Sunny;

    [Header("Farmland Auto-Watering")]
    [SerializeField] private Tilemap soilTilemap;
    [SerializeField] private Tilemap wetTilemap;
    [SerializeField] private TileBase wetSoilTile;

    private bool hasRolledTomorrow = false;

    public WeatherType CurrentWeather => currentWeather;
    public WeatherType TomorrowWeather => tomorrowWeather;

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else Destroy(gameObject);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void OnEnable()
    {
        TimeManager.OnDayChanged += RollDailyWeather;
    }

    private void OnDisable()
    {
        TimeManager.OnDayChanged -= RollDailyWeather;
    }

    private void Start()
    {
        if (!hasRolledTomorrow)
        {
            tomorrowWeather = PickWeatherForSeason(TimeManager.Instance != null ? TimeManager.Instance.CurrentSeason : SeasonType.Spring);
            hasRolledTomorrow = true;
        }
        SetWeather(currentWeather);
    }

    public void RollDailyWeather()
    {
        SeasonType season = TimeManager.Instance != null ? TimeManager.Instance.CurrentSeason : SeasonType.Spring;
        WeatherType todayWeather = hasRolledTomorrow ? tomorrowWeather : PickWeatherForSeason(season);
        tomorrowWeather = PickWeatherForSeason(season);
        hasRolledTomorrow = true;

        SetWeather(todayWeather);
    }

    private WeatherType PickWeatherForSeason(SeasonType season)
    {
        int roll = UnityEngine.Random.Range(0, 100);
        WeatherType nextWeather = WeatherType.Sunny;

        switch (season)
        {
            case SeasonType.Spring:
                if (roll < 55) nextWeather = WeatherType.Sunny;
                else if (roll < 75) nextWeather = WeatherType.Rain;
                else if (roll < 85) nextWeather = WeatherType.Cloudy;
                else if (roll < 95) nextWeather = WeatherType.Windy;
                else nextWeather = WeatherType.Storm;
                break;

            case SeasonType.Summer:
                if (roll < 70) nextWeather = WeatherType.Sunny;
                else if (roll < 85) nextWeather = WeatherType.Cloudy;
                else if (roll < 95) nextWeather = WeatherType.Windy;
                else nextWeather = WeatherType.Storm;
                break;

            case SeasonType.Autumn:
                if (roll < 40) nextWeather = WeatherType.Sunny;
                else if (roll < 60) nextWeather = WeatherType.Cloudy;
                else if (roll < 80) nextWeather = WeatherType.Rain;
                else if (roll < 90) nextWeather = WeatherType.Windy;
                else nextWeather = WeatherType.Fog;
                break;

            case SeasonType.Winter:
                if (roll < 45) nextWeather = WeatherType.Snow;
                else if (roll < 70) nextWeather = WeatherType.Cloudy;
                else if (roll < 85) nextWeather = WeatherType.Fog;
                else nextWeather = WeatherType.Windy;
                break;
        }

        return nextWeather;
    }

    public void SetWeather(WeatherType newWeather, bool applyFarmlandWatering = true)
    {
        currentWeather = newWeather;
        OnWeatherChanged?.Invoke(currentWeather);

        if (applyFarmlandWatering && (currentWeather == WeatherType.Rain || currentWeather == WeatherType.Storm))
        {
            WaterAllFarmland();
        }
    }

    public void SaveTo(SaveData saveData)
    {
        if (saveData == null) return;
        saveData.currentWeather = (int)currentWeather;
        saveData.tomorrowWeather = (int)tomorrowWeather;
    }

    public void LoadFrom(SaveData saveData)
    {
        if (saveData == null) return;

        if (saveData.saveVersion >= 5)
        {
            int maxIndex = Enum.GetValues(typeof(WeatherType)).Length - 1;
            WeatherType loadedToday = (WeatherType)Mathf.Clamp(saveData.currentWeather, 0, maxIndex);
            WeatherType loadedTomorrow = (WeatherType)Mathf.Clamp(saveData.tomorrowWeather, 0, maxIndex);
            tomorrowWeather = loadedTomorrow;
            hasRolledTomorrow = true;

            // SaveData v5 compatibility: farmland watering is restored by CropManager, so skip re-watering here.
            SetWeather(loadedToday, applyFarmlandWatering: false);
        }
        else
        {
            SetWeather(currentWeather, applyFarmlandWatering: false);
        }
    }

    private void WaterAllFarmland()
    {
        if (soilTilemap == null || wetTilemap == null || wetSoilTile == null) return;

        foreach (Vector3Int pos in soilTilemap.cellBounds.allPositionsWithin)
        {
            if (soilTilemap.HasTile(pos))
            {
                wetTilemap.SetTile(pos, wetSoilTile);
            }
        }
    }
}
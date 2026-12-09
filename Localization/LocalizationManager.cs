using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Central dynamic localization manager (TR/EN) bootstrapped before scene load.
/// Updates UI text components at runtime without requiring scene-level manager objects.
/// </summary>
public class LocalizationManager : MonoBehaviour
{
    public static LocalizationManager Instance { get; private set; }

    public static event Action<string> OnLanguageChanged;

    public const string LanguagePrefKey = "GameLanguage";
    public const string DefaultLanguage = "tr";
    public const string FallbackLanguage = "en";

    public static readonly string[] SupportedLanguages = { "tr", "en" };

    [SerializeField] private string currentLanguage = DefaultLanguage;
    public string ActiveLanguage => currentLanguage;

    public static string CurrentLanguage => Instance != null ? Instance.currentLanguage : DefaultLanguage;

    private readonly Dictionary<string, string> currentDictionary = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> fallbackDictionary = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    private bool isInitialized = false;

    // Bidirectional lookup mapping static scene/prefab text to localization keys; uses indexer assignment to avoid duplicate-key exceptions.
    private static readonly Dictionary<string, string> StaticToKeyMap = BuildStaticToKeyMap();

    private static Dictionary<string, string> BuildStaticToKeyMap()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void Add(string text, string key)
        {
            if (!string.IsNullOrEmpty(text) && !string.IsNullOrEmpty(key))
            {
                map[text] = key;
            }
        }

        Add("OYNA", "menu.play");
        Add("PLAY", "menu.play");
        Add("ÇIKIŞ", "menu.quit");
        Add("QUIT", "menu.quit");
        Add("GERİ", "common.back");
        Add("BACK", "common.back");
        Add("KAYDET", "common.save");
        Add("SAVE", "common.save");
        Add("YÜKLE", "common.load");
        Add("LOAD", "common.load");
        Add("SİL", "common.delete");
        Add("DELETE", "common.delete");
        Add("KAPAT", "common.close");
        Add("CLOSE", "common.close");
        Add("ONAYLA", "common.confirm");
        Add("CONFIRM", "common.confirm");
        Add("İPTAL", "common.cancel");
        Add("CANCEL", "common.cancel");
        Add("DEVAM ET", "common.continue");
        Add("CONTINUE", "common.continue");
        Add("UYGULA", "common.apply");
        Add("APPLY", "common.apply");
        Add("VARSAYILAN", "common.reset_default");
        Add("DEFAULT", "common.reset_default");
        Add("EVET", "common.yes");
        Add("YES", "common.yes");
        Add("HAYIR", "common.no");
        Add("NO", "common.no");
        Add("TAMAM", "common.ok");
        Add("OK", "common.ok");

        Add("MAĞAZA", "shop.tab_store");
        Add("DÜKKAN", "shop.tab_store");
        Add("STORE", "shop.tab_store");
        Add("SHOP", "shop.tab_store");
        Add("ÇANTA", "shop.tab_backpack");
        Add("BACKPACK", "shop.tab_backpack");
        Add("SATIN AL", "shop.action_buy_1");
        Add("BUY", "shop.action_buy_1");
        Add("1 AL", "shop.action_buy_1");
        Add("BUY 1", "shop.action_buy_1");
        Add("10 AL", "shop.action_buy_10");
        Add("BUY 10", "shop.action_buy_10");
        Add("BUY X10", "shop.action_buy_10");
        Add("TÜMÜ AL", "shop.action_buy_all");
        Add("TÜMÜNÜ AL", "shop.action_buy_all");
        Add("BUY ALL", "shop.action_buy_all");
        Add("1 SAT", "shop.action_sell_1");
        Add("SELL 1", "shop.action_sell_1");
        Add("10 SAT", "shop.action_sell_10");
        Add("SELL 10", "shop.action_sell_10");
        Add("TÜMÜ SAT", "shop.action_sell_all");
        Add("SELL ALL", "shop.action_sell_all");
        Add("TÜKENDİ", "shop.sold_out");
        Add("OUT OF STOCK", "shop.sold_out");
        Add("HOŞ GELDİN! NE ALMAK İSTERSİN?", "shop.greeting_default");
        Add("WELCOME! WHAT WOULD YOU LIKE TO BUY?", "shop.greeting_default");

        Add("SANDIK", "storage.title");
        Add("CHEST", "storage.title");
        Add("SANDIK İÇERİĞİ", "storage.chest_section");
        Add("CHEST CONTENTS", "storage.chest_section");
        Add("ENVANTER & HIZLI BAR", "storage.player_section");
        Add("INVENTORY & HOTBAR", "storage.player_section");

        Add("DÜZENLEME MODU", "build.mode_title");
        Add("BUILD MODE", "build.mode_title");
        Add("[B] DÜZENLEME MODU", "build.hud_toggle_prompt");
        Add("[B] BUILD MODE", "build.hud_toggle_prompt");

        Add("AYARLAR", "settings.menu_title");
        Add("SETTINGS", "settings.menu_title");
        Add("GÖRÜNTÜ", "settings.tab_video");
        Add("VIDEO", "settings.tab_video");
        Add("DISPLAY", "settings.tab_video");
        Add("SES", "settings.tab_audio");
        Add("AUDIO", "settings.tab_audio");
        Add("OYNANIŞ", "settings.tab_gameplay");
        Add("GAMEPLAY", "settings.tab_gameplay");
        Add("KONTROLLER", "settings.tab_controls");
        Add("CONTROLS", "settings.tab_controls");
        Add("KONTROLLER - HAREKET", "ui.static.controls_movement");
        Add("CONTROLS - MOVEMENT", "ui.static.controls_movement");
        Add("KONTROLLER - AKSİYONLAR", "ui.static.controls_actions");
        Add("CONTROLS - ACTIONS", "ui.static.controls_actions");
        Add("DİL", "settings.language");
        Add("DİL :", "settings.language");
        Add("LANGUAGE", "settings.language");
        Add("LANGUAGE :", "settings.language");
        Add("GÖRÜNTÜ MODU :", "settings.display_mode");
        Add("DISPLAY MODE :", "settings.display_mode");
        Add("ÇÖZÜNÜRLÜK :", "settings.resolution");
        Add("RESOLUTION :", "settings.resolution");
        Add("KAMERA YAKINLIĞI :", "settings.zoom_level");
        Add("ZOOM LEVEL  :", "settings.zoom_level");
        Add("ZOOM LEVEL :", "settings.zoom_level");
        Add("ARAYÜZ ÖLÇEĞİ :", "settings.ui_scale");
        Add("UI SCALE :", "settings.ui_scale");
        Add("DİYALOG HIZI", "settings.dialogue_speed");
        Add("DIALOGUE SPEED", "settings.dialogue_speed");
        Add("DİKEY EŞİTLEME :", "settings.vsync");
        Add("DİKEY EŞİTLEME : ", "settings.vsync");
        Add("V-SYNC : ", "settings.vsync");
        Add("V-SYNC :", "settings.vsync");
        Add("FPS SINIRI :", "settings.fps_limit");
        Add("FPS LIMIT :", "settings.fps_limit");
        Add("VURGULAMA", "ui.static.highlight");
        Add("HIGHLIGHT", "ui.static.highlight");
        Add("EKRAN SALLANTISI", "ui.static.screen_shake");
        Add("SCREEN SHAKE", "ui.static.screen_shake");
        Add("PİKSEL HASSASİYETİ : ", "ui.static.pixel_perfect");
        Add("PIXEL PERFECT : ", "ui.static.pixel_perfect");
        Add("VURUŞ GÖSTERGELERİ", "ui.static.hit_indicators");
        Add("HIT INDICATORS", "ui.static.hit_indicators");
        Add("HIT IND\u0131CATORS", "ui.static.hit_indicators");
        Add("GENEL SES", "ui.static.general_volume");
        Add("GENERAL VOLUME", "ui.static.general_volume");
        Add("MÜZİK SESİ", "ui.static.music_volume");
        Add("MUSIC VOLUME", "ui.static.music_volume");
        Add("EFEKT SESİ", "ui.static.effects_volume");
        Add("EFFECTS VOLUME", "ui.static.effects_volume");

        Add("OYUN SÜRÜMÜ", "system.game_version");
        Add("GAME VERSION", "system.game_version");
        Add("SAAT :", "system.time_label");
        Add("TIME :", "system.time_label");
        Add("TARİH :", "system.date_label");
        Add("DATE :", "system.date_label");
        Add("ALTIN :", "system.gold_label");
        Add("GOLD :", "system.gold_label");
        Add("SON KAYIT :", "system.last_saved_label");
        Add("LAST SAVED :", "system.last_saved_label");
        Add("TAM EKRAN", "ui.static.fullscreen");
        Add("FULLSCREEN", "ui.static.fullscreen");
        Add("ÇERÇEVESİZ PENCERE", "ui.static.borderless_windowed");
        Add("BORDERLESS WINDOWED", "ui.static.borderless_windowed");
        Add("PENCERELİ", "ui.static.windowed");
        Add("WINDOWED", "ui.static.windowed");
        Add("AÇIK", "ui.static.on");
        Add("ON", "ui.static.on");
        Add("KAPALI", "ui.static.off");
        Add("OFF", "ui.static.off");
        Add("OYUNU KAYDET", "ui.static.save_game");
        Add("SAVE GAME", "ui.static.save_game");
        Add("OYUNU YÜKLE", "ui.static.load_game");
        Add("LOAD GAME", "ui.static.load_game");
        Add("ANA MENÜYE DÖN", "ui.static.quit_to_title");
        Add("QUIT TO TITLE", "ui.static.quit_to_title");
        Add("OYUNDAN ÇIK", "ui.static.quit_to_desktop");
        Add("QUIT TO DESKTOP", "ui.static.quit_to_desktop");
        Add("GÖREVLER", "ui.static.quests");
        Add("QUESTS", "ui.static.quests");
        Add("GÖREV ADI", "ui.static.quest_name");
        Add("QUEST NAME", "ui.static.quest_name");
        Add("GÖREV VEREN", "ui.static.quest_giver");
        Add("QUEST GIVER", "ui.static.quest_giver");
        Add("AÇIKLAMA", "ui.static.description");
        Add("DESCRIPTION", "ui.static.description");
        Add("SİSTEM MENÜSÜ", "ui.static.system_menu");
        Add("SYSTEM MENU", "ui.static.system_menu");
        Add("SİSTEM İŞLEMLERİ", "ui.static.system_actions");
        Add("SYSTEM ACTIONS", "ui.static.system_actions");
        Add("AKTİF KAYIT BİLGİSİ", "ui.static.active_save_info");
        Add("ACTIVE SAVE INFO", "ui.static.active_save_info");
        Add("GEÇERLİ OTURUM", "ui.static.current_session");
        Add("CURRENT SESSION", "ui.static.current_session");
        Add("<- GERİ", "ui.static.back_arrow");
        Add("<- BACK", "ui.static.back_arrow");
        Add("UYARI !", "common.warning");
        Add("WARNING !", "common.warning");
        Add("EMİN MİSİN?", "ui.static.are_you_sure");
        Add("ARE YOU SURE?", "ui.static.are_you_sure");
        Add("DAY 1", "hud.day_1");
        Add("GÜN 1", "hud.day_1");
        Add("YUKARI", "ui.static.up");
        Add("UP", "ui.static.up");
        Add("AŞAĞI", "ui.static.down");
        Add("DOWN", "ui.static.down");
        Add("SOL", "ui.static.left");
        Add("LEFT", "ui.static.left");
        Add("SAĞ", "ui.static.right");
        Add("RIGHT", "ui.static.right");

        return map;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void AutoInitialize()
    {
        if (Instance != null) return;

        GameObject go = new GameObject("[LocalizationManager]");
        DontDestroyOnLoad(go);
        Instance = go.AddComponent<LocalizationManager>();
        Instance.Initialize();
    }

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);
            Initialize();
        }
        else if (Instance != this)
        {
            Destroy(gameObject);
        }
    }

    private void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        TranslateSceneStaticTexts();
    }

    private void Initialize()
    {
        if (isInitialized) return;
        isInitialized = true;

        string savedLang = PlayerPrefs.GetString(LanguagePrefKey, string.Empty);
        if (string.IsNullOrEmpty(savedLang))
        {
            savedLang = (Application.systemLanguage == SystemLanguage.Turkish) ? "tr" : "en";
            PlayerPrefs.SetString(LanguagePrefKey, savedLang);
            PlayerPrefs.Save();
        }

        SetLanguageInternal(savedLang, suppressEvent: false);
    }

    /// <summary>
    /// Switches the active language ("tr" or "en"), reloads dictionaries, persists the choice, and refreshes scene texts.
    /// </summary>
    public static void SetLanguage(string langCode)
    {
        if (Instance == null)
        {
            AutoInitialize();
        }

        Instance.SetLanguageInternal(langCode, suppressEvent: false);
    }

    /// <summary>
    /// Toggles the active language between Turkish ("tr") and English ("en").
    /// </summary>
    public static void ToggleLanguage()
    {
        string next = (CurrentLanguage == "tr") ? "en" : "tr";
        SetLanguage(next);
    }

    private void SetLanguageInternal(string langCode, bool suppressEvent)
    {
        if (string.IsNullOrEmpty(langCode)) langCode = DefaultLanguage;
        langCode = langCode.ToLowerInvariant().Trim();

        if (langCode != "tr" && langCode != "en")
        {
            langCode = DefaultLanguage;
        }

        currentLanguage = langCode;
        PlayerPrefs.SetString(LanguagePrefKey, currentLanguage);
        PlayerPrefs.Save();

        LoadDictionary(currentLanguage, currentDictionary);

        string fallbackLang = (currentLanguage == "tr") ? "en" : "tr";
        LoadDictionary(fallbackLang, fallbackDictionary);

        if (!suppressEvent)
        {
            OnLanguageChanged?.Invoke(currentLanguage);
        }

        TranslateSceneStaticTexts();
    }

    private void LoadDictionary(string langCode, Dictionary<string, string> targetDict)
    {
        targetDict.Clear();

        TextAsset textAsset = Resources.Load<TextAsset>($"Localization/{langCode}");
        if (textAsset == null)
        {
            Debug.LogWarning($"[LocalizationManager] 'Resources/Localization/{langCode}.json' dosyası bulunamadı!");
            return;
        }

        ParseJsonToDictionary(textAsset.text, targetDict);
    }

    private void ParseJsonToDictionary(string json, Dictionary<string, string> dict)
    {
        if (string.IsNullOrEmpty(json)) return;

        var matches = Regex.Matches(json, "\"([^\"]+)\"\\s*:\\s*\"((?:\\\\\"|[^\"])*)\"");
        foreach (Match m in matches)
        {
            if (m.Groups.Count >= 3)
            {
                string key = m.Groups[1].Value.Trim();
                string val = Regex.Unescape(m.Groups[2].Value);
                dict[key] = val;
            }
        }
    }

    /// <summary>
    /// Returns the localized string for the given key, falling back to the secondary language or the key itself.
    /// </summary>
    public static string Get(string key, params object[] args)
    {
        if (string.IsNullOrEmpty(key)) return string.Empty;

        if (Instance == null)
        {
            AutoInitialize();
        }

        string result = null;
        if (Instance.currentDictionary.TryGetValue(key, out string found))
        {
            result = found;
        }
        else if (Instance.fallbackDictionary.TryGetValue(key, out string fallbackFound))
        {
            result = fallbackFound;
        }
        else
        {
            result = key;
        }

        if (args != null && args.Length > 0)
        {
            try
            {
                result = string.Format(CultureInfo.InvariantCulture, result, args);
            }
            catch (FormatException ex)
            {
                Debug.LogWarning($"[LocalizationManager] string.Format hatası (Key: '{key}'): {ex.Message}");
            }
        }

        return result;
    }

    /// <summary>
    /// Returns the localized display name for an item ID, with optional fallback.
    /// </summary>
    public static string GetItemName(string itemId, string fallback = null)
    {
        if (string.IsNullOrEmpty(itemId)) return fallback ?? string.Empty;

        string key = $"item.{itemId}.name";
        if (HasKey(key)) return Get(key);

        if (!string.IsNullOrEmpty(fallback))
        {
            string fallbackKey = $"item.{fallback}.name";
            if (HasKey(fallbackKey)) return Get(fallbackKey);
            return fallback;
        }

        return itemId;
    }

    /// <summary>
    /// Returns the localized description for an item ID, with optional fallback.
    /// </summary>
    public static string GetItemDescription(string itemId, string fallback = null)
    {
        if (string.IsNullOrEmpty(itemId)) return fallback ?? string.Empty;

        string key = $"item.{itemId}.desc";
        if (HasKey(key)) return Get(key);

        if (!string.IsNullOrEmpty(fallback))
        {
            string fallbackKey = $"item.{fallback}.desc";
            if (HasKey(fallbackKey)) return Get(fallbackKey);
            return fallback;
        }

        return string.Empty;
    }

    public static bool HasKey(string key)
    {
        if (Instance == null || string.IsNullOrEmpty(key)) return false;
        return Instance.currentDictionary.ContainsKey(key) || Instance.fallbackDictionary.ContainsKey(key);
    }

    /// <summary>
    /// Scans active and inactive scene TMP_Text components and translates known static labels.
    /// </summary>
    public static void TranslateSceneStaticTexts()
    {
        LocalizedText[] allLoc = FindObjectsByType<LocalizedText>(FindObjectsInactive.Include);
        if (allLoc != null)
        {
            foreach (var loc in allLoc)
            {
                if (loc != null) loc.UpdateText();
            }
        }

        TMP_Text[] allTexts = FindObjectsByType<TMP_Text>(FindObjectsInactive.Include);
        if (allTexts == null || allTexts.Length == 0) return;

        foreach (var tmp in allTexts)
        {
            if (tmp == null) continue;

            if (tmp.GetComponent<LocalizedText>() != null) continue;

            // Skip TMP_Dropdown caption and item template texts to preserve dynamic options.
            TMP_Dropdown parentDropdown = tmp.GetComponentInParent<TMP_Dropdown>(true);
            if (parentDropdown != null && (parentDropdown.captionText == tmp || parentDropdown.itemText == tmp))
                continue;

            string currentText = tmp.text != null ? tmp.text.Trim() : string.Empty;
            if (string.IsNullOrEmpty(currentText)) continue;

            if (TryResolveStaticKey(currentText, out string key, out bool hadColon))
            {
                string translated = Get(key);
                if (hadColon && !translated.EndsWith(":") && !translated.EndsWith(": "))
                {
                    translated += " :";
                }
                tmp.text = translated;
            }
        }
    }

    private static bool TryResolveStaticKey(string text, out string key, out bool hadColon)
    {
        key = null;
        hadColon = false;
        if (string.IsNullOrEmpty(text)) return false;

        if (StaticToKeyMap.TryGetValue(text, out key)) return true;

        string upper = text.ToUpperInvariant();
        if (StaticToKeyMap.TryGetValue(upper, out key)) return true;

        string trimmedColon = Regex.Replace(text, @"\s*:\s*$", "").Trim();
        if (trimmedColon != text)
        {
            hadColon = true;
            if (StaticToKeyMap.TryGetValue(trimmedColon, out key)) return true;
            if (StaticToKeyMap.TryGetValue(trimmedColon.ToUpperInvariant(), out key)) return true;
        }

        return false;
    }
}

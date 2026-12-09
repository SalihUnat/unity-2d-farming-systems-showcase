using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using TMPro;

/// <summary>
/// Coordinates the Settings menu panel, managing staged Apply/Default actions, V-Sync/FPS limits, and confirmation modals.
/// </summary>
public class SettingsMenuManager : MonoBehaviour, IUIWindow
{
    [Header("Main Menu Buttons")]
    [SerializeField] private Button applyButton;
    [SerializeField] private Button defaultButton;

    [Header("Default Confirmation Modal")]
    [SerializeField] private GameObject confirmDefaultModal;
    [SerializeField] private Button confirmYesButton;
    [SerializeField] private Button confirmNoButton;

    [Header("V-Sync & FPS Limit")]
    [SerializeField] private Toggle vSyncToggle;
    [SerializeField] private Toggle fpsLimitToggle;
    [SerializeField] private TMP_InputField fpsInputField;
    [SerializeField] private int defaultFPS = 60;

    private SettingToggle[] toggles;
    private SettingDropdown[] dropdowns;
    private SettingSlider[] sliders;

    private const string FPS_LIMIT_ENABLED_KEY = "Setting_FPSLimit_Enabled";
    private const string FPS_KEY = "Setting_FPSLimit_Value";

    private void Awake()
    {
        toggles = GetComponentsInChildren<SettingToggle>(true);
        dropdowns = GetComponentsInChildren<SettingDropdown>(true);
        sliders = GetComponentsInChildren<SettingSlider>(true);

        if (applyButton != null) applyButton.onClick.AddListener(ApplyAllSettings);
        if (defaultButton != null) defaultButton.onClick.AddListener(OnDefaultClicked);
        if (confirmYesButton != null) confirmYesButton.onClick.AddListener(ConfirmResetDefaults);
        if (confirmNoButton != null) confirmNoButton.onClick.AddListener(CloseDefaultConfirmation);

        if (vSyncToggle != null)
            vSyncToggle.onValueChanged.AddListener(OnVSyncChanged);
        if (fpsLimitToggle != null)
            fpsLimitToggle.onValueChanged.AddListener(OnFPSLimitToggleChanged);

        EnsureTurkishFontSupportAndPolish();
    }

    private void Start()
    {
        if (confirmDefaultModal != null)
            confirmDefaultModal.SetActive(false);

        bool isVSyncOn = vSyncToggle != null && vSyncToggle.isOn;
        if (fpsLimitToggle != null || fpsInputField != null)
        {
            bool savedLimitEnabled = PlayerPrefs.GetInt(FPS_LIMIT_ENABLED_KEY, 0) == 1;
            int savedFPS = PlayerPrefs.GetInt(FPS_KEY, defaultFPS);

            if (fpsLimitToggle != null)
                fpsLimitToggle.isOn = savedLimitEnabled;

            if (fpsInputField != null)
                fpsInputField.text = savedFPS.ToString();

            ApplyFrameRatePolicy(isVSyncOn, savedLimitEnabled, savedFPS);
            UpdateUIInteractability(isVSyncOn, savedLimitEnabled);
        }
        else if (isVSyncOn)
        {
            QualitySettings.vSyncCount = 1;
            Application.targetFrameRate = -1;
        }
    }

    private void OnEnable()
    {
        LocalizationManager.OnLanguageChanged += HandleLanguageChanged;
        ControlsManager.Instance?.ForceRebuildLayout();
        EnsureTurkishFontSupportAndPolish();
        ForceRebuildSettingsLayouts();
        if (gameObject.activeInHierarchy)
        {
            StartCoroutine(RebuildSettingsLayoutsNextFrame());
        }
    }

    private void HandleLanguageChanged(string newLang)
    {
        ForceRebuildSettingsLayouts();
    }

    private System.Collections.IEnumerator RebuildSettingsLayoutsNextFrame()
    {
        yield return null;
        ForceRebuildSettingsLayouts();
    }

    private void ForceRebuildSettingsLayouts()
    {
        Canvas.ForceUpdateCanvases();
        VerticalLayoutGroup[] groups = GetComponentsInChildren<VerticalLayoutGroup>(true);
        // Rebuild deeper child layout groups first, then parent containers.
        for (int i = groups.Length - 1; i >= 0; i--)
        {
            if (groups[i] == null) continue;
            RectTransform rt = groups[i].transform as RectTransform;
            if (rt != null)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(rt);
            }
        }
    }

    private void EnsureTurkishFontSupportAndPolish()
    {
        TMP_FontAsset primary = UIFontProvider.PrimaryFont;
        TMP_FontAsset micro = UIFontProvider.MicroFont;
        const string turkishChars = "ığüşöçİĞÜŞÖÇ";

        if (primary != null && primary.atlasPopulationMode == AtlasPopulationMode.Dynamic)
            primary.TryAddCharacters(turkishChars);

        if (micro != null)
        {
            if (micro.atlasPopulationMode == AtlasPopulationMode.Dynamic)
                micro.TryAddCharacters(turkishChars);

            if (primary != null && primary != micro)
            {
                if (micro.fallbackFontAssetTable == null)
                    micro.fallbackFontAssetTable = new System.Collections.Generic.List<TMP_FontAsset>();
                if (!micro.fallbackFontAssetTable.Contains(primary))
                    micro.fallbackFontAssetTable.Add(primary);
            }
        }

        if (defaultButton != null)
        {
            TMP_Text defTxt = defaultButton.GetComponentInChildren<TMP_Text>(true);
            if (defTxt != null)
            {
                defTxt.enableAutoSizing = true;
                defTxt.fontSizeMin = 16f;
                defTxt.fontSizeMax = 32f;
                defTxt.textWrappingMode = TextWrappingModes.NoWrap;
                defTxt.margin = new Vector4(4f, 2f, 4f, 2f);
            }
        }
    }

    private void OnDisable()
    {
        LocalizationManager.OnLanguageChanged -= HandleLanguageChanged;
        RevertPendingChanges();
    }

    public void RevertPendingChanges()
    {
        if (toggles != null)
            foreach (var toggle in toggles) if (toggle != null) toggle.RevertToSaved();

        if (dropdowns != null)
            foreach (var dropdown in dropdowns) if (dropdown != null) dropdown.RevertToSaved();

        if (sliders != null)
            foreach (var slider in sliders) if (slider != null) slider.RevertToSaved();

        bool savedLimitEnabled = PlayerPrefs.GetInt(FPS_LIMIT_ENABLED_KEY, 0) == 1;
        int savedFPS = PlayerPrefs.GetInt(FPS_KEY, defaultFPS);
        if (fpsLimitToggle != null) fpsLimitToggle.SetIsOnWithoutNotify(savedLimitEnabled);
        if (fpsInputField != null) fpsInputField.SetTextWithoutNotify(savedFPS.ToString());

        bool isVSyncOn = vSyncToggle != null && vSyncToggle.isOn;
        UpdateUIInteractability(isVSyncOn, savedLimitEnabled);
    }

    private void OnDestroy()
    {
        if (vSyncToggle != null)
            vSyncToggle.onValueChanged.RemoveListener(OnVSyncChanged);
        if (fpsLimitToggle != null)
            fpsLimitToggle.onValueChanged.RemoveListener(OnFPSLimitToggleChanged);
    }

    private void OnVSyncChanged(bool isVSyncOn)
    {
        bool isLimitOn = fpsLimitToggle != null && fpsLimitToggle.isOn;
        UpdateUIInteractability(isVSyncOn, isLimitOn);
    }

    private void OnFPSLimitToggleChanged(bool isLimitOn)
    {
        bool isVSyncOn = vSyncToggle != null && vSyncToggle.isOn;
        UpdateUIInteractability(isVSyncOn, isLimitOn);
    }

    private void UpdateUIInteractability(bool isVSyncOn, bool isLimitOn)
    {
        if (fpsLimitToggle != null)
        {
            fpsLimitToggle.interactable = !isVSyncOn;
            SetAlpha(fpsLimitToggle.gameObject, isVSyncOn ? 0.4f : 1.0f);
        }

        if (fpsInputField != null)
        {
            bool inputActive = !isVSyncOn && isLimitOn;
            fpsInputField.interactable = inputActive;
            SetAlpha(fpsInputField.gameObject, inputActive ? 1.0f : 0.4f);
        }
    }

    private void SetAlpha(GameObject target, float alpha)
    {
        var group = target.GetComponent<CanvasGroup>();
        if (group == null) group = target.AddComponent<CanvasGroup>();
        group.alpha = alpha;
    }

    private void ApplyFrameRatePolicy(bool isVSyncOn, bool isLimitOn, int fpsValue)
    {
        if (isVSyncOn)
        {
            QualitySettings.vSyncCount = 1;
            Application.targetFrameRate = -1;
        }
        else
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = isLimitOn ? Mathf.Clamp(fpsValue, 30, 360) : -1;
        }
    }

    public void ApplyAllSettings()
    {
        foreach (var toggle in toggles) if (toggle != null) toggle.Apply();
        foreach (var dropdown in dropdowns) if (dropdown != null) dropdown.Apply();
        foreach (var slider in sliders) if (slider != null) slider.Apply();

        ControlsManager.Instance?.ApplyBindings();

        if (fpsLimitToggle != null || fpsInputField != null)
        {
            bool isVSyncOn = vSyncToggle != null && vSyncToggle.isOn;
            bool isLimitOn = fpsLimitToggle != null && fpsLimitToggle.isOn;
            int targetFPS = defaultFPS;

            if (fpsInputField != null && int.TryParse(fpsInputField.text, out int parsed))
            {
                targetFPS = Mathf.Clamp(parsed, 30, 360);
                fpsInputField.text = targetFPS.ToString();
            }

            PlayerPrefs.SetInt(FPS_LIMIT_ENABLED_KEY, isLimitOn ? 1 : 0);
            PlayerPrefs.SetInt(FPS_KEY, targetFPS);
            ApplyFrameRatePolicy(isVSyncOn, isLimitOn, targetFPS);
        }
        PlayerPrefs.Save();
    }

    private void OnDefaultClicked()
    {
        var modal = ConfirmationModal.Instance ?? FindAnyObjectByType<ConfirmationModal>(FindObjectsInactive.Include);
        if (modal != null)
        {
            modal.Show(
                LocalizationManager.Get("settings.reset_confirm_message"),
                ConfirmResetDefaults,
                LocalizationManager.Get("settings.reset_confirm_title"),
                LocalizationManager.Get("settings.reset_confirm_button"),
                LocalizationManager.Get("common.cancel")
            );
        }
        else if (confirmDefaultModal != null)
        {
            confirmDefaultModal.SetActive(true);
            UIWindowStack.Push(this);
        }
        else
        {
            ConfirmResetDefaults();
        }
    }

    public void ConfirmResetDefaults()
    {
        foreach (var toggle in toggles) if (toggle != null) toggle.ResetToDefault();
        foreach (var dropdown in dropdowns) if (dropdown != null) dropdown.ResetToDefault();
        foreach (var slider in sliders) if (slider != null) slider.ResetToDefault();

        if (fpsLimitToggle != null) fpsLimitToggle.isOn = false;
        if (fpsInputField != null) fpsInputField.text = defaultFPS.ToString();

        PlayerPrefs.SetInt(FPS_LIMIT_ENABLED_KEY, 0);
        PlayerPrefs.SetInt(FPS_KEY, defaultFPS);

        bool isVSyncOn = vSyncToggle != null && vSyncToggle.isOn;
        ApplyFrameRatePolicy(isVSyncOn, false, defaultFPS);
        UpdateUIInteractability(isVSyncOn, false);
        PlayerPrefs.Save();
    }

    public bool IsOpen => confirmDefaultModal != null && confirmDefaultModal.activeInHierarchy;
    public void Close() => CloseDefaultConfirmation();

    private void CloseDefaultConfirmation()
    {
        EscapeInputBlocker.ConsumeEscapeThisFrame();
        UIWindowStack.Pop(this);
        if (confirmDefaultModal != null) confirmDefaultModal.SetActive(false);
    }
}
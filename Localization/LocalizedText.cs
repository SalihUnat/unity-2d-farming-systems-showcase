using TMPro;
using UnityEngine;

/// <summary>
/// Automatically binds a TMP_Text component to a localization key and refreshes it on language changes.
/// </summary>
[RequireComponent(typeof(TMP_Text))]
public class LocalizedText : MonoBehaviour
{
    [Tooltip("Localization key defined in tr.json / en.json (e.g., 'common.close').")]
    [SerializeField] private string localizationKey;

    [Tooltip("Convert the localized text to uppercase.")]
    [SerializeField] private bool uppercase = false;

    private TMP_Text targetText;

    public string LocalizationKey
    {
        get => localizationKey;
        set
        {
            localizationKey = value;
            UpdateText();
        }
    }

    private void Awake()
    {
        EnsureTargetText();
    }

    private void OnEnable()
    {
        EnsureTargetText();
        LocalizationManager.OnLanguageChanged += HandleLanguageChanged;
        UpdateText();
    }

    private void OnDisable()
    {
        LocalizationManager.OnLanguageChanged -= HandleLanguageChanged;
    }

    private void EnsureTargetText()
    {
        if (targetText == null)
        {
            targetText = GetComponent<TMP_Text>();
        }
    }

    private void HandleLanguageChanged(string newLang)
    {
        UpdateText();
    }

    public void UpdateText()
    {
        EnsureTargetText();
        if (targetText == null || string.IsNullOrEmpty(localizationKey)) return;

        string translated = LocalizationManager.Get(localizationKey);
        if (uppercase && !string.IsNullOrEmpty(translated))
        {
            translated = translated.ToUpper();
        }

        targetText.text = translated;
    }

    public void SetKey(string newKey, bool refresh = true)
    {
        localizationKey = newKey;
        if (refresh)
        {
            UpdateText();
        }
    }
}

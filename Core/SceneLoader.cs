using System;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Persistent singleton that handles asynchronous full-scene transitions with a pixel-art loading screen,
/// smooth progress bar, randomized background/tips, and animated corner icon.
/// </summary>
public class SceneLoader : MonoBehaviour
{
    public static SceneLoader Instance { get; private set; }

    private const int TipCount = 7;

    [Header("Loading Screen UI")]
    [SerializeField] private GameObject loadingScreenPanel;
    [SerializeField] private Image backgroundImage;
    [SerializeField] private Sprite[] loadingBackgrounds;
    [SerializeField] private Color defaultBackgroundColor = new Color(0.14f, 0.10f, 0.08f, 1f);
    [SerializeField] private Slider progressBar;
    [SerializeField] private TextMeshProUGUI progressText;
    [SerializeField] private TextMeshProUGUI tipHeaderText;
    [SerializeField] private TextMeshProUGUI tipBodyText;
    [SerializeField] private RectTransform animatedIconRect;

    [Header("Timing & Animation")]
    [Min(0f)] [SerializeField] private float minDisplayDuration = 0.65f;
    [Min(0.2f)] [SerializeField] private float barSmoothSpeed = 2.8f;
    [SerializeField] private float iconBounceHeight = 10f;
    [SerializeField] private float iconBounceSpeed = 5f;

    private bool isLoading;
    private int lastTipIndex = -1;
    private Vector2 iconBaseAnchoredPos;
    private bool hasCachedIconPos;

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
        }
    }

    private void Start()
    {
        if (loadingScreenPanel != null)
        {
            loadingScreenPanel.SetActive(false);
        }
    }

    public void LoadSceneAsync(string sceneName, Action onSceneLoaded = null)
    {
        if (isLoading || string.IsNullOrEmpty(sceneName)) return;
        StartCoroutine(LoadSceneAsyncCoroutine(sceneName, onSceneLoaded));
    }

    private IEnumerator LoadSceneAsyncCoroutine(string sceneName, Action onSceneLoaded)
    {
        isLoading = true;
        Time.timeScale = 1f;

        PrepareLoadingVisuals();

        if (loadingScreenPanel != null)
        {
            loadingScreenPanel.SetActive(true);
        }

        AsyncOperation operation = SceneManager.LoadSceneAsync(sceneName);
        if (operation == null)
        {
            if (loadingScreenPanel != null) loadingScreenPanel.SetActive(false);
            isLoading = false;
            yield break;
        }

        operation.allowSceneActivation = false;

        float elapsed = 0f;
        float displayedProgress = 0f;

        while (!operation.isDone)
        {
            elapsed += Time.unscaledDeltaTime;

            float targetProgress = Mathf.Clamp01(operation.progress / 0.9f);
            displayedProgress = Mathf.MoveTowards(displayedProgress, targetProgress, barSmoothSpeed * Time.unscaledDeltaTime);

            UpdateProgressUI(displayedProgress);
            AnimateCornerIcon(elapsed);

            if (operation.progress >= 0.9f && elapsed >= minDisplayDuration && displayedProgress >= 0.99f)
            {
                UpdateProgressUI(1f);
                operation.allowSceneActivation = true;
            }

            yield return null;
        }

        ResetCornerIcon();

        if (loadingScreenPanel != null)
        {
            loadingScreenPanel.SetActive(false);
        }

        isLoading = false;
        onSceneLoaded?.Invoke();
    }

    private void PrepareLoadingVisuals()
    {
        if (progressBar != null)
        {
            progressBar.minValue = 0f;
            progressBar.maxValue = 1f;
            progressBar.value = 0f;
        }

        UpdateProgressUI(0f);
        ApplyRandomBackground();
        ApplyRandomTip();

        if (animatedIconRect != null)
        {
            if (!hasCachedIconPos)
            {
                iconBaseAnchoredPos = animatedIconRect.anchoredPosition;
                hasCachedIconPos = true;
            }
            ResetCornerIcon();
        }
    }

    private void ApplyRandomBackground()
    {
        if (backgroundImage == null) return;

        if (loadingBackgrounds != null && loadingBackgrounds.Length > 0)
        {
            Sprite chosen = null;
            int start = UnityEngine.Random.Range(0, loadingBackgrounds.Length);
            for (int i = 0; i < loadingBackgrounds.Length; i++)
            {
                Sprite candidate = loadingBackgrounds[(start + i) % loadingBackgrounds.Length];
                if (candidate != null)
                {
                    chosen = candidate;
                    break;
                }
            }

            if (chosen != null)
            {
                backgroundImage.sprite = chosen;
                backgroundImage.color = Color.white;
                return;
            }
        }

        if (backgroundImage.sprite == null)
        {
            backgroundImage.color = defaultBackgroundColor;
        }
    }

    private void ApplyRandomTip()
    {
        if (tipHeaderText != null)
        {
            tipHeaderText.text = LocalizationManager.Get("loading.tip_prefix", "İPUCU");
        }

        if (tipBodyText == null) return;

        int tipIdx = UnityEngine.Random.Range(1, TipCount + 1);
        if (TipCount > 1 && tipIdx == lastTipIndex)
        {
            tipIdx = (tipIdx % TipCount) + 1;
        }
        lastTipIndex = tipIdx;

        tipBodyText.text = LocalizationManager.Get($"loading.tip_{tipIdx}", string.Empty);
    }

    private void UpdateProgressUI(float normalizedProgress)
    {
        if (progressBar != null)
        {
            progressBar.value = normalizedProgress;
        }

        if (progressText != null)
        {
            string status = LocalizationManager.Get("loading.status", "Yükleniyor...");
            progressText.text = $"{status} {Mathf.RoundToInt(normalizedProgress * 100f)}%";
        }
    }

    private void AnimateCornerIcon(float elapsed)
    {
        if (animatedIconRect == null) return;

        float bounce = Mathf.Abs(Mathf.Sin(elapsed * iconBounceSpeed)) * iconBounceHeight;
        animatedIconRect.anchoredPosition = iconBaseAnchoredPos + new Vector2(0f, bounce);
        float angle = Mathf.Sin(elapsed * iconBounceSpeed * 0.5f) * 6f;
        animatedIconRect.localRotation = Quaternion.Euler(0f, 0f, angle);
    }

    private void ResetCornerIcon()
    {
        if (animatedIconRect == null) return;
        if (hasCachedIconPos)
        {
            animatedIconRect.anchoredPosition = iconBaseAnchoredPos;
        }
        animatedIconRect.localRotation = Quaternion.identity;
    }
}

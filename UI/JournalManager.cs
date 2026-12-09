using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using System.Collections.Generic;

/// <summary>
/// Manages the multi-tab journal window, page spreads, and pause/input coordination.
/// </summary>
public class JournalManager : MonoBehaviour, IUIWindow
{
    [System.Serializable]
    public class BookSpread
    {
        public string spreadName = "Sayfa 1 - 2";
        public GameObject leftPage;
        public GameObject rightPage;

        public void SetActive(bool active)
        {
            if (leftPage != null) leftPage.SetActive(active);
            if (rightPage != null) rightPage.SetActive(active);
        }
    }

    [System.Serializable]
    public class CategoryData
    {
        public string categoryName;
        public GameObject categoryRoot;
        public List<BookSpread> spreads = new List<BookSpread>();
    }

    [Header("Root Panel")]
    [SerializeField] private GameObject journalRootPanel;

    [Header("Tabs")]
    [SerializeField] private List<JournalTab> tabs = new List<JournalTab>();

    [Header("Categories & Spreads")]
    [SerializeField] private List<CategoryData> categories = new List<CategoryData>();

    [Header("Navigation Buttons")]
    [SerializeField] private Button btnNextPage;
    [SerializeField] private Button btnPrevPage;
    [SerializeField] private Button btnClose;

    [Header("Time & Movement")]
    [SerializeField] private bool pauseGameOnOpen = true;

    private GameControls inputActions;
    private MovementManager movementManager;
    private InventoryUI inventoryUI;
    private CraftingUI craftingUI;
    private int craftingCategoryIndex = -1;
    private QuestJournalUI questJournalUI;
    private int questsCategoryIndex = -1;

    private int currentCategoryIndex = 0;
    private int currentSpreadIndex = 0;

    public static JournalManager Instance { get; private set; }

    public bool IsOpen => journalRootPanel != null && journalRootPanel.activeSelf;

    public void Close()
    {
        CloseJournal();
    }

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else if (Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        inputActions = new GameControls();
        ControlsManager.ApplySavedOverrides(inputActions);

        movementManager = FindAnyObjectByType<MovementManager>();
        inventoryUI = InventoryUI.Instance ?? FindAnyObjectByType<InventoryUI>();

        for (int i = 0; i < categories.Count; i++)
        {
            if (categories[i].categoryRoot != null)
            {
                if (craftingUI == null)
                {
                    CraftingUI foundCrafting = categories[i].categoryRoot.GetComponentInChildren<CraftingUI>(true);
                    if (foundCrafting != null)
                    {
                        craftingUI = foundCrafting;
                        craftingCategoryIndex = i;
                    }
                }

                if (questsCategoryIndex < 0 &&
                    string.Equals(categories[i].categoryName, "Quests", System.StringComparison.OrdinalIgnoreCase))
                {
                    questsCategoryIndex = i;
                    questJournalUI = categories[i].categoryRoot.GetComponentInChildren<QuestJournalUI>(true);
                    if (questJournalUI == null)
                    {
                        questJournalUI = categories[i].categoryRoot.AddComponent<QuestJournalUI>();
                        GameObject leftPage = (categories[i].spreads != null && categories[i].spreads.Count > 0)
                            ? categories[i].spreads[0].leftPage
                            : null;
                        GameObject rightPage = (categories[i].spreads != null && categories[i].spreads.Count > 0)
                            ? categories[i].spreads[0].rightPage
                            : null;
                        questJournalUI.InitializePages(leftPage, rightPage);
                    }
                }
            }
        }

        for (int i = 0; i < tabs.Count; i++)
        {
            tabs[i].tabIndex = i;
            tabs[i].Initialize(this);
        }

        if (btnNextPage != null) btnNextPage.onClick.AddListener(NextPage);
        if (btnPrevPage != null) btnPrevPage.onClick.AddListener(PrevPage);
        if (btnClose != null) btnClose.onClick.AddListener(CloseJournal);
    }

    private void OnEnable()
    {
        ControlsManager.OnControlsChanged += ReloadControlsOverrides;
        inputActions.Player.Enable();
        inputActions.Player.ToggleJournal.performed += OnToggleJournalInput;
        inputActions.Player.OpenCrafting.performed += OnOpenCraftingInput;
        inputActions.Player.Pause.performed += OnPauseInput;
    }

    private void OnDisable()
    {
        ControlsManager.OnControlsChanged -= ReloadControlsOverrides;
        inputActions.Player.ToggleJournal.performed -= OnToggleJournalInput;
        inputActions.Player.OpenCrafting.performed -= OnOpenCraftingInput;
        inputActions.Player.Pause.performed -= OnPauseInput;
        inputActions.Player.Disable();
    }

    private void ReloadControlsOverrides()
    {
        ControlsManager.ApplySavedOverrides(inputActions);
    }

    private void OnDestroy()
    {
        UIWindowStack.Pop(this);
        inputActions?.Dispose();
        inputActions = null;

        if (Instance == this) Instance = null;
    }

    /// <summary>
    /// Returns true if the Pause menu can be opened.
    /// </summary>
    public bool CanOpenPauseMenu()
    {
        return EscapeInputBlocker.CanOpenPauseMenu();
    }

    /// <summary>
    /// Marks Escape as consumed for this frame.
    /// </summary>
    public void ConsumeEscapeThisFrame()
    {
        EscapeInputBlocker.ConsumeEscapeThisFrame();
    }

    private void Start()
    {
        CloseJournal();
    }

    private void OnToggleJournalInput(InputAction.CallbackContext context)
    {
        if (IsOpen)
        {
            if (currentCategoryIndex == 0) CloseJournal();
            else SelectCategory(0);
        }
        else
        {
            OpenJournal(0);
        }
    }

    private void OnOpenCraftingInput(InputAction.CallbackContext context)
    {
        if (craftingCategoryIndex < 0) return;

        if (IsOpen)
        {
            if (currentCategoryIndex == craftingCategoryIndex) CloseJournal();
            else SelectCategory(craftingCategoryIndex);
        }
        else
        {
            if (UIWindowStack.HasAnyOpenWindow()) return;
            OpenJournal(craftingCategoryIndex);
        }
    }

    private void OnPauseInput(InputAction.CallbackContext context)
    {
        // Guard against re-opening pause in the same frame an inner UI consumed Escape.
        if (EscapeInputBlocker.WasEscapeConsumedThisFrame())
        {
            return;
        }

        // Build Mode delegates Escape handling to InteriorBuildController and ConfirmationModal.
        if (InteriorBuildController.Instance != null && InteriorBuildController.Instance.IsBuildModeActive)
        {
            return;
        }

        // Close the topmost stacked UI window first.
        if (UIWindowStack.TryCloseTopWindow())
        {
            return;
        }

        // Fallback checks for legacy windows opened outside UIWindowStack.
        if (ConfirmationModal.Instance != null && ConfirmationModal.Instance.IsOpen)
        {
            EscapeInputBlocker.ConsumeEscapeThisFrame();
            ConfirmationModal.Instance.Close();
            return;
        }

        if (ShopUI.Instance != null && ShopUI.Instance.IsOpen)
        {
            EscapeInputBlocker.ConsumeEscapeThisFrame();
            ShopUI.Instance.CloseShop();
            return;
        }

        if (inventoryUI == null) inventoryUI = InventoryUI.Instance ?? FindAnyObjectByType<InventoryUI>();
        if (inventoryUI != null && inventoryUI.IsMenuOpen)
        {
            EscapeInputBlocker.ConsumeEscapeThisFrame();
            inventoryUI.CloseInventory();
            return;
        }

        if (IsOpen)
        {
            EscapeInputBlocker.ConsumeEscapeThisFrame();
            CloseJournal();
            return;
        }

        // Open the System tab (index 2) when no other UI is active.
        if (CanOpenPauseMenu())
        {
            OpenJournal(2);
        }
    }

    public void OpenJournal(int targetCategory = 0)
    {
        if (inventoryUI == null) inventoryUI = InventoryUI.Instance ?? FindAnyObjectByType<InventoryUI>();
        if (inventoryUI != null && inventoryUI.IsMenuOpen)
        {
            inventoryUI.CloseInventory();
        }

        if (journalRootPanel != null)
            journalRootPanel.SetActive(true);

        UIWindowStack.Push(this);
        if (pauseGameOnOpen) TimeManager.Instance?.SetTimePause(true);
        if (movementManager != null) movementManager.canMove = false;
        SelectCategory(targetCategory);
    }

    public void CloseJournal()
    {
        bool wasOpen = IsOpen;
        UIWindowStack.Pop(this);
        if (wasOpen) EscapeInputBlocker.ConsumeEscapeThisFrame();

        if (journalRootPanel != null)
            journalRootPanel.SetActive(false);

        if (!UIWindowStack.HasAnyOpenWindow())
        {
            if (pauseGameOnOpen) TimeManager.Instance?.SetTimePause(false);
            if (Time.timeScale <= 0f) Time.timeScale = 1f;
            if (movementManager != null) movementManager.canMove = true;
        }
    }

    public void SelectCategory(int categoryIndex)
    {
        if (categoryIndex < 0 || categoryIndex >= categories.Count) return;

        currentCategoryIndex = categoryIndex;
        currentSpreadIndex = 0;

        for (int i = 0; i < tabs.Count; i++)
        {
            tabs[i].SetActiveState(i == currentCategoryIndex);
        }

        for (int i = 0; i < categories.Count; i++)
        {
            bool isCurrent = (i == currentCategoryIndex);
            if (categories[i].categoryRoot != null)
            {
                categories[i].categoryRoot.SetActive(isCurrent);
            }
        }

        UpdateSpreads();

        if (currentCategoryIndex == craftingCategoryIndex && craftingUI != null)
        {
            craftingUI.Refresh();
        }

        if (currentCategoryIndex == questsCategoryIndex && questJournalUI != null)
        {
            questJournalUI.Refresh();
        }
    }

    public void NextPage()
    {
        var activeCat = categories[currentCategoryIndex];
        if (activeCat.spreads != null && currentSpreadIndex < activeCat.spreads.Count - 1)
        {
            currentSpreadIndex++;
            UpdateSpreads();
        }
    }

    public void PrevPage()
    {
        if (currentSpreadIndex > 0)
        {
            currentSpreadIndex--;
            UpdateSpreads();
        }
    }

    private void UpdateSpreads()
    {
        var activeCat = categories[currentCategoryIndex];
        int totalSpreads = activeCat.spreads != null ? activeCat.spreads.Count : 0;

        if (totalSpreads > 0)
        {
            for (int i = 0; i < totalSpreads; i++)
            {
                bool isCurrentSpread = (i == currentSpreadIndex);
                activeCat.spreads[i].SetActive(isCurrentSpread);
            }
        }

        bool canGoPrev = currentSpreadIndex > 0;
        bool canGoNext = totalSpreads > 1 && currentSpreadIndex < totalSpreads - 1;

        if (btnPrevPage != null)
        {
            btnPrevPage.gameObject.SetActive(true);
            btnPrevPage.interactable = canGoPrev;
        }

        if (btnNextPage != null)
        {
            btnNextPage.gameObject.SetActive(true);
            btnNextPage.interactable = canGoNext;
        }
    }
}
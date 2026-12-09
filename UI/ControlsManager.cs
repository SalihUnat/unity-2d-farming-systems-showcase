using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Central manager for the keybinding (rebind) screen and its persistence.
///
/// It owns one <see cref="GameControls"/> instance used to display and rebind
/// the bindings, saves the overrides to PlayerPrefs and restores them on
/// startup. Gameplay scripts (MovementManager, PlayerInteraction,
/// JournalManager) keep their own GameControls instances but load the same
/// overrides through <see cref="ApplySavedOverrides"/> and re-apply them when
/// <see cref="OnControlsChanged"/> fires, so a rebind takes effect immediately.
/// </summary>
public class ControlsManager : MonoBehaviour
{
    public static ControlsManager Instance { get; private set; }

    /// <summary>Fired after bindings are saved or reset so gameplay can reload them.</summary>
    public static event Action OnControlsChanged;

    [Header("Row Prefab & Containers")]
    [SerializeField] private GameObject keybindRowPrefab;
    [SerializeField] private Transform movementContainer;   // Up / Down / Left / Right
    [SerializeField] private Transform actionsContainer;    // Interact / Inventory / Journal

    [Header("Apply / Reset")]
    [SerializeField] private Button applyButton;
    [SerializeField] private Button resetToDefaultButton;

    private const string KEYBINDINGS_KEY = "Setting_Keybindings";

    private static GameControls sharedGameplayControls;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetSharedControlsOnDomainReload()
    {
        if (sharedGameplayControls != null)
        {
            sharedGameplayControls.Dispose();
            sharedGameplayControls = null;
        }
    }

    /// <summary>
    /// Returns a shared <see cref="GameControls"/> instance with saved overrides applied,
    /// avoiding per-object allocations across doors and NPCs. Callers must not Dispose it.
    /// </summary>
    public static GameControls GetSharedGameplayControls()
    {
        if (sharedGameplayControls == null)
        {
            sharedGameplayControls = new GameControls();
            ApplySavedOverrides(sharedGameplayControls);
            sharedGameplayControls.Player.Enable();
            OnControlsChanged += RefreshSharedGameplayControls;
        }
        return sharedGameplayControls;
    }

    private static void RefreshSharedGameplayControls()
    {
        if (sharedGameplayControls != null)
        {
            ApplySavedOverrides(sharedGameplayControls);
        }
    }

    private GameControls controls;
    private readonly List<KeybindRowUI> keybindRows = new List<KeybindRowUI>();

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        controls = new GameControls();
        LoadOverrides();
    }

    private void Start()
    {
        ConfigureTwoColumnGrid(movementContainer);
        ConfigureTwoColumnGrid(actionsContainer);
        BuildRows();
        ForceRebuildLayout();

        if (applyButton != null)
            applyButton.onClick.AddListener(ApplyBindings);

        if (resetToDefaultButton != null)
            resetToDefaultButton.onClick.AddListener(ResetToDefault);
    }

    private void OnEnable()
    {
        LocalizationManager.OnLanguageChanged += HandleLanguageChanged;
        ConfigureTwoColumnGrid(movementContainer);
        ConfigureTwoColumnGrid(actionsContainer);
        RefreshAllRowNames();
        ForceRebuildLayout();
        StartCoroutine(RebuildLayoutNextFrame());
    }

    private System.Collections.IEnumerator RebuildLayoutNextFrame()
    {
        yield return null;
        ForceRebuildLayout();
    }

    public void ForceRebuildLayout()
    {
        Canvas.ForceUpdateCanvases();
        RebuildRect(movementContainer as RectTransform);
        RebuildRect(actionsContainer as RectTransform);
        if (movementContainer != null) RebuildRect(movementContainer.parent as RectTransform);
        if (actionsContainer != null) RebuildRect(actionsContainer.parent as RectTransform);
    }

    private static void RebuildRect(RectTransform rt)
    {
        if (rt != null) LayoutRebuilder.ForceRebuildLayoutImmediate(rt);
    }

    private static void ConfigureTwoColumnGrid(Transform container)
    {
        if (container == null) return;
        GridLayoutGroup grid = container.GetComponent<GridLayoutGroup>();
        if (grid != null)
        {
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 2;
            grid.cellSize = new Vector2(180f, 108f);
            grid.spacing = new Vector2(14f, 14f);
            grid.padding = new RectOffset(10, 10, 6, 6);
            grid.childAlignment = TextAnchor.UpperCenter;
        }
    }

    private void OnDisable()
    {
        LocalizationManager.OnLanguageChanged -= HandleLanguageChanged;
        // Leaving the page or closing the journal without pressing Apply must
        // discard any staged (not yet applied) rebinds.
        DiscardChanges();
    }

    private void HandleLanguageChanged(string newLang)
    {
        RefreshAllRowNames();
    }

    private void OnDestroy()
    {
        if (applyButton != null)
            applyButton.onClick.RemoveListener(ApplyBindings);

        if (resetToDefaultButton != null)
            resetToDefaultButton.onClick.RemoveListener(ResetToDefault);

        controls?.Dispose();
        controls = null;

        if (Instance == this)
        {
            Instance = null;
            // Static event cleanup (mirrors TimeManager): the event outlives a
            // scene reload, so stale subscribers must not leak. (E2)
            OnControlsChanged = null;
        }
    }

    /// <summary>
    /// Applies the saved keybind overrides to an arbitrary GameControls instance.
    /// An empty key simply removes all overrides, which is also what makes
    /// "Reset to Default" restore defaults on every gameplay instance.
    /// </summary>
    public static void ApplySavedOverrides(GameControls target)
    {
        if (target == null) return;

        string json = PlayerPrefs.GetString(KEYBINDINGS_KEY, string.Empty);
        target.asset.LoadBindingOverridesFromJson(json);
    }

    private void LoadOverrides()
    {
        ApplySavedOverrides(controls);
    }

    /// <summary>
    /// Finalizes the staged (pending) rebinds: persists them to PlayerPrefs and
    /// broadcasts <see cref="OnControlsChanged"/> so gameplay systems reload the
    /// new bindings immediately.
    /// </summary>
    public void ApplyBindings()
    {
        if (controls == null) return;

        string json = controls.asset.SaveBindingOverridesAsJson();
        PlayerPrefs.SetString(KEYBINDINGS_KEY, json);
        PlayerPrefs.Save();

        OnControlsChanged?.Invoke();
    }

    /// <summary>
    /// Throws away any staged (not yet applied) rebinds and restores the rows to
    /// the currently committed (saved) bindings.
    /// </summary>
    public void DiscardChanges()
    {
        if (controls == null) return;

        // PlayerPrefs still holds the previously applied state, so reloading it
        // into the working copy drops the staged edits.
        LoadOverrides();
        RefreshAllRows();
    }

    /// <summary>
    /// Stages the default keybindings (shows defaults on the UI). Nothing is
    /// persisted or pushed to gameplay until <see cref="ApplyBindings"/> is called.
    /// </summary>
    public void ResetToDefault()
    {
        if (controls == null) return;

        controls.asset.RemoveAllBindingOverrides();
        RefreshAllRows();
    }

    // =========================================================
    // ROW CREATION
    // =========================================================

    private void BuildRows()
    {
        keybindRows.Clear();

        InputActionMap playerMap = controls.asset.FindActionMap("Player");
        if (playerMap == null)
        {
            Debug.LogWarning("[ControlsManager] 'Player' action map bulunamadı.");
            return;
        }

        // Movement: the 2D Vector composite parts (up/down/left/right).
        InputAction move = playerMap.FindAction("Move");
        if (move != null)
        {
            for (int i = 0; i < move.bindings.Count; i++)
            {
                if (!move.bindings[i].isPartOfComposite) continue;
                string partKey = GetCompositePartKey(move.bindings[i].name);
                string fallback = GetCompositePartLabel(move.bindings[i].name);
                CreateRow(move, i, () => LocalizationManager.Get(partKey), fallback, movementContainer);
            }
        }

        // Basic actions.
        CreateActionRow(playerMap, "Interact", "controls.interact", "Etkileşim", actionsContainer);
        CreateActionRow(playerMap, "ToggleInventory", "controls.inventory", "Envanter", actionsContainer);
        CreateActionRow(playerMap, "ToggleJournal", "controls.journal", "Günlük", actionsContainer);
        CreateActionRow(playerMap, "BuildMode", "controls.build_mode", "Düzenleme Modu", actionsContainer);
        CreateActionRow(playerMap, "OpenCrafting", "settings.keybind.crafting", "Üretim Menüsü", actionsContainer);
        CreateActionRow(playerMap, "UseTool", "ui.controls.use_tool", "Alet Kullan", actionsContainer);
    }

    private void CreateActionRow(InputActionMap map, string actionName, string locKey, string fallback, Transform container)
    {
        InputAction action = map != null ? map.FindAction(actionName) : null;
        if (action == null || action.bindings.Count == 0) return;
        CreateRow(action, 0, () => LocalizationManager.Get(locKey), fallback, container);
    }

    private void CreateRow(InputAction action, int bindingIndex, Func<string> nameProvider, string fallback, Transform container)
    {
        if (container == null || keybindRowPrefab == null)
        {
            Debug.LogWarning("[ControlsManager] keybindRowPrefab veya container atanmadı; satır oluşturulamadı.");
            return;
        }

        GameObject obj = Instantiate(keybindRowPrefab, container);
        KeybindRowUI row = obj.GetComponent<KeybindRowUI>();
        if (row == null) row = obj.AddComponent<KeybindRowUI>();

        row.Setup(action, bindingIndex, fallback, nameProvider);
        keybindRows.Add(row);
    }

    private string GetCompositePartKey(string partName)
    {
        switch (partName)
        {
            case "up": return "controls.move_up";
            case "down": return "controls.move_down";
            case "left": return "controls.move_left";
            case "right": return "controls.move_right";
            default: return partName;
        }
    }

    private string GetCompositePartLabel(string partName)
    {
        switch (partName)
        {
            case "up": return "Yukarı Yürü";
            case "down": return "Aşağı Yürü";
            case "left": return "Sola Yürü";
            case "right": return "Sağa Yürü";
            default: return partName;
        }
    }

    private void RefreshAllRowNames()
    {
        foreach (var row in keybindRows)
        {
            if (row != null) row.RefreshDisplayName();
        }
    }

    private void RefreshAllRows()
    {
        foreach (var row in keybindRows)
        {
            if (row != null) row.RefreshKeyDisplay();
        }
    }
}

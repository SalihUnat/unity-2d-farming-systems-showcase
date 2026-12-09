using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using Unity.Cinemachine;

/// <summary>
/// Manages save slot persistence, atomic JSON serialization, and ordered scene state restoration.
/// </summary>
public class SaveManager : MonoBehaviour
{
    public static SaveManager Instance { get; private set; }
    public int ActiveSaveSlot { get; set; } = 0;

    [Header("Prefab Reference")]
    [Tooltip("Ground item prefab (the prefab that carries an ItemPickup component).")]
    [SerializeField] private GameObject itemPickupPrefab;

    public GameObject ItemPickupPrefab => itemPickupPrefab;
    public bool HasLoadedExistingSaveThisSession { get; private set; }
    private readonly HashSet<string> loadedOpenedChestIds = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<InventorySlotSaveData>> loadedWorldStorages = new Dictionary<string, List<InventorySlotSaveData>>(System.StringComparer.OrdinalIgnoreCase);

    public bool TryGetSavedWorldStorage(string storageId, out List<InventorySlotSaveData> items)
    {
        if (string.IsNullOrEmpty(storageId))
        {
            items = null;
            return false;
        }
        return loadedWorldStorages.TryGetValue(storageId, out items);
    }

    public bool IsChestOpenedInLoadedSave(string chestId)
    {
        return !string.IsNullOrEmpty(chestId) && loadedOpenedChestIds.Contains(chestId);
    }

    /// <summary>
    /// Clears per-session load flags when starting a fresh New Game from Main Menu.
    /// </summary>
    public void ResetSessionLoadState()
    {
        HasLoadedExistingSaveThisSession = false;
        loadedOpenedChestIds.Clear();
        loadedWorldStorages.Clear();
    }

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            // SaveManager is the ONLY system calling DontDestroyOnLoad.
            // TimeManager, PlayerStats, InventoryManager and CropManager do not.
            // While the project has a single scene and never loads another one
            // this inconsistency is harmless. If scene transitions are ever
            // added, either make ALL managers persistent or none of them. The
            // Destroy(gameObject) below is only correct for this persistent root
            // object; components on the player use Destroy(this) instead.
            DontDestroyOnLoad(gameObject);
        }
        else
        {
            Destroy(gameObject);
        }
    }

    private void OnDestroy()
    {
        // DontDestroyOnLoad keeps this object for the whole session, but when
        // play mode stops (or the player quits) the static reference must be
        // cleared. Otherwise the next session (or the next scene) resolves
        // SaveManager.Instance to a destroyed object.
        if (Instance != this) return;

        Instance = null;
    }

    private string GetSaveFilePath(int slotIndex)
    {
        return Path.Combine(Application.persistentDataPath, $"save_slot_{slotIndex}.json");
    }

    // The previous good copy, produced by File.Replace. LoadSaveData falls back
    // to it when the main file is missing or unreadable.
    private string GetBackupFilePath(int slotIndex)
    {
        return GetSaveFilePath(slotIndex) + ".bak";
    }

#if UNITY_WEBGL
    private string GetWebGLSaveKey(int slotIndex)
    {
        return $"save_slot_{slotIndex}_json";
    }
#endif

    public bool SaveFileExists(int slotIndex)
    {
#if UNITY_WEBGL
        string key = GetWebGLSaveKey(slotIndex);
        return PlayerPrefs.HasKey(key) && !string.IsNullOrEmpty(PlayerPrefs.GetString(key, string.Empty));
#else
        return File.Exists(GetSaveFilePath(slotIndex));
#endif
    }

    public SaveData LoadSaveData(int slotIndex)
    {
#if UNITY_WEBGL
        string key = GetWebGLSaveKey(slotIndex);
        if (!PlayerPrefs.HasKey(key)) return new SaveData();
        string json = PlayerPrefs.GetString(key, string.Empty);
        if (string.IsNullOrEmpty(json)) return new SaveData();

        try
        {
            SaveData saveData = JsonUtility.FromJson<SaveData>(json);
            if (saveData == null) return new SaveData();
            saveData.RepairAfterLoad();
            saveData.isEmpty = false;
            return saveData;
        }
        catch (System.Exception ex)
        {
            Debug.LogError($"[SaveManager] WebGL Slot {slotIndex} okunamadi: {ex.Message}");
            return new SaveData();
        }
#else
        string filePath = GetSaveFilePath(slotIndex);
        string backupPath = GetBackupFilePath(slotIndex);

        if (!File.Exists(filePath))
        {
            // The main file is gone but a backup survived (a write interrupted
            // between the replace and the cleanup, or a manual delete). Reading
            // it is better than silently starting a new game.
            if (File.Exists(backupPath))
            {
                Debug.LogWarning($"[SaveManager] Slot {slotIndex}: ana kayit yok, yedek (.bak) okunuyor.");
                return TryReadSaveFile(backupPath, slotIndex);
            }

            return new SaveData();
        }

        SaveData saveData = TryReadSaveFile(filePath, slotIndex);
        if (saveData != null) return saveData;

        // The main file exists but is unreadable: fall back to the previous good
        // copy instead of wiping the player's progress.
        if (File.Exists(backupPath))
        {
            Debug.LogWarning($"[SaveManager] Slot {slotIndex}: kayit bozuk, yedek (.bak) okunuyor.");
            SaveData backupData = TryReadSaveFile(backupPath, slotIndex);
            if (backupData != null) return backupData;
        }

        Debug.LogError($"[SaveManager] Slot {slotIndex} okunamadi ve kullanilabilir yedek yok.");
        return new SaveData();
#endif
    }

    /// <summary>
    /// Reads and repairs ONE save file. Returns null (instead of an empty save)
    /// when the file is missing, unreadable or not valid JSON, so the caller can
    /// still try the backup copy.
    /// </summary>
    private SaveData TryReadSaveFile(string path, int slotIndex)
    {
        try
        {
            string json = File.ReadAllText(path);
            SaveData saveData = JsonUtility.FromJson<SaveData>(json);

            if (saveData == null)
            {
                Debug.LogError($"[SaveManager] {Path.GetFileName(path)} gecersiz (JSON okunamadi).");
                return null;
            }

            // Pull every value into a safe range and materialise null lists.
            // JsonUtility does not run field initialisers, so any
            // field missing from the file arrives as 0/false/null.
            saveData.RepairAfterLoad();
            saveData.isEmpty = false;
            return saveData;
        }
        catch (System.Exception ex)
        {
            Debug.LogError($"[SaveManager] Slot {slotIndex} kaydi okunamadi ({Path.GetFileName(path)}): {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Reads a slot and pushes it onto the live scene. Returns false when the
    /// slot is empty, unreadable or written by a newer version.
    ///
    /// [System.Obsolete] was removed: this method - together with
    /// SaveGame/LoadGame - is the primary API, yet it was marked obsolete, which
    /// made PlayerInteraction log a warning on every single save and load.
    /// </summary>
    public bool ApplySaveData(int slotIndex)
    {
        SaveData saveData = LoadSaveData(slotIndex);
        if (saveData == null || saveData.isEmpty)
        {
            Debug.LogWarning($"[SaveManager] Slot {slotIndex} boş veya okunamadı.");
            return false;
        }

        // Forward compatibility: a file written by a NEWER version contains
        // fields this build cannot interpret, so it is refused rather than
        // loaded partially.
        if (saveData.saveVersion > SaveData.CurrentVersion)
        {
            Debug.LogError($"[SaveManager] Slot {slotIndex} daha yeni bir kayıt sürümüyle yazılmış " +
                           $"(v{saveData.saveVersion} > v{SaveData.CurrentVersion}). Yüklenmedi.");
            return false;
        }

        HasLoadedExistingSaveThisSession = true;

        // 1. Time and date
        TimeManager.Instance?.LoadTimeFromSaveData(saveData);

        // 1b. Weather state (v5)
        WeatherManager.Instance?.LoadFrom(saveData);

        // 2. Player stats and position
        if (PlayerStats.Instance != null)
        {
            PlayerStats.Instance.LoadPlayerStatsFromSaveData(saveData);
            PlayerStats.Instance.transform.position = new Vector3(saveData.playerPosX, saveData.playerPosY, PlayerStats.Instance.transform.position.z);
        }

        // 3. World resources (ResourceNode) - matched by persistent GUID / position / legacy id
        ApplyResourceNodes(saveData);

        // 4. Farmland: planted crops + tilled / watered soil
        CropManager.Instance?.LoadFrom(saveData);

        // 5. Inventory (hotbar and backpack).
        //    When the ItemDatabase is null, InventoryManager keeps the current
        //    inventory instead of wiping it.
        if (InventoryManager.Instance != null)
        {
            InventoryManager.Instance.LoadInventoryFromSave(saveData.savedInventory, saveData.activeQuickbarIndex, ItemDatabase.Instance);
        }

        // 6. Ground items (ItemPickup)
        ApplyGroundItems(saveData);

        // 7. Interior rooms: painted floors, 1x2 wallpapers, and placed furniture/decor (incl. chest items)
        ApplyInteriorRooms(saveData);

        // 8. NPC & Shop states (v5)
        ApplyNpcStates(saveData);
        ShopUI shopUI = ShopUI.Instance ?? Object.FindAnyObjectByType<ShopUI>(FindObjectsInactive.Include);
        shopUI?.LoadFrom(saveData);

        // 9. Outdoor placed objects & chest inventories (v5)
        ApplyOutdoorObjects(saveData);

        // 10. Encyclopedia discoveries & unlocked recipes (v5) + Quests (v6)
        CraftingManager.GetOrCreateInstance().LoadFrom(saveData);
        EncyclopediaManager.GetOrCreateInstance().LoadFrom(saveData);
        QuestManager.GetOrCreateInstance().LoadFrom(saveData);
        ApplyOpenedChests(saveData);
        ApplyIcePuzzleProgress(saveData);
        ApplyWorldStorageChests(saveData);

        // 9. Camera & Interior sync: ensure active camera matches interior/exterior position
        SynchronizeInteriorCamera(saveData);

#if UNITY_EDITOR
        Debug.Log($"[SaveManager] Slot {slotIndex} verileri başarıyla sahneye uygulandı!");
#endif
        return true;
    }

    /// <summary>
    /// Restores every resource node in the scene from the saved records. Nodes
    /// without a matching record keep their authored state.
    /// </summary>
    private static void ApplyResourceNodes(SaveData saveData)
    {
        if (saveData.savedNodes == null || saveData.savedNodes.Count == 0) return;

        ResourceNode[] sceneNodes = Object.FindObjectsByType<ResourceNode>(FindObjectsInactive.Exclude);

        foreach (ResourceNode node in sceneNodes)
        {
            if (node == null) continue;

            ResourceNodeSaveData matched = FindNodeData(node, saveData.savedNodes);
            if (matched == null) continue;

            node.LoadStateFromSaveData(matched.isHarvested, matched.currentHitPoints, matched.daysPassedSinceHarvest, matched.growthStage);
        }
    }

    /// <summary>
    /// Matches a scene node to its saved record: by POSITION first, then by the
    /// stable node id.
    ///
    /// Position wins because instances of the same prefab share the prefab's
    /// nodeId field but always differ in position. The id match is the fallback
    /// that still finds the record of a node which was moved in the scene.
    /// </summary>
    private static ResourceNodeSaveData FindNodeData(ResourceNode node, List<ResourceNodeSaveData> savedNodes)
    {
        // 1. Priority: persistent unique nodeGuid (unaffected by scene reordering or moves).
        string guid = node.NodeGuid;
        if (!string.IsNullOrEmpty(guid))
        {
            ResourceNodeSaveData byGuid = savedNodes.Find(saved => saved != null && saved.nodeId == guid);
            if (byGuid != null) return byGuid;
        }

        // 2. Backward compatibility: position-based matching for legacy saves.
        Vector2 nodePos = node.transform.position;
        ResourceNodeSaveData byPosition = savedNodes.Find(saved =>
            saved != null && Vector2.Distance(nodePos, new Vector2(saved.posX, saved.posY)) < 0.1f);
        if (byPosition != null) return byPosition;

        // 3. Fallback: formatted NodeId, position-based id, and culture-specific legacy id.
        node.EnsureNodeId();
        string nodeId = node.NodeId;
        if (!string.IsNullOrEmpty(nodeId))
        {
            ResourceNodeSaveData byId = savedNodes.Find(saved => saved != null && saved.nodeId == nodeId);
            if (byId != null) return byId;
        }

        string posFallbackId = node.PositionFallbackId;
        if (!string.IsNullOrEmpty(posFallbackId) && posFallbackId != nodeId)
        {
            ResourceNodeSaveData byPosId = savedNodes.Find(saved => saved != null && saved.nodeId == posFallbackId);
            if (byPosId != null) return byPosId;
        }

        string legacyNodeId = node.LegacyNodeId;
        if (string.IsNullOrEmpty(legacyNodeId) || legacyNodeId == nodeId) return null;

        return savedNodes.Find(saved => saved != null && saved.nodeId == legacyNodeId);
    }

    /// <summary>
    /// Recreates the ground items stored in the save file.
    /// </summary>
    private void ApplyGroundItems(SaveData saveData)
    {
        // No ground items in the save at all: clear the scene and stop.
        if (saveData.savedGroundItems == null || saveData.savedGroundItems.Count == 0)
        {
            ClearGroundItems();
            return;
        }

        // S3: the old code destroyed the existing ground items FIRST and only
        // then checked the prefab and the database. If either was missing, every
        // item the player had dropped was lost. Validation now happens BEFORE
        // anything is deleted.
        if (itemPickupPrefab == null)
        {
            itemPickupPrefab = Resources.Load<GameObject>("Prefabs/World/Prefab_Item")
                ?? Resources.Load<GameObject>("Prefab_Item");
        }

        if (itemPickupPrefab == null)
        {
            Debug.LogError("[SaveManager] 'itemPickupPrefab' atanmamış; yerdeki eşyalar geri getirilemedi " +
                           "(mevcut eşyalar korundu).");
            return;
        }

        ItemDatabase database = ItemDatabase.Instance;
        if (database == null)
        {
            Debug.LogError("[SaveManager] ItemDatabase bulunamadı; yerdeki eşyalar geri getirilemedi " +
                           "(mevcut eşyalar korundu).");
            return;
        }

        ClearGroundItems();

        foreach (GroundItemSaveData groundData in saveData.savedGroundItems)
        {
            // An entry is unusable only when it carries neither an id nor a
            // legacy name (saves from before R3 store no id).
            if (groundData == null) continue;
            if (string.IsNullOrEmpty(groundData.itemId) && string.IsNullOrEmpty(groundData.itemName)) continue;

            // R3: resolve through the stable id first, then fall back to the
            // legacy name written by saves created before item ids existed.
            // Resolve() already reported the failure, so just skip the entry.
            ItemData item = database.Resolve(groundData.itemId, groundData.itemName);
            if (item == null)
            {
                continue;
            }

            Vector3 spawnPos = new Vector3(groundData.posX, groundData.posY, 0f);
            GameObject spawnedObj = Instantiate(itemPickupPrefab, spawnPos, Quaternion.identity);
            ItemPickup pickup = spawnedObj.GetComponent<ItemPickup>();
            if (pickup != null)
            {
                pickup.Setup(item, Mathf.Max(1, groundData.count));
            }
        }
    }

    /// <summary>
    /// Destroys every ItemPickup currently in the scene. Used before ground
    /// items are recreated, so the saved state fully replaces the live one.
    /// </summary>
    private static void ClearGroundItems()
    {
        ItemPickup[] existingItems = Object.FindObjectsByType<ItemPickup>(FindObjectsInactive.Include);
        foreach (ItemPickup item in existingItems)
        {
            if (item == null) continue;
            item.CancelMagnetPull();
            item.enabled = false;
            Destroy(item.gameObject);
        }
    }

    private bool isLoadingInProgress;

    /// <summary>
    /// Loads the requested save slot behind a smooth LoadingScreenUI transition,
    /// clearing active ground pickups and letting camera/tilemap bounds settle.
    /// </summary>
    public bool LoadGame(int slotIndex)
    {
        if (isLoadingInProgress) return false;

        SaveData preview = LoadSaveData(slotIndex);
        if (preview == null || preview.isEmpty || preview.saveVersion > SaveData.CurrentVersion)
        {
            return ApplySaveData(slotIndex);
        }

        ActiveSaveSlot = slotIndex;

        if (Application.isPlaying)
        {
            StartCoroutine(LoadGameRoutine(slotIndex));
            return true;
        }

        return ApplySaveData(slotIndex);
    }

    private System.Collections.IEnumerator LoadGameRoutine(int slotIndex)
    {
        isLoadingInProgress = true;

        LoadingScreenUI loadingUI = LoadingScreenUI.GetOrCreate();
        string loadingMessage = LocalizationManager.Get("ui.loading.loading_game");
        yield return loadingUI.FadeIn(loadingMessage, 0.2f);

        loadingUI.SetStatus(loadingMessage, 0.65f);
        ClearGroundItems();
        ApplySaveData(slotIndex);

        yield return null;
        yield return null;

        yield return loadingUI.FadeOut(0.25f);
        isLoadingInProgress = false;
    }

    /// <summary>
    /// Collects the current state of every system into a fresh SaveData and
    /// writes it to the slot. Steps mirror the load order in ApplySaveData.
    /// </summary>
    public bool SaveGame(int slotIndex)
    {
        ActiveSaveSlot = slotIndex;

        SaveData saveData = new SaveData
        {
            slotIndex = slotIndex,
            isEmpty = false,
            saveVersion = SaveData.CurrentVersion,
            saveTimestamp = System.DateTime.Now.ToString("dd.MM.yyyy - HH:mm"),
        };

        // 1. Time and date
        if (TimeManager.Instance != null)
        {
            saveData.day = TimeManager.Instance.Day;
            saveData.month = TimeManager.Instance.Month;
            saveData.totalDays = TimeManager.Instance.TotalDays;
            saveData.hour = TimeManager.Instance.Hour;
            saveData.minute = TimeManager.Instance.Minute;
            bool pausedOnlyByUI = UIWindowStack.HasAnyOpenWindow();
            saveData.isTimeStopped = !pausedOnlyByUI && TimeManager.Instance.IsTimeStopped;
        }

        // 1b. Weather state (v5)
        WeatherManager.Instance?.SaveTo(saveData);

        // 2. Player
        if (PlayerStats.Instance != null)
        {
            saveData.gold = PlayerStats.Instance.CurrentGold;
            saveData.currentEnergy = PlayerStats.Instance.CurrentEnergy;
            saveData.maxEnergy = PlayerStats.Instance.MaxEnergy;
            saveData.playerPosX = PlayerStats.Instance.transform.position.x;
            saveData.playerPosY = PlayerStats.Instance.transform.position.y;
        }

        // 3. Trees and rocks (position + stable identity are both written - S6)
        saveData.savedNodes.Clear();
        ResourceNode[] allNodes = Object.FindObjectsByType<ResourceNode>(FindObjectsInactive.Exclude);
        foreach (ResourceNode node in allNodes)
        {
            if (node == null) continue;

            node.EnsureNodeId();

            saveData.savedNodes.Add(new ResourceNodeSaveData
            {
                nodeId = node.NodeId,
                posX = node.transform.position.x,
                posY = node.transform.position.y,
                isHarvested = node.IsHarvested,
                currentHitPoints = node.CurrentHitPoints,
                daysPassedSinceHarvest = node.DaysPassedSinceHarvest,
                growthStage = node.GrowthStage
            });
        }

        // 4. Farmland: planted crops + tilled / watered soil
        CropManager.Instance?.SaveTo(saveData);

        // 5. Inventory
        if (InventoryManager.Instance != null)
        {
            saveData.activeQuickbarIndex = InventoryManager.Instance.activeSlotIndex;
            saveData.savedInventory = InventoryManager.Instance.GetInventorySaveData();
        }

        // 6. Ground items
        saveData.savedGroundItems.Clear();
        ItemPickup[] groundItems = Object.FindObjectsByType<ItemPickup>(FindObjectsInactive.Exclude);
        foreach (ItemPickup pickup in groundItems)
        {
            if (pickup != null && pickup.itemData != null)
            {
                saveData.savedGroundItems.Add(new GroundItemSaveData
                {
                    // Stable id first; the asset name is kept as a legacy
                    // fallback so older builds can still read this file.
                    itemId = pickup.itemData.GetStableId(),
                    itemName = pickup.itemData.name,
                    count = pickup.count,
                    posX = pickup.transform.position.x,
                    posY = pickup.transform.position.y
                });
            }
        }

        // 7. Interior rooms & current room
        saveData.savedRooms.Clear();
        saveData.currentInteriorRoomId = null;

        Vector2 playerPos = (PlayerStats.Instance != null)
            ? (Vector2)PlayerStats.Instance.transform.position
            : Vector2.zero;

        for (int i = 0; i < EditableInteriorRoom.AllRooms.Count; i++)
        {
            var room = EditableInteriorRoom.AllRooms[i];
            if (room == null) continue;

            if (room.ContainsPoint(playerPos))
            {
                saveData.currentInteriorRoomId = room.RoomId;
            }

            saveData.savedRooms.Add(room.CaptureRoomState());
        }

        // 8. NPC & Shop states (v5)
        SaveNpcStates(saveData);
        ShopUI shopUI = ShopUI.Instance ?? Object.FindAnyObjectByType<ShopUI>(FindObjectsInactive.Include);
        shopUI?.SaveTo(saveData);

        // 9. Outdoor placed objects & chest inventories (v5)
        CaptureOutdoorObjects(saveData);

        // 10. Encyclopedia discoveries & unlocked recipes (v5) + Quests (v6)
        CraftingManager.GetOrCreateInstance().CaptureTo(saveData);
        EncyclopediaManager.GetOrCreateInstance().CaptureTo(saveData);
        QuestManager.GetOrCreateInstance().CaptureTo(saveData);
        CaptureOpenedChests(saveData);
        CaptureIcePuzzleProgress(saveData);
        CaptureWorldStorageChests(saveData);

        // 11. Active camera & confiner bounds hierarchy paths (v5)
        CaptureCameraState(saveData);

        return WriteSaveFile(slotIndex, saveData);
    }

    private void ApplyOpenedChests(SaveData saveData)
    {
        loadedOpenedChestIds.Clear();
        if (saveData != null && saveData.openedChestIds != null)
        {
            for (int i = 0; i < saveData.openedChestIds.Count; i++)
            {
                if (!string.IsNullOrEmpty(saveData.openedChestIds[i]))
                {
                    loadedOpenedChestIds.Add(saveData.openedChestIds[i]);
                }
            }
        }

        QuestChest[] chests = Object.FindObjectsByType<QuestChest>(FindObjectsInactive.Include);
        for (int i = 0; i < chests.Length; i++)
        {
            QuestChest chest = chests[i];
            if (chest == null || string.IsNullOrEmpty(chest.ChestId)) continue;
            if (loadedOpenedChestIds.Contains(chest.ChestId))
            {
                chest.ApplyOpenedStateImmediate();
            }
        }
    }

    private void CaptureOpenedChests(SaveData saveData)
    {
        if (saveData == null) return;
        if (saveData.openedChestIds == null) saveData.openedChestIds = new List<string>();
        saveData.openedChestIds.Clear();

        HashSet<string> unique = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        QuestChest[] chests = Object.FindObjectsByType<QuestChest>(FindObjectsInactive.Include);
        for (int i = 0; i < chests.Length; i++)
        {
            QuestChest chest = chests[i];
            if (chest == null || !chest.IsOpened || string.IsNullOrEmpty(chest.ChestId)) continue;
            if (unique.Add(chest.ChestId))
            {
                saveData.openedChestIds.Add(chest.ChestId);
            }
        }
    }

    private static void ApplyIcePuzzleProgress(SaveData saveData)
    {
        IcePuzzleController[] controllers = Object.FindObjectsByType<IcePuzzleController>(FindObjectsInactive.Include);
        QuestManager qm = QuestManager.Instance;

        for (int i = 0; i < controllers.Length; i++)
        {
            IcePuzzleController controller = controllers[i];
            if (controller == null) continue;

            if (qm != null && qm.IsPuzzleSolved(controller.PuzzleId))
            {
                controller.ApplySolvedStateImmediate();
                continue;
            }

            IcePuzzleProgressData match = null;
            if (saveData != null && saveData.inProgressIcePuzzles != null)
            {
                for (int j = 0; j < saveData.inProgressIcePuzzles.Count; j++)
                {
                    IcePuzzleProgressData entry = saveData.inProgressIcePuzzles[j];
                    if (entry != null && string.Equals(entry.puzzleId, controller.PuzzleId, System.StringComparison.OrdinalIgnoreCase))
                    {
                        match = entry;
                        break;
                    }
                }
            }

            controller.RestoreFromProgress(match);
        }
    }

    private static void CaptureIcePuzzleProgress(SaveData saveData)
    {
        if (saveData == null) return;
        if (saveData.inProgressIcePuzzles == null) saveData.inProgressIcePuzzles = new List<IcePuzzleProgressData>();
        saveData.inProgressIcePuzzles.Clear();

        IcePuzzleController[] controllers = Object.FindObjectsByType<IcePuzzleController>(FindObjectsInactive.Include);
        for (int i = 0; i < controllers.Length; i++)
        {
            IcePuzzleController controller = controllers[i];
            if (controller == null || controller.IsSolved) continue;

            saveData.inProgressIcePuzzles.Add(controller.CaptureProgress());
        }
    }

    private void ApplyWorldStorageChests(SaveData saveData)
    {
        loadedWorldStorages.Clear();
        if (saveData != null && saveData.savedWorldStorages != null)
        {
            for (int i = 0; i < saveData.savedWorldStorages.Count; i++)
            {
                SavedWorldStorageData entry = saveData.savedWorldStorages[i];
                if (entry == null || string.IsNullOrEmpty(entry.storageId)) continue;
                loadedWorldStorages[entry.storageId] = entry.storedItems ?? new List<InventorySlotSaveData>();
            }
        }

        WorldStorageChest[] chests = Object.FindObjectsByType<WorldStorageChest>(FindObjectsInactive.Include);
        for (int i = 0; i < chests.Length; i++)
        {
            WorldStorageChest chest = chests[i];
            if (chest == null || string.IsNullOrEmpty(chest.StorageId)) continue;

            if (loadedWorldStorages.TryGetValue(chest.StorageId, out List<InventorySlotSaveData> savedItems))
            {
                chest.RestoreStorageData(savedItems);
            }
            else
            {
                chest.PopulateInitialItems();
            }
        }
    }

    private static void CaptureWorldStorageChests(SaveData saveData)
    {
        if (saveData == null) return;
        if (saveData.savedWorldStorages == null) saveData.savedWorldStorages = new List<SavedWorldStorageData>();
        saveData.savedWorldStorages.Clear();

        WorldStorageChest[] chests = Object.FindObjectsByType<WorldStorageChest>(FindObjectsInactive.Include);
        for (int i = 0; i < chests.Length; i++)
        {
            WorldStorageChest chest = chests[i];
            if (chest == null || string.IsNullOrEmpty(chest.StorageId)) continue;

            saveData.savedWorldStorages.Add(new SavedWorldStorageData
            {
                storageId = chest.StorageId,
                storedItems = chest.CaptureStorageData()
            });
        }
    }

    private static void SaveNpcStates(SaveData saveData)
    {
        if (saveData.savedNpcs == null) saveData.savedNpcs = new List<SavedNpcState>();
        saveData.savedNpcs.Clear();

        MerchantNPC[] merchants = Object.FindObjectsByType<MerchantNPC>(FindObjectsInactive.Include);
        for (int i = 0; i < merchants.Length; i++)
        {
            if (merchants[i] == null) continue;
            saveData.savedNpcs.Add(merchants[i].CaptureState());
        }
    }

    private static void ApplyNpcStates(SaveData saveData)
    {
        MerchantNPC[] merchants = Object.FindObjectsByType<MerchantNPC>(FindObjectsInactive.Include);
        for (int i = 0; i < merchants.Length; i++)
        {
            MerchantNPC merchant = merchants[i];
            if (merchant == null) continue;

            SavedNpcState matched = saveData.savedNpcs != null
                ? saveData.savedNpcs.Find(s => s != null && s.npcId == merchant.NpcId)
                : null;

            merchant.ApplyState(matched);
        }
    }

    /// <summary>
    /// Atomic write: the JSON is written to a temporary file first and only
    /// then moved over the real one. If the game crashes or is closed mid-write,
    /// the previous good save stays intact; the old code wrote straight over the
    /// target and could leave a half-finished file behind.
    /// </summary>
    private bool WriteSaveFile(int slotIndex, SaveData saveData)
    {
#if UNITY_WEBGL
        try
        {
            string json = JsonUtility.ToJson(saveData, false);
            PlayerPrefs.SetString(GetWebGLSaveKey(slotIndex), json);
            PlayerPrefs.Save();

#if UNITY_EDITOR
            Debug.Log($"Game saved to WebGL slot {slotIndex} at {saveData.saveTimestamp}");
#endif

            if (Application.isPlaying && !isLoadingInProgress)
            {
                string savingMessage = LocalizationManager.Get("ui.loading.saving_game");
                LoadingScreenUI.GetOrCreate().ShowBriefSavingOverlay(savingMessage);
            }

            return true;
        }
        catch (System.Exception ex)
        {
            Debug.LogError($"[SaveManager] WebGL Slot {slotIndex} kaydedilemedi: {ex.Message}");
            return false;
        }
#else
        string filePath = GetSaveFilePath(slotIndex);
        string tempPath = filePath + ".tmp";
        string backupPath = GetBackupFilePath(slotIndex);

        try
        {
            string json = JsonUtility.ToJson(saveData, true);

            // 1. Write the whole document into a temporary sibling and force it
            //    to disk. Flush(true) flushes the OS buffers as well, so a crash
            //    or power loss cannot leave a truncated temp file behind.
            using (FileStream stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(json);
                writer.Flush();
                stream.Flush(true);
            }

            // 2. Swap it in atomically. File.Replace moves the current file to
            //    .bak in the same operation, so there is never a moment without a
            //    readable save. Deleting the target first (the old code) left a
            //    window in which the save existed nowhere.
            if (File.Exists(filePath))
            {
                try
                {
                    File.Replace(tempPath, filePath, backupPath, true);
                }
                catch (System.Exception ex) when (ex is System.PlatformNotSupportedException || ex is IOException)
                {
                    // Not every platform / file system implements Replace.
                    // netstandard2.1 has no File.Move(source, destination,
                    // overwrite) overload, so the copy-over-and-delete pair is
                    // the closest safe equivalent.
                    File.Copy(tempPath, filePath, true);
                    File.Delete(tempPath);
                }
            }
            else
            {
                File.Move(tempPath, filePath);
            }

#if UNITY_EDITOR
            Debug.Log($"Game saved to slot {slotIndex} at {saveData.saveTimestamp}");
#endif

            if (Application.isPlaying && !isLoadingInProgress)
            {
                string savingMessage = LocalizationManager.Get("ui.loading.saving_game");
                LoadingScreenUI.GetOrCreate().ShowBriefSavingOverlay(savingMessage);
            }

            return true;
        }
        catch (System.Exception ex)
        {
            Debug.LogError($"[SaveManager] Slot {slotIndex} kaydedilemedi: {ex.Message}");

            // Remove the half-written temporary file.
            try { if (File.Exists(tempPath)) File.Delete(tempPath); }
            catch { /* ignore: cleanup is best effort */ }

            return false;
        }
#endif
    }

    /// <summary>
    /// Deletes one save slot. Returns false when the file did not exist or could
    /// not be removed.
    /// </summary>
    public bool DeleteSaveFile(int slotIndex)
    {
#if UNITY_WEBGL
        string key = GetWebGLSaveKey(slotIndex);
        bool existed = PlayerPrefs.HasKey(key);
        if (existed)
        {
            PlayerPrefs.DeleteKey(key);
            PlayerPrefs.Save();
        }
        return existed;
#else
        string filePath = GetSaveFilePath(slotIndex);
        string backupPath = GetBackupFilePath(slotIndex);
        string tempPath = filePath + ".tmp";

        // A slot counts as present when EITHER the save or its backup exists,
        // because LoadSaveData recovers the backup.
        bool existed = File.Exists(filePath) || File.Exists(backupPath);

        try
        {
            if (File.Exists(filePath)) File.Delete(filePath);
        }
        catch (System.Exception ex)
        {
            Debug.LogError($"Failed to delete save file for slot {slotIndex}: {ex.Message}");
            return false;
        }

        // The backup MUST be deleted too: otherwise the next load would
        // "recover" the save the player just deleted.
        try
        {
            if (File.Exists(backupPath)) File.Delete(backupPath);
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning($"[SaveManager] Slot {slotIndex} yedek dosyalari silinemedi: {ex.Message}");
        }

        return existed;
#endif
    }

    /// <summary>
    /// Restores all EditableInteriorRoom instances in the scene to their saved states.
    /// </summary>
    private static void ApplyInteriorRooms(SaveData saveData)
    {
        ItemDatabase database = ItemDatabase.Instance;

        for (int i = 0; i < EditableInteriorRoom.AllRooms.Count; i++)
        {
            var room = EditableInteriorRoom.AllRooms[i];
            if (room == null) continue;

            SavedInteriorRoomData roomData = null;
            if (saveData.savedRooms != null)
            {
                roomData = saveData.savedRooms.Find(r => r != null && r.roomId == room.RoomId);
            }

            room.RestoreRoomState(roomData, database);
        }
    }

    /// <summary>
    /// Synchronizes CM_Interior and CM_Exterior camera priorities and positions immediately on load
    /// so the active camera matches whether the player spawned indoors or outdoors.
    /// </summary>
    private static void SynchronizeInteriorCamera(SaveData saveData)
    {
        Vector2 playerPos = (PlayerStats.Instance != null)
            ? (Vector2)PlayerStats.Instance.transform.position
            : new Vector2(saveData.playerPosX, saveData.playerPosY);

        SynchronizeInteriorCameraForPosition(playerPos, saveData.currentInteriorRoomId, saveData.activeCameraHierarchyPath, saveData.activeCameraBorderHierarchyPath);
    }

    /// <summary>
    /// Immediately syncs CM_Interior and CM_Exterior camera priorities and positions for the given world
    /// coordinates and optional room ID. Used on save load and 02:00 fainting teleports.
    /// </summary>
    public static void SynchronizeInteriorCameraForPosition(Vector2 playerPos, string preferredRoomId = null, string preferredCameraPath = null, string preferredCameraBorderPath = null)
    {
        EditableInteriorRoom targetRoom = null;

        if (!string.IsNullOrEmpty(preferredRoomId))
        {
            for (int i = 0; i < EditableInteriorRoom.AllRooms.Count; i++)
            {
                var room = EditableInteriorRoom.AllRooms[i];
                if (room != null && room.RoomId == preferredRoomId)
                {
                    targetRoom = room;
                    break;
                }
            }
        }

        // Fallback: check if player coordinates fall within any room bounds.
        if (targetRoom == null)
        {
            for (int i = 0; i < EditableInteriorRoom.AllRooms.Count; i++)
            {
                var room = EditableInteriorRoom.AllRooms[i];
                if (room != null && room.ContainsPoint(playerPos))
                {
                    targetRoom = room;
                    break;
                }
            }
        }

        CinemachineCamera[] allCams = Object.FindObjectsByType<CinemachineCamera>(FindObjectsInactive.Include);
        CinemachineCamera interiorCam = null;
        CinemachineCamera exteriorCam = null;

        if (targetRoom != null)
        {
            interiorCam = targetRoom.GetComponentInChildren<CinemachineCamera>(true);
        }

        foreach (var cam in allCams)
        {
            if (cam == null) continue;
            string camName = cam.gameObject.name.ToLowerInvariant();
            if (interiorCam == null && camName.Contains("interior"))
            {
                interiorCam = cam;
            }
            else if (camName.Contains("exterior"))
            {
                exteriorCam = cam;
            }
        }

        Transform playerTransform = PlayerStats.Instance != null ? PlayerStats.Instance.transform : null;

        if (targetRoom != null)
        {
            if (interiorCam != null)
            {
                Vector3 targetCamPos = new Vector3(playerPos.x, playerPos.y, -10f);
                interiorCam.ForceCameraPosition(targetCamPos, interiorCam.transform.rotation);
                if (playerTransform != null)
                {
                    interiorCam.OnTargetObjectWarped(playerTransform, Vector3.zero);
                }
                interiorCam.PreviousStateIsValid = false;
                interiorCam.Priority = 20;
            }

            if (exteriorCam != null)
            {
                exteriorCam.Priority = 10;
            }

            if (InteriorBuildController.Instance != null)
            {
                InteriorBuildController.Instance.SetCurrentRoom(targetRoom);
            }

#if UNITY_EDITOR
            Debug.Log($"[SaveManager] Oyuncu iç mekanda ({targetRoom.RoomId}) yüklendi. CM_Interior (Priority 20) aktif.");
#endif
        }
        else
        {
            // General camera & confiner border restoration (works for Village, Building_Door_Portal interiors, and Farm)
            CinemachineCamera restoredCam = null;
            if (!string.IsNullOrEmpty(preferredCameraPath))
            {
                Transform camT = FindTransformByHierarchyPath(preferredCameraPath);
                if (camT != null) restoredCam = camT.GetComponent<CinemachineCamera>();
            }
            if (restoredCam == null)
            {
                restoredCam = exteriorCam != null ? exteriorCam : FindHighestPriorityCamera(allCams);
            }

            Collider2D restoredBounds = null;
            if (!string.IsNullOrEmpty(preferredCameraBorderPath))
            {
                Transform boundsT = FindTransformByHierarchyPath(preferredCameraBorderPath);
                if (boundsT != null) restoredBounds = boundsT.GetComponent<Collider2D>();
            }
            if (restoredBounds == null)
            {
                restoredBounds = FindCameraBorderContainingPoint(playerPos);
            }

            if (restoredCam != null)
            {
                for (int i = 0; i < allCams.Length; i++)
                {
                    if (allCams[i] != null && allCams[i] != restoredCam)
                    {
                        allCams[i].Priority = 10;
                    }
                }

                if (restoredBounds != null)
                {
                    ActivateHierarchyToTarget(restoredBounds.transform);
                    restoredBounds.enabled = true;
                    if (restoredCam.TryGetComponent(out CinemachineConfiner2D confiner))
                    {
                        confiner.BoundingShape2D = restoredBounds;
                        confiner.InvalidateBoundingShapeCache();
                    }
                }

                Vector3 targetCamPos = new Vector3(playerPos.x, playerPos.y, -10f);
                restoredCam.ForceCameraPosition(targetCamPos, restoredCam.transform.rotation);
                if (playerTransform != null)
                {
                    restoredCam.OnTargetObjectWarped(playerTransform, Vector3.zero);
                }
                restoredCam.PreviousStateIsValid = false;
                restoredCam.Priority = 20;
            }

            if (InteriorBuildController.Instance != null)
            {
                InteriorBuildController.Instance.SetCurrentRoom(null);
            }

            CameraFeelController feel = CameraFeelController.Instance ?? Object.FindAnyObjectByType<CameraFeelController>(FindObjectsInactive.Include);
            feel?.ApplyNow();
        }

        WeatherVFXController.Instance?.SetIndoors(targetRoom != null);
    }

    private static void CaptureCameraState(SaveData saveData)
    {
        if (saveData == null) return;

        CinemachineCamera activeCam = null;
        CinemachineBrain brain = CinemachineBrain.GetActiveBrain(0);
        if (brain != null && brain.ActiveVirtualCamera is CinemachineCamera liveCam)
        {
            activeCam = liveCam;
        }
        if (activeCam == null)
        {
            CinemachineCamera[] allCams = Object.FindObjectsByType<CinemachineCamera>(FindObjectsInactive.Exclude);
            activeCam = FindHighestPriorityCamera(allCams);
        }

        saveData.activeCameraHierarchyPath = activeCam != null ? GetHierarchyPath(activeCam.transform) : string.Empty;

        Collider2D activeBounds = null;
        if (activeCam != null && activeCam.TryGetComponent(out CinemachineConfiner2D confiner))
        {
            activeBounds = confiner.BoundingShape2D;
        }
        saveData.activeCameraBorderHierarchyPath = activeBounds != null ? GetHierarchyPath(activeBounds.transform) : string.Empty;
    }

    private static CinemachineCamera FindHighestPriorityCamera(CinemachineCamera[] cams)
    {
        if (cams == null) return null;
        CinemachineCamera best = null;
        int bestPriority = int.MinValue;
        for (int i = 0; i < cams.Length; i++)
        {
            CinemachineCamera c = cams[i];
            if (c != null && c.Priority >= bestPriority)
            {
                bestPriority = c.Priority;
                best = c;
            }
        }
        return best;
    }

    private static Collider2D FindCameraBorderContainingPoint(Vector2 worldPos)
    {
        Collider2D[] allCols = Object.FindObjectsByType<Collider2D>(FindObjectsInactive.Include);
        Collider2D best = null;
        float bestArea = float.MaxValue;

        for (int i = 0; i < allCols.Length; i++)
        {
            Collider2D col = allCols[i];
            if (col == null || !col.isTrigger) continue;
            if (col.GetComponent<ProtectedZone>() != null) continue;

            string n = col.gameObject.name;
            if (!n.Contains("Border") && !n.Contains("CameraBounds")) continue;

            bool wasEnabled = col.enabled;
            col.enabled = true;
            bool contains = col.OverlapPoint(worldPos);
            col.enabled = wasEnabled;

            if (contains)
            {
                float area = col.bounds.size.x * col.bounds.size.y;
                if (area < bestArea)
                {
                    bestArea = area;
                    best = col;
                }
            }
        }
        return best;
    }

    private static string GetHierarchyPath(Transform target)
    {
        if (target == null) return string.Empty;
        string path = target.name;
        Transform current = target.parent;
        while (current != null)
        {
            path = $"{current.name}/{path}";
            current = current.parent;
        }
        return path;
    }

    private static void ActivateHierarchyToTarget(Transform target)
    {
        if (target == null || target.gameObject.activeInHierarchy) return;

        Transform current = target;
        while (current != null)
        {
            if (!current.gameObject.activeSelf)
            {
                current.gameObject.SetActive(true);
            }
            current = current.parent;
        }
    }

    private static Transform FindTransformByHierarchyPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;

        string[] parts = path.Split('/');
        if (parts.Length == 0) return null;

        UnityEngine.SceneManagement.Scene activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if (!activeScene.IsValid()) return null;

        GameObject[] roots = activeScene.GetRootGameObjects();
        for (int r = 0; r < roots.Length; r++)
        {
            if (roots[r] == null || roots[r].name != parts[0]) continue;
            Transform curr = roots[r].transform;
            bool matched = true;
            for (int p = 1; p < parts.Length; p++)
            {
                curr = curr.Find(parts[p]);
                if (curr == null)
                {
                    matched = false;
                    break;
                }
            }
            if (matched && curr != null) return curr;
        }
        return null;
    }

    private static void CaptureOutdoorObjects(SaveData saveData)
    {
        saveData.placedOutdoorObjects.Clear();
        if (saveData.machineStates == null) saveData.machineStates = new List<MachineStateData>();
        saveData.machineStates.Clear();

        for (int i = 0; i < PlacedOutdoorObject.AllOutdoorObjects.Count; i++)
        {
            PlacedOutdoorObject obj = PlacedOutdoorObject.AllOutdoorObjects[i];
            if (obj == null || obj.SourceItem == null) continue;

            saveData.placedOutdoorObjects.Add(new PlacedOutdoorObjectData
            {
                guid = obj.Guid,
                itemId = obj.SourceItem.GetStableId(),
                itemName = obj.SourceItem.name,
                cellX = obj.Cell.x,
                cellY = obj.Cell.y,
                rotationIndex = obj.RotationIndex,
                storageId = obj.StorageId,
                storedItems = obj.CaptureStorageData()
            });

            FurnaceMachine furnace = obj.GetComponent<FurnaceMachine>();
            if (furnace != null)
            {
                saveData.machineStates.Add(furnace.CaptureState());
            }
        }
    }

    private static void ApplyOutdoorObjects(SaveData saveData)
    {
        for (int i = PlacedOutdoorObject.AllOutdoorObjects.Count - 1; i >= 0; i--)
        {
            PlacedOutdoorObject existing = PlacedOutdoorObject.AllOutdoorObjects[i];
            if (existing != null) Object.Destroy(existing.gameObject);
        }

        if (saveData.placedOutdoorObjects == null || saveData.placedOutdoorObjects.Count == 0) return;

        ItemDatabase database = ItemDatabase.Instance;
        if (database == null) return;

        PlayerInteraction interaction = Object.FindAnyObjectByType<PlayerInteraction>();
        if (interaction == null || interaction.GroundTilemap == null) return;

        OutdoorPlacementController controller = OutdoorPlacementController.GetOrCreateInstance();
        for (int i = 0; i < saveData.placedOutdoorObjects.Count; i++)
        {
            PlacedOutdoorObjectData entry = saveData.placedOutdoorObjects[i];
            if (entry == null) continue;

            ItemData item = database.Resolve(entry.itemId, entry.itemName);
            if (item == null) continue;

            Vector3Int cell = new Vector3Int(entry.cellX, entry.cellY, 0);
            PlacedOutdoorObject spawned = controller.SpawnOutdoorObject(
                item,
                cell,
                interaction.GroundTilemap,
                entry.rotationIndex,
                entry.guid,
                entry.storageId);

            if (spawned != null && entry.storedItems != null && entry.storedItems.Count > 0)
            {
                spawned.RestoreStorageData(entry.storedItems, database);
            }

            if (spawned != null && saveData.machineStates != null)
            {
                FurnaceMachine furnace = spawned.GetComponent<FurnaceMachine>();
                if (furnace != null)
                {
                    MachineStateData machineData = saveData.machineStates.Find(m => m != null && m.machineGuid == entry.guid);
                    if (machineData != null)
                    {
                        furnace.RestoreState(machineData, database);
                    }
                }
            }
        }

        PlacedFence.RefreshAllFences();
    }
}

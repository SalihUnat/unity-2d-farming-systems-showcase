// =============================================================================
// SaveData.cs
// -----------------------------------------------------------------------------
// Plain, serialisable data model for one save slot. Everything here is written
// to / read from JSON by SaveManager using UnityEngine.JsonUtility.
//
// IMPORTANT - JsonUtility limitations:
//   * It does NOT run field initialisers or constructors. Any field that is
//     missing from the JSON comes back as 0 / false / null, which is why
//     RepairAfterLoad() exists and must be called after every
//     load.
//   * It cannot serialise polymorphic or interface-typed members, so each entry
//     is a small concrete class with primitive fields only.
//
// ITEM IDENTITY:
//   Every item reference stores BOTH a stable "itemId" (asset GUID) and the
//   legacy name. New saves are read through the id; saves written before the id
//   existed are still resolved through the name. SaveData.CurrentVersion is
//   bumped whenever the on-disk shape changes.
// =============================================================================

using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// One occupied inventory slot. Empty slots are simply not written, so the
/// slot index is stored explicitly to survive a resize of the arrays.
/// </summary>
[System.Serializable]
public class InventorySlotSaveData
{
    public int slotIndex;

    // true  -> the entry belongs to InventoryManager.hotbarSlots
    // false -> the entry belongs to InventoryManager.inventorySlots (backpack)
    public bool isHotbar;

    // Stable item id (asset GUID, see ItemData.GetStableId). Preferred on load.
    public string itemId;

    // Legacy identifier: asset file name or display name. Still written so old
    // and new build versions can read the same file, and used as the fallback
    // when itemId is missing or no longer resolves.
    public string itemName;

    public int count;
}

/// <summary>
/// One ItemPickup lying on the ground: which item, how many, and where.
/// </summary>
[System.Serializable]
public class GroundItemSaveData
{
    // Stable item id first, legacy name as the fallback.
    public string itemId;
    public string itemName;

    public int count;
    public float posX;
    public float posY;
}

/// <summary>
/// One harvestable world node (tree, rock, ...): its state and regrowth timer.
/// </summary>
[System.Serializable]
public class ResourceNodeSaveData
{
    // Stable identity: keeps a node matched to its record even if scene objects
    // are reordered or duplicated. When empty (older saves) SaveManager falls
    // back to matching by position.
    public string nodeId;

    public float posX;
    public float posY;
    public bool isHarvested;
    public int currentHitPoints;
    public int daysPassedSinceHarvest;
    public int growthStage = -1;
}

/// <summary>
/// One planted crop: which seed it came from, its growth stage and its rot
/// state. The seed is referenced by stable id with the legacy name as fallback.
/// </summary>
[System.Serializable]
public class CropSaveData
{
    public int cellX;
    public int cellY;

    // Stable seed id (ItemData.GetStableId), preferred on load.
    public string seedId;

    // Legacy fallback: the seed asset file / display name.
    public string seedName;

    public int currentStage;
    public int daysInCurrentStage;
    public int unWateredDays;
    public int unHarvestedDays;
    public bool isRotten;
    public int rotType;   // CropRotType (0 = Withered, 1 = Rotten)
    public bool isRegrowing;
    public int regrowthDaysRemaining;
}

/// <summary>
/// A single tilemap cell (tilled soil / watered soil). Only occupied cells are
/// saved, so the list is usually much smaller than the tilemap bounds.
/// </summary>
[System.Serializable]
public class TileCellSaveData
{
    public int cellX;
    public int cellY;
}

/// <summary>
/// Painted floor tile or wall column record (cell/anchorCell, itemId, variationIndex).
/// </summary>
[System.Serializable]
public class SavedTileEntry
{
    public Vector3Int cell;
    public string itemId;
    public string itemName;
    public int variationIndex;
}

/// <summary>
/// Placed furniture or decoration object record within an interior room.
/// </summary>
[System.Serializable]
public class SavedPlacedObjectEntry
{
    public string itemId;
    public string itemName;
    public Vector3 localPosition;
    public Quaternion localRotation;
    public int variationIndex;
    public Vector3Int baseCell;
    public int rotationIndex;
    public List<InventorySlotSaveData> storedItems = new List<InventorySlotSaveData>();
}

/// <summary>
/// Complete floor, wallpaper, and placed object state for a single interior room.
/// </summary>
[System.Serializable]
public class SavedInteriorRoomData
{
    public string roomId;
    public List<SavedTileEntry> floorTiles = new List<SavedTileEntry>();
    public List<SavedTileEntry> wallColumns = new List<SavedTileEntry>();
    public List<SavedPlacedObjectEntry> placedObjects = new List<SavedPlacedObjectEntry>();
}

/// <summary>
/// Persistent relationship and dialogue progression state for an NPC.
/// </summary>
[System.Serializable]
public class SavedNpcState
{
    public string npcId;
    public bool hasMet;
    public int dialogueStage;
}

/// <summary>
/// Daily purchase counter for a specific item in a shop.
/// </summary>
[System.Serializable]
public class SavedShopStockEntry
{
    public string itemId;
    public int purchasedCount;
}

/// <summary>
/// Daily stock and purchase records for a shop type.
/// </summary>
[System.Serializable]
public class SavedShopState
{
    public int shopType;
    public List<SavedShopStockEntry> dailyPurchases = new List<SavedShopStockEntry>();
}

/// <summary>
/// Player-placed outdoor object record (v5), including optional storage contents.
/// </summary>
[System.Serializable]
public class PlacedOutdoorObjectData
{
    public string guid;
    public string itemId;
    public string itemName;
    public int cellX;
    public int cellY;
    public int rotationIndex;
    public string storageId;
    public List<InventorySlotSaveData> storedItems = new List<InventorySlotSaveData>();
}

/// <summary>
/// Serializable machine inventory slot with an explicit per-slot capacity cap (e.g., max 100 ore).
/// </summary>
[System.Serializable]
public class MachineSlotData
{
    public string itemId;
    public int amount;
    public int maxCapacity = 100;

    public bool IsEmpty => string.IsNullOrEmpty(itemId) || amount <= 0;
    public int RemainingCapacity => Mathf.Max(0, maxCapacity - Mathf.Max(0, amount));
}

/// <summary>
/// Serializable state for a placed processing machine (e.g., Furnace) in SaveData v5.
/// </summary>
[System.Serializable]
public class MachineStateData
{
    public string machineGuid;
    public MachineSlotData inputSlot = new MachineSlotData();
    public MachineSlotData fuelSlot = new MachineSlotData();
    public MachineSlotData outputSlot = new MachineSlotData();
    public float remainingFuelTime;
    public float currentProcessProgress;
}

/// <summary>
/// Intermediate state of an unsolved Sliding Ice Puzzle (block positions and plate locks).
/// </summary>
[System.Serializable]
public class IcePuzzleProgressData
{
    public string puzzleId;
    public List<Vector3> blockPositions = new List<Vector3>();
    public List<bool> blockLockedStates = new List<bool>();
}

/// <summary>
/// Persistent contents of a scene-placed WorldStorageChest.
/// </summary>
[System.Serializable]
public class SavedWorldStorageData
{
    public string storageId;
    public List<InventorySlotSaveData> storedItems = new List<InventorySlotSaveData>();
}

[System.Serializable]
public class SavedQuestState
{
    public string questId;
    public int status;
    public List<int> progressCounts = new List<int>();
    public List<string> talkedNpcIds = new List<string>();
}

[System.Serializable]
public class SaveData
{
    // On-disk format version.
    //  1 = original file (no version field at all)
    //  2 = added isTimeStopped, crops/soil, resource node ids
    //  3 = stable item ids on inventory / ground items / crops
    //  4 = interior room decoration (floors, wallpapers, placed objects) and current room
    //  5 = weather persistence, NPC/shop states, chest storage items
    // Loading refuses files whose version is HIGHER than this value (see S5).
    //
    // MIGRATION RULE: when reading a field that was introduced in version N,
    // compare "saveVersion >= N" - never ">= CurrentVersion", or every future
    // bump would push already-migrated saves back onto the legacy code path.
    public const int CurrentVersion = 6;

    // Slot and timestamp information
    public int slotIndex;
    public string saveTimestamp;
    public bool isEmpty = true;
    public int saveVersion = CurrentVersion;

    // Time and date information
    public int day = 1;
    public int month = 1;
    public int totalDays = 1;
    public int hour = 8;
    public int minute = 0;

    // True when the clock stopped at the end of the day (midnight). This used
    // to be guessed from "hour >= 24"; it is now stored explicitly so a loaded
    // game keeps the same clock state.
    public bool isTimeStopped;

    // Player stats
    public int gold = 500;
    public float currentEnergy = 100f;
    public float maxEnergy = 100f;
    public float playerPosX;
    public float playerPosY;

    // World state: saved resource nodes
    public List<ResourceNodeSaveData> savedNodes = new List<ResourceNodeSaveData>();

    // World state: planted crops + tilled / watered soil cells
    public List<CropSaveData> savedCrops = new List<CropSaveData>();
    public List<TileCellSaveData> savedTilledSoil = new List<TileCellSaveData>();
    public List<TileCellSaveData> savedWateredSoil = new List<TileCellSaveData>();

    // Inventory state
    public int activeQuickbarIndex = 0;
    public List<InventorySlotSaveData> savedInventory = new List<InventorySlotSaveData>();
    public List<GroundItemSaveData> savedGroundItems = new List<GroundItemSaveData>();

    // Interior decoration and active room
    public string currentInteriorRoomId;
    public List<SavedInteriorRoomData> savedRooms = new List<SavedInteriorRoomData>();

    // Active camera and confiner border hierarchy paths (v5)
    public string activeCameraHierarchyPath = string.Empty;
    public string activeCameraBorderHierarchyPath = string.Empty;

    // Weather, NPC, and shop states (v5)
    public int currentWeather = 0;
    public int tomorrowWeather = 0;
    public List<SavedNpcState> savedNpcs = new List<SavedNpcState>();
    public List<SavedShopState> savedShops = new List<SavedShopState>();

    // World state: player-placed outdoor objects (v5)
    public List<PlacedOutdoorObjectData> placedOutdoorObjects = new List<PlacedOutdoorObjectData>();

    // World state: processing machine inventories and progress (v5)
    public List<MachineStateData> machineStates = new List<MachineStateData>();

    // Progression: discovered encyclopedia item IDs (v5)
    public List<string> discoveredItemIds = new List<string>();

    // Progression: unlocked crafting and multi-input machine recipe IDs (v5)
    public List<string> unlockedRecipeIds = new List<string>();
    public List<string> unlockedMachineRecipeIds = new List<string>();

    // Progression: active/completed quests and solved puzzles (v6)
    public List<SavedQuestState> quests = new List<SavedQuestState>();
    public List<string> solvedPuzzleIds = new List<string>();
    public List<string> openedChestIds = new List<string>();
    public List<IcePuzzleProgressData> inProgressIcePuzzles = new List<IcePuzzleProgressData>();
    public List<SavedWorldStorageData> savedWorldStorages = new List<SavedWorldStorageData>();

    /// <summary>
    /// Clamps every loaded value into a safe range and replaces null lists.
    /// Required because JsonUtility never runs the field initialisers above:
    /// a field absent from the JSON arrives as 0 / false / null, and a file
    /// written by an older version is missing whole fields (see S10, S11).
    /// Must be called by SaveManager right after deserialising.
    /// </summary>
    public void RepairAfterLoad()
    {
        if (day < 1) day = 1;
        if (day > 30) day = 30;
        if (month < 1) month = 1;
        if (totalDays < 1) totalDays = 1;
        if (hour < 0) hour = 0;
        if (hour > 23) hour = 23;
        if (minute < 0) minute = 0;
        if (minute > 59) minute = 59;

        if (maxEnergy < 1f) maxEnergy = 100f;
        currentEnergy = Mathf.Clamp(currentEnergy, 0f, maxEnergy);
        if (gold < 0) gold = 0;

        int maxWeatherIndex = System.Enum.GetValues(typeof(WeatherType)).Length - 1;
        currentWeather = Mathf.Clamp(currentWeather, 0, maxWeatherIndex);
        tomorrowWeather = Mathf.Clamp(tomorrowWeather, 0, maxWeatherIndex);

        if (savedNodes == null) savedNodes = new List<ResourceNodeSaveData>();
        if (savedCrops == null) savedCrops = new List<CropSaveData>();
        if (savedTilledSoil == null) savedTilledSoil = new List<TileCellSaveData>();
        if (savedWateredSoil == null) savedWateredSoil = new List<TileCellSaveData>();
        if (savedInventory == null) savedInventory = new List<InventorySlotSaveData>();
        if (savedGroundItems == null) savedGroundItems = new List<GroundItemSaveData>();
        if (savedRooms == null) savedRooms = new List<SavedInteriorRoomData>();
        if (activeCameraHierarchyPath == null) activeCameraHierarchyPath = string.Empty;
        if (activeCameraBorderHierarchyPath == null) activeCameraBorderHierarchyPath = string.Empty;
        if (savedNpcs == null) savedNpcs = new List<SavedNpcState>();
        if (savedShops == null) savedShops = new List<SavedShopState>();
        if (placedOutdoorObjects == null) placedOutdoorObjects = new List<PlacedOutdoorObjectData>();

        for (int i = 0; i < placedOutdoorObjects.Count; i++)
        {
            if (placedOutdoorObjects[i] != null && placedOutdoorObjects[i].storedItems == null)
            {
                placedOutdoorObjects[i].storedItems = new List<InventorySlotSaveData>();
            }
        }

        if (machineStates == null) machineStates = new List<MachineStateData>();
        if (discoveredItemIds == null) discoveredItemIds = new List<string>();
        if (unlockedRecipeIds == null) unlockedRecipeIds = new List<string>();
        if (unlockedMachineRecipeIds == null) unlockedMachineRecipeIds = new List<string>();
        if (quests == null) quests = new List<SavedQuestState>();
        if (solvedPuzzleIds == null) solvedPuzzleIds = new List<string>();
        if (openedChestIds == null) openedChestIds = new List<string>();
        if (inProgressIcePuzzles == null) inProgressIcePuzzles = new List<IcePuzzleProgressData>();
        for (int i = 0; i < inProgressIcePuzzles.Count; i++)
        {
            var p = inProgressIcePuzzles[i];
            if (p == null) continue;
            if (p.blockPositions == null) p.blockPositions = new List<Vector3>();
            if (p.blockLockedStates == null) p.blockLockedStates = new List<bool>();
        }
        if (savedWorldStorages == null) savedWorldStorages = new List<SavedWorldStorageData>();
        for (int i = 0; i < savedWorldStorages.Count; i++)
        {
            if (savedWorldStorages[i] != null && savedWorldStorages[i].storedItems == null)
            {
                savedWorldStorages[i].storedItems = new List<InventorySlotSaveData>();
            }
        }
        for (int i = 0; i < quests.Count; i++)
        {
            if (quests[i] != null)
            {
                if (quests[i].progressCounts == null)
                {
                    quests[i].progressCounts = new List<int>();
                }
                if (quests[i].talkedNpcIds == null)
                {
                    quests[i].talkedNpcIds = new List<string>();
                }
            }
        }
        for (int i = 0; i < machineStates.Count; i++)
        {
            var m = machineStates[i];
            if (m == null) continue;
            if (m.inputSlot == null) m.inputSlot = new MachineSlotData();
            if (m.fuelSlot == null) m.fuelSlot = new MachineSlotData();
            if (m.outputSlot == null) m.outputSlot = new MachineSlotData();
        }

        for (int i = 0; i < savedRooms.Count; i++)
        {
            var room = savedRooms[i];
            if (room == null) continue;
            if (room.floorTiles == null) room.floorTiles = new List<SavedTileEntry>();
            if (room.wallColumns == null) room.wallColumns = new List<SavedTileEntry>();
            if (room.placedObjects == null) room.placedObjects = new List<SavedPlacedObjectEntry>();

            for (int j = 0; j < room.placedObjects.Count; j++)
            {
                if (room.placedObjects[j] != null && room.placedObjects[j].storedItems == null)
                {
                    room.placedObjects[j].storedItems = new List<InventorySlotSaveData>();
                }
            }
        }

        for (int i = 0; i < savedShops.Count; i++)
        {
            if (savedShops[i] != null && savedShops[i].dailyPurchases == null)
            {
                savedShops[i].dailyPurchases = new List<SavedShopStockEntry>();
            }
        }
    }
}


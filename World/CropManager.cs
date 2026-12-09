// =============================================================================
// CropManager.cs
// -----------------------------------------------------------------------------
// Owns everything that happens to a planted crop: growth, withering, rotting
// and harvesting. Also persists the farm state (crops + tilled/watered soil).
//
// TWO CLASSES IN THIS FILE
//   * CropData    - plain runtime state of ONE plant (no Unity dependency).
//   * CropManager - the MonoBehaviour singleton that drives every CropData and
//                   writes the tiles into the tilemaps.
//
// GROWTH MODEL
//   growthStages[] on the seed defines how many stages a plant has; the LAST
//   entry is always the "ready to harvest" stage. A crop advances one stage per
//   day while its cell is watered, and dies after a few days without water or a
//   few days left unharvested. Rot visuals come from ItemData, not growthStages.
//
// SAVE FORMAT (R3)
//   Crops are saved with the seed's stable id plus the legacy name, so renaming
//   a seed asset no longer orphans planted crops in existing saves.
// =============================================================================

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// Runtime state of a single planted crop. Deliberately a plain class with no
/// Unity dependency: it is the data the save file round-trips.
/// </summary>
public class CropData
{
    public Vector3Int position;
    public ItemData seedData;
    public int currentStage;
    public int daysInCurrentStage;

    public int unWateredDays;
    public int unHarvestedDays;
    public bool isRotten;
    public bool isRegrowing;
    public int regrowthDaysRemaining;

    // Which kind of death this plant suffered (withered from thirst vs rotten
    // from not being harvested). Only meaningful while isRotten is true; the
    // value selects which ItemData sprite is drawn.
    public CropRotType rotType;

    // Fertilizer bonus: pushes the harvest quality weights (Silver/Gold) up.
    // No fertilizer item exists yet, so it stays 0 - but it is forwarded to
    // GetRandomQualityDrop instead of a hard-coded 0f, so the feature only needs
    // a data hook-up when fertilizer is added. (B8)
    public float fertilizerBonus;

    public CropData(Vector3Int pos, ItemData seed)
    {
        position = pos;
        seedData = seed;
        currentStage = 0;
        unWateredDays = 0;
        unHarvestedDays = 0;
        isRotten = false;
        isRegrowing = false;
        regrowthDaysRemaining = 0;
        rotType = CropRotType.Rotten;
        fertilizerBonus = 0f;
    }

    public bool IsReadyToHarvest => !isRotten && !isRegrowing && currentStage >= MaxGrowthStage;

    /// <summary>
    /// Index of the final (harvestable) growth stage. It is derived from the
    /// seed's array instead of being hard-coded, so adding or removing an art
    /// stage to a seed needs no code change. Returns 0 when the array is
    /// missing/empty.
    /// </summary>
    public int MaxGrowthStage
    {
        get
        {
            if (seedData == null || seedData.growthStages == null || seedData.growthStages.Length == 0) return 0;

            return seedData.growthStages.Length - 1;
        }
    }
}
/// <summary>
/// Manages planted crop lifecycles (growth, withering, rotting, harvesting) and persists farm soil/crop state.
/// </summary>
public class CropManager : MonoBehaviour
{
    public static CropManager Instance { get; private set; }

    [Header("Tilemap References")]
    [SerializeField] private Tilemap cropTilemap;
    [SerializeField] private Tilemap wetTilemap;
    // Tilled / watered soil persistence (S2). This is the SAME tilemap
    // PlayerInteraction writes to; CropManager only reads it while saving, so
    // ownership stays with PlayerInteraction and the game logic is unaffected.
    [SerializeField] private Tilemap soilTilemap;
    [SerializeField] private TileBase soilTile;
    [SerializeField] private TileBase wetSoilTile;

    [Header("Prefabs")]
    [SerializeField] private GameObject itemPickupPrefab;

    // Every planted crop, keyed by tilemap cell so lookups are O(1).
    private Dictionary<Vector3Int, CropData> plantedCrops = new Dictionary<Vector3Int, CropData>();
    private readonly List<Vector3Int> cachedCropKeys = new List<Vector3Int>();

    // Rot visuals need a Tile instance, but sprites come from ItemData at
    // runtime. Each (seed, rot type) pair is converted once and cached here
    // instead of being rebuilt every in-game day.
    private Dictionary<(ItemData seedData, CropRotType rotType), TileBase> rottenTileCache =
        new Dictionary<(ItemData seedData, CropRotType rotType), TileBase>();
    private Dictionary<ItemData, TileBase> regrownTileCache =
        new Dictionary<ItemData, TileBase>();
    
    private void Awake()
    {
        // CropManager sits on its own object, so destroying a duplicate
        // COMPONENT is enough - destroying the whole gameObject would take any
        // other component on that object with it. (M5)
        if (Instance == null) Instance = this;
        else Destroy(this);
    }

    private void OnEnable()
    {
        TimeManager.OnDayChanged += OnDayChanged;
        TimeManager.OnSeasonChanged += OnSeasonChanged;
    }

    private void OnDisable()
    {
        TimeManager.OnDayChanged -= OnDayChanged;
        TimeManager.OnSeasonChanged -= OnSeasonChanged;
    }

    private void OnDestroy()
    {
        // Release the rot Tiles created at runtime so they do not leak.
        foreach (TileBase rottenTile in rottenTileCache.Values)
        {
            if (rottenTile == null) continue;

            if (Application.isPlaying) Destroy(rottenTile);
            else DestroyImmediate(rottenTile);
        }

        rottenTileCache.Clear();

        foreach (TileBase regrownTile in regrownTileCache.Values)
        {
            if (regrownTile == null) continue;

            if (Application.isPlaying) Destroy(regrownTile);
            else DestroyImmediate(regrownTile);
        }

        regrownTileCache.Clear();

        // The static reference must not survive the object: a reloaded scene
        // would otherwise resolve CropManager.Instance to a destroyed component.
        // (S15)
        if (Instance != this) return;

        Instance = null;
    }

    /// <summary>
    /// Records a newly planted crop. Called by PlayerInteraction right after the
    /// first growth-stage tile has been placed. Planting on a cell that already
    /// holds a crop is ignored, so an existing plant is never overwritten.
    /// </summary>
    public void RegisterCrop(Vector3Int cellPos, ItemData seedData)
    {
        if (!plantedCrops.ContainsKey(cellPos))
        {
            CropData newCrop = new CropData(cellPos, seedData);
            plantedCrops.Add(cellPos, newCrop);
            ApplyCropVisualOffset(cellPos);
        }
    }

    // How many days without watering - or left unharvested - before a plant dies.
    private const int DaysWithoutWaterBeforeRot = 2;
    private const int DaysUnharvestedBeforeRot = 2;

    private void OnDayChanged()
    {
        cachedCropKeys.Clear();
        foreach (Vector3Int key in plantedCrops.Keys)
        {
            cachedCropKeys.Add(key);
        }

        for (int i = 0; i < cachedCropKeys.Count; i++)
        {
            Vector3Int cellPos = cachedCropKeys[i];
            if (!plantedCrops.TryGetValue(cellPos, out CropData crop)) continue;

            if(crop.isRotten)
            {
                wetTilemap.SetTile(cellPos, null);
                continue;
            }

            int maxGrowthStage = crop.MaxGrowthStage;
            bool isWatered = wetTilemap.HasTile(cellPos);

            if (crop.isRegrowing)
            {
                if (isWatered)
                {
                    crop.unWateredDays = 0;
                    crop.regrowthDaysRemaining = Mathf.Max(0, crop.regrowthDaysRemaining - 1);
                    if (crop.regrowthDaysRemaining <= 0)
                    {
                        crop.isRegrowing = false;
                        crop.currentStage = maxGrowthStage;
                        crop.unHarvestedDays = 0;
                        cropTilemap.SetTile(cellPos, GetStageTile(crop.seedData, crop.currentStage));
                        ApplyCropVisualOffset(cellPos);
                    }
                }
                else
                {
                    crop.unWateredDays++;
                    if (crop.unWateredDays >= DaysWithoutWaterBeforeRot)
                    {
                        SetRotten(crop, cellPos, CropRotType.Withered);
                    }
                }
            }
            else if (crop.currentStage >= maxGrowthStage)
            {
                crop.unHarvestedDays++;

                if(crop.unHarvestedDays >= DaysUnharvestedBeforeRot)
                {
                    SetRotten(crop, cellPos, CropRotType.Rotten);
                }
            }

            else
            {
                if (isWatered)
                {
                    crop.unWateredDays = 0;
                    crop.daysInCurrentStage++;
                    while (crop.currentStage < maxGrowthStage &&
                           crop.daysInCurrentStage >= crop.seedData.GetStageDurationDays(crop.currentStage))
                    {
                        crop.daysInCurrentStage -= crop.seedData.GetStageDurationDays(crop.currentStage);
                        crop.currentStage++;
                    }
                    cropTilemap.SetTile(cellPos, GetStageTile(crop.seedData, crop.currentStage));
                    ApplyCropVisualOffset(cellPos);
                }
                else
                {
                    crop.unWateredDays++;

                    if(crop.unWateredDays >= DaysWithoutWaterBeforeRot)
                    {
                        SetRotten(crop, cellPos, CropRotType.Withered);
                    }
                }
            }

            wetTilemap.SetTile(cellPos, null);

        }

        // All watered soil dries out at the start of a new day, regardless of whether a crop is planted.
        if (wetTilemap != null)
        {
            wetTilemap.ClearAllTiles();
        }
    }

    private void OnSeasonChanged(SeasonType oldSeason, SeasonType newSeason)
    {
        cachedCropKeys.Clear();
        foreach (Vector3Int key in plantedCrops.Keys)
        {
            cachedCropKeys.Add(key);
        }

        for (int i = 0; i < cachedCropKeys.Count; i++)
        {
            Vector3Int cellPos = cachedCropKeys[i];
            if (!plantedCrops.TryGetValue(cellPos, out CropData crop) || crop == null || crop.isRotten) continue;
            if (crop.seedData != null && !crop.seedData.CanGrowInSeason(newSeason))
            {
                SetRotten(crop, cellPos, CropRotType.Rotten);
            }
        }
    }

    /// <summary>
    /// Kills a crop. The plant stays at its final growth stage; its visual comes
    /// from ItemData's rot sprites rather than from growthStages. rotType keeps
    /// the REASON (withered from thirst / rotted from neglect) so the correct
    /// sprite can be chosen.
    /// </summary>
    private void SetRotten(CropData crop, Vector3Int cellPos, CropRotType rotType)
    {
        crop.isRotten = true;
        crop.rotType = rotType;
        crop.currentStage = crop.MaxGrowthStage;

        TileBase rottenTile = GetRottenTile(crop.seedData, rotType);

        // A plant without a rot sprite simply keeps showing its final growth
        // stage.
        if (rottenTile == null) rottenTile = GetStageTile(crop.seedData, crop.currentStage);

        cropTilemap.SetTile(cellPos, rottenTile);
        ApplyCropVisualOffset(cellPos);
    }

    /// <summary>
    /// Converts a rot Sprite from ItemData into a Tile and caches it. A tilemap
    /// cannot take a Sprite directly, and building the Tile on every day change
    /// would allocate needlessly.
    /// </summary>
    private TileBase GetRottenTile(ItemData seedData, CropRotType rotType)
    {
        if (seedData == null) return null;

        Sprite rotSprite = seedData.GetRotSprite(rotType);
        if (rotSprite == null) return null;

        if (rottenTileCache.TryGetValue((seedData, rotType), out TileBase cachedTile)) return cachedTile;

        Tile rottenTile = ScriptableObject.CreateInstance<Tile>();
        rottenTile.sprite = rotSprite;
        rottenTile.colliderType = Tile.ColliderType.Sprite;

        rottenTileCache.Add((seedData, rotType), rottenTile);
        return rottenTile;
    }

    private TileBase GetRegrownTile(ItemData seedData)
    {
        if (seedData == null || seedData.regrownSprite == null) return null;

        if (regrownTileCache.TryGetValue(seedData, out TileBase cachedTile)) return cachedTile;

        Tile regrownTile = ScriptableObject.CreateInstance<Tile>();
        regrownTile.sprite = seedData.regrownSprite;
        regrownTile.colliderType = Tile.ColliderType.Sprite;

        regrownTileCache.Add(seedData, regrownTile);
        return regrownTile;
    }

    private TileBase GetStageTile(ItemData seedData, int stage)
    {
        if (seedData == null || seedData.growthStages == null) return null;
        if (stage < 0 || stage >= seedData.growthStages.Length) return null;

        return seedData.growthStages[stage];
    }

    /// <summary>
    /// Harvests the crop on the given cell. A rotted plant is simply cleared
    /// (no yield); a fully grown plant spawns its drops as ground items.
    /// Returns true when something was removed from the tilemap.
    /// </summary>
    public bool TryHarvestCrop(Vector3Int cellPos)
    {
        if (!plantedCrops.ContainsKey(cellPos)) return false;

        CropData crop = plantedCrops[cellPos];

        if (crop.isRotten)
        {
            plantedCrops.Remove(cellPos);
            cropTilemap.SetTile(cellPos, null);
            cropTilemap.SetTileFlags(cellPos, TileFlags.None);
            cropTilemap.SetTransformMatrix(cellPos, Matrix4x4.identity);
            ClearWateredAt(cellPos);
            RefreshAdjacentCropVisualOffsets(cellPos);
            return true;
        }

        if (crop.IsReadyToHarvest)
        {
            if (crop.seedData.possibleHarvestDrops != null && itemPickupPrefab != null)
            {
                int minYield = Mathf.Max(1, crop.seedData.minYield);
                int maxYield = Mathf.Max(minYield, crop.seedData.maxYield);
                int yieldCount = Random.Range(minYield, maxYield + 1);
                Vector3 spawnPos = cropTilemap.GetCellCenterWorld(cellPos);

                // The fertilizer bonus comes from the plant itself rather than a
                // hard-coded 0f. (B8)
                ItemData selectedHarvestItem = GetRandomQualityDrop(crop.seedData.possibleHarvestDrops, crop.fertilizerBonus);

                if(selectedHarvestItem != null && itemPickupPrefab != null)
                {
                    GameObject spawnedObject = Instantiate(itemPickupPrefab, spawnPos, Quaternion.identity);
                    ItemPickup pickup = spawnedObject.GetComponent<ItemPickup>();
                    if (pickup != null)
                    {
                        pickup.itemData = selectedHarvestItem;
                        pickup.count = yieldCount;
                    }
                    PlayerStats.Instance?.RecordCropHarvested(yieldCount);
                    QuestManager.Instance?.NotifyCropHarvested(selectedHarvestItem, yieldCount);
                } 
            }

            if (crop.seedData != null && crop.seedData.isRegrowable)
            {
                crop.isRegrowing = true;
                crop.regrowthDaysRemaining = Mathf.Max(1, crop.seedData.regrowthDays);
                crop.unWateredDays = 0;
                crop.unHarvestedDays = 0;

                TileBase regrownTile = GetRegrownTile(crop.seedData);
                if (regrownTile != null)
                {
                    cropTilemap.SetTile(cellPos, regrownTile);
                }
                ApplyCropVisualOffset(cellPos);
                ClearWateredAt(cellPos);
                return true;
            }

            plantedCrops.Remove(cellPos);
            cropTilemap.SetTile(cellPos, null);
            cropTilemap.SetTileFlags(cellPos, TileFlags.None);
            cropTilemap.SetTransformMatrix(cellPos, Matrix4x4.identity);
            ClearWateredAt(cellPos);
            RefreshAdjacentCropVisualOffsets(cellPos);
            return true;
        }
        return false;
    }

    // ===================== SAVE / LOAD (S2) =====================
    // Planted crops, tilled soil and watered soil used to be persisted nowhere:
    // after a save + load the field was completely empty and the player lost
    // every plant plus all the hoeing and watering work.

    /// <summary>
    /// Writes the farm state into the save data: every planted crop plus the
    /// occupied cells of the tilled and watered tilemaps.
    /// </summary>
    public void SaveTo(SaveData data)
    {
        if (data == null) return;

        data.savedCrops.Clear();
        foreach (var pair in plantedCrops)
        {
            CropData crop = pair.Value;
            if (crop == null || crop.seedData == null) continue;

            data.savedCrops.Add(new CropSaveData
            {
                cellX = pair.Key.x,
                cellY = pair.Key.y,
                // Stable seed id first, legacy asset name as a fallback (R3).
                seedId = crop.seedData.GetStableId(),
                seedName = crop.seedData.name,
                currentStage = crop.currentStage,
                daysInCurrentStage = crop.daysInCurrentStage,
                unWateredDays = crop.unWateredDays,
                unHarvestedDays = crop.unHarvestedDays,
                isRotten = crop.isRotten,
                rotType = (int)crop.rotType,
                isRegrowing = crop.isRegrowing,
                regrowthDaysRemaining = crop.regrowthDaysRemaining
            });
        }

        data.savedTilledSoil.Clear();
        SaveTileCells(soilTilemap, data.savedTilledSoil);

        data.savedWateredSoil.Clear();
        SaveTileCells(wetTilemap, data.savedWateredSoil);
    }

    /// <summary>
    /// Restores the farm state. The current field is cleared first because the
    /// save describes the COMPLETE state, not a delta.
    /// </summary>
    public void LoadFrom(SaveData data)
    {
        if (data == null) return;

        // Clear current field first since SaveData represents the complete farm state.
        plantedCrops.Clear();
        if (cropTilemap != null) cropTilemap.ClearAllTiles();
        if (wetTilemap != null) wetTilemap.ClearAllTiles();
        if (soilTilemap != null) soilTilemap.ClearAllTiles();

        if (data.savedTilledSoil != null && soilTilemap != null && soilTile != null)
        {
            foreach (TileCellSaveData cell in data.savedTilledSoil)
            {
                if (cell == null) continue;
                soilTilemap.SetTile(new Vector3Int(cell.cellX, cell.cellY, 0), soilTile);
            }
        }

        if (data.savedWateredSoil != null && wetTilemap != null && wetSoilTile != null)
        {
            foreach (TileCellSaveData cell in data.savedWateredSoil)
            {
                if (cell == null) continue;
                wetTilemap.SetTile(new Vector3Int(cell.cellX, cell.cellY, 0), wetSoilTile);
            }
        }

        if (data.savedCrops == null) return;

        ItemDatabase database = ItemDatabase.Instance;

        // Without the database no seed can be resolved, so stop here instead of
        // skipping every crop one by one with a warning each.
        if (database == null)
        {
            Debug.LogWarning("[CropManager] ItemDatabase is unavailable; planted crops could not be restored.");
            return;
        }

        foreach (CropSaveData saved in data.savedCrops)
        {
            // An entry is unusable only when it carries neither an id nor a
            // legacy name (saves from before R3 have no seed id).
            if (saved == null) continue;
            if (string.IsNullOrEmpty(saved.seedId) && string.IsNullOrEmpty(saved.seedName)) continue;

            // R3: stable seed id first, then the legacy name written by older saves.
            // Resolve() logs the problem when both keys miss.
            ItemData seed = database.Resolve(saved.seedId, saved.seedName);
            if (seed == null)
            {
                continue;
            }

            Vector3Int cellPos = new Vector3Int(saved.cellX, saved.cellY, 0);
            int maxStage = seed.growthStages != null && seed.growthStages.Length > 0 ? seed.growthStages.Length - 1 : 0;

            CropData crop = new CropData(cellPos, seed)
            {
                currentStage = Mathf.Clamp(saved.currentStage, 0, maxStage),
                daysInCurrentStage = Mathf.Max(0, saved.daysInCurrentStage),
                unWateredDays = Mathf.Max(0, saved.unWateredDays),
                unHarvestedDays = Mathf.Max(0, saved.unHarvestedDays),
                isRotten = saved.isRotten,
                rotType = (CropRotType)saved.rotType,
                isRegrowing = saved.isRegrowing,
                regrowthDaysRemaining = Mathf.Max(0, saved.regrowthDaysRemaining)
            };

            plantedCrops[cellPos] = crop;

            // Rebuild the visual (falls back to the final growth stage when the
            // seed has no rot sprite).
            TileBase tile;
            if (crop.isRotten)
            {
                tile = GetRottenTile(crop.seedData, crop.rotType);
                if (tile == null) tile = GetStageTile(crop.seedData, crop.currentStage);
            }
            else if (crop.isRegrowing)
            {
                tile = GetRegrownTile(crop.seedData) ?? GetStageTile(crop.seedData, crop.currentStage);
            }
            else
            {
                tile = GetStageTile(crop.seedData, crop.currentStage);
            }

            if (cropTilemap != null && tile != null)
            {
                cropTilemap.SetTile(cellPos, tile);
                ApplyCropVisualOffset(cellPos);
            }
        }
    }

    /// <summary>
    /// Offsets the crop tile's visual matrix based on adjacent tilled soil tiles so plants stay centered
    /// within connected soil patches without altering grid coordinates or selection highlights.
    /// </summary>
    public void ApplyCropVisualOffset(Vector3Int cellPos)
    {
        if (cropTilemap == null || soilTilemap == null || !cropTilemap.HasTile(cellPos)) return;

        bool hasLeft = soilTilemap.HasTile(cellPos + Vector3Int.left);
        bool hasRight = soilTilemap.HasTile(cellPos + Vector3Int.right);
        bool hasUp = soilTilemap.HasTile(cellPos + Vector3Int.up);
        bool hasDown = soilTilemap.HasTile(cellPos + Vector3Int.down);

        float offsetX = 0f;
        if (!hasLeft && hasRight) offsetX = 0.24f;
        else if (!hasRight && hasLeft) offsetX = -0.24f;

        const float baseOffsetY = -0.14f;
        float offsetY = baseOffsetY;
        if (!hasUp && hasDown) offsetY = baseOffsetY - 0.08f;
        else if (!hasDown && hasUp) offsetY = baseOffsetY + 0.08f;

        cropTilemap.SetTileFlags(cellPos, TileFlags.None);
        cropTilemap.SetTransformMatrix(
            cellPos,
            Matrix4x4.TRS(new Vector3(offsetX, offsetY, 0f), Quaternion.identity, Vector3.one));
    }

    /// <summary>
    /// Refreshes crop visual offsets for the given cell and its four cardinal neighbors when soil changes.
    /// </summary>
    public void RefreshAdjacentCropVisualOffsets(Vector3Int cellPos)
    {
        if (plantedCrops.ContainsKey(cellPos)) ApplyCropVisualOffset(cellPos);

        Vector3Int[] neighbors =
        {
            cellPos + Vector3Int.left,
            cellPos + Vector3Int.right,
            cellPos + Vector3Int.up,
            cellPos + Vector3Int.down
        };

        for (int i = 0; i < neighbors.Length; i++)
        {
            if (plantedCrops.ContainsKey(neighbors[i]))
            {
                ApplyCropVisualOffset(neighbors[i]);
            }
        }
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    /// <summary>
    /// Advances all non-rotten crops by one growth stage for debug testing.
    /// </summary>
    public void DebugAdvanceAllCropsGrowth()
    {
        if (cropTilemap == null) return;

        cachedCropKeys.Clear();
        foreach (Vector3Int key in plantedCrops.Keys)
            cachedCropKeys.Add(key);

        for (int i = 0; i < cachedCropKeys.Count; i++)
        {
            Vector3Int cellPos = cachedCropKeys[i];
            if (!plantedCrops.TryGetValue(cellPos, out CropData crop) || crop == null || crop.isRotten) continue;

            if (crop.currentStage < crop.MaxGrowthStage)
            {
                crop.unWateredDays = 0;
                crop.currentStage++;
                cropTilemap.SetTile(cellPos, GetStageTile(crop.seedData, crop.currentStage));
                ApplyCropVisualOffset(cellPos);
            }
        }
    }
#endif

    /// <summary>
    /// Copies every occupied cell of a tilemap into the target list. Only cells
    /// that actually have a tile are written, which keeps the save small.
    /// </summary>
    private static void SaveTileCells(Tilemap tilemap, List<TileCellSaveData> target)
    {
        if (tilemap == null || target == null) return;

        foreach (Vector3Int cell in tilemap.cellBounds.allPositionsWithin)
        {
            if (!tilemap.HasTile(cell)) continue;
            target.Add(new TileCellSaveData { cellX = cell.x, cellY = cell.y });
        }
    }

    /// <summary>
    /// Returns the crop planted on a cell, or null when the cell is empty.
    /// </summary>
    public CropData GetCropAt(Vector3Int cellPos)
    {
        return plantedCrops.TryGetValue(cellPos, out CropData crop) ? crop : null;
    }

    public bool HasCropAt(Vector3Int cellPos)
    {
        return plantedCrops.ContainsKey(cellPos);
    }

    public bool IsCropReadyOrRottenAt(Vector3Int cellPos)
    {
        if (!plantedCrops.TryGetValue(cellPos, out CropData crop) || crop == null) return false;
        return crop.isRotten || crop.IsReadyToHarvest;
    }

    public void ClearWateredAt(Vector3Int cellPos)
    {
        if (wetTilemap != null && wetTilemap.HasTile(cellPos))
        {
            wetTilemap.SetTile(cellPos, null);
        }
    }

    /// <summary>
    /// Removes a crop from the cell without dropping items, clears watered state, and updates neighbor offsets.
    /// </summary>
    public bool RemoveCropAt(Vector3Int cellPos)
    {
        if (!plantedCrops.Remove(cellPos)) return false;

        if (cropTilemap != null)
        {
            cropTilemap.SetTile(cellPos, null);
            cropTilemap.SetTileFlags(cellPos, TileFlags.None);
            cropTilemap.SetTransformMatrix(cellPos, Matrix4x4.identity);
        }

        ClearWateredAt(cellPos);
        RefreshAdjacentCropVisualOffsets(cellPos);
        return true;
    }

    /// <summary>
    /// Called when fertilizer is applied to a cell; raises the quality weights
    /// (Silver/Gold) of that plant. This is the single hook to wire up once a
    /// fertilizer item exists. (B8)
    /// </summary>
    public void AddFertilizer(Vector3Int cellPos, float bonus)
    {
        CropData crop = GetCropAt(cellPos);
        if (crop == null) return;

        crop.fertilizerBonus = Mathf.Max(0f, crop.fertilizerBonus + bonus);
    }

    /// <summary>
    /// Weighted random pick from a seed's harvest table. The fertilizer bonus
    /// pushes Silver (+bonus) and Gold (+2*bonus) weights up, making premium
    /// produce more likely without changing the entry list itself. Returns null
    /// when the table is missing or empty.
    /// </summary>
    private ItemData GetRandomQualityDrop(List<QualityDrop> drops, float fertilizerBonus = 0f)
    {
        if (drops == null || drops.Count == 0) return null;

        float totalWeight = 0f;

        foreach (var drop in drops)
        {
            if (drop == null) continue;
            totalWeight += Mathf.Max(0f, drop.dropWeight);
        }

        if (totalWeight <= 0f) return drops[0]?.dropItem;

        float randomPoint = Random.Range(0f, totalWeight);
        float currentSum = 0f;

        foreach (var drop in drops)
        {
            if (drop == null) continue;
            currentSum += Mathf.Max(0f, drop.dropWeight);
            if (randomPoint <= currentSum) return drop.dropItem;
        }
        return drops[0]?.dropItem;
    }
}

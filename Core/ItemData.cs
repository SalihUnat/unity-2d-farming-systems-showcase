using UnityEngine;
using UnityEngine.Tilemaps;
using UnityEngine.Serialization;
using System.Collections.Generic;

public enum ItemType
{
    Seed,       // Can be planted on tilled soil.
    Tool,       // Acts on the world (hoe, watering can, axe, etc.).
    Crop,       // Harvested produce.
    Other,      // General-purpose item without specialized handling.
    Flooring,   // Interior floor tile.
    Wallpaper,  // Interior wall tile.
    Decoration, // Purely visual interior objects (paintings, vases, statues, etc.).
    Functional, // Interactive interior objects (beds, chests, workbenches, etc.).
    Food,       // Consumable food items that restore player energy.
    Drink       // Consumable beverages/drinks sold at the Tavern.
}

public enum FunctionalObjectType
{
    None = 0,
    Bed = 1,
    Storage = 2,
    Crafting = 3,
    Stove = 4
}

public enum ItemGrade
{
    Common = 0,
    Uncommon = 1,
    Rare = 2,
    Epic = 3,
    Legendary = 4
}

public enum ToolType
{
    Hoe,          // Tills farmland into tilled soil.
    WateringCan,  // Waters tilled soil for the current day.
    Sickle,       // Harvests a fully grown crop.
    Axe,          // Chops wooden resource nodes.
    Pickaxe,      // Breaks stone resource nodes.
    None          // Used by nodes that are not tool-gated yet.
}

public enum CropRotType
{
    Withered,
    Rotten
}

[System.Flags]
public enum CropSeasonFlags
{
    None   = 0,
    Spring = 1 << 0,
    Summer = 1 << 1,
    Fall   = 1 << 2,
    Winter = 1 << 3,
    All    = Spring | Summer | Fall | Winter
}

[System.Serializable]
public class QualityDrop
{
    public ItemData dropItem;
    [Range(0f, 100f)]
    public float dropWeight = 70f;
}

[System.Serializable]
public class TileVariation
{
    [Tooltip("Bottom wall tile (or single floor tile).")]
    public TileBase tile;
    [Tooltip("Optional top wall tile for two-cell-high wallpapers.")]
    public TileBase topTile;
    [Tooltip("Optional preview sprite for the top wall tile.")]
    public Sprite topPreviewSprite;
}

[System.Serializable]
public struct WallTilePair
{
    [Tooltip("Bottom wall tile.")]
    public TileBase bottomTile;
    [Tooltip("Top wall tile.")]
    public TileBase topTile;
}

public enum PlacementSurface
{
    FloorOnly = 0,
    WallOnly = 1,
    FloorOrRug = 2
}

public enum OutdoorBreakTool
{
    AnyTool = 0,
    Axe = 1,
    Pickaxe = 2
}

/// <summary>
/// ScriptableObject defining an item's identity, shop economy, crop growth data, and interior placement properties.
/// </summary>
[CreateAssetMenu(fileName = "New Item", menuName = "Inventory/Item")]
public class ItemData : ScriptableObject
{
    public const int DefaultMaxStackSize = 99;

    [Tooltip("Permanent save ID (auto-filled from the asset GUID in the editor).")]
    [SerializeField] private string itemId;
    public string ItemId => itemId;

    public string itemName;
    public Sprite icon;
    public ItemType itemType;

    /// <summary>
    /// Returns the localized item name for the active language.
    /// </summary>
    public string DisplayName => LocalizationManager.Instance != null
        ? LocalizationManager.GetItemName(GetStableId(), LocalizationManager.HasKey($"item.{name}.name") ? name : itemName)
        : (string.IsNullOrEmpty(itemName) ? name : itemName);

    /// <summary>
    /// Returns the localized item description for the active language.
    /// </summary>
    public string DisplayDescription => LocalizationManager.Instance != null
        ? LocalizationManager.GetItemDescription(GetStableId(), LocalizationManager.HasKey($"item.{name}.desc") ? name : description)
        : description;

    [Header("Shop Settings")]
    [Tooltip("Shops where the player can purchase this item.")]
    [SerializeField, FormerlySerializedAs("availableShops")] private ShopType buyableInShops = ShopType.None;
    public ShopType BuyableInShops => buyableInShops;

    [Tooltip("Shops where the player can sell this item.")]
    [SerializeField] private ShopType sellableInShops = ShopType.None;
    public ShopType SellableInShops => sellableInShops;

    [Tooltip("Maximum units a shop can sell per day (-1 or 0 = unlimited stock).")]
    [SerializeField] private int dailyShopStock = -1;
    public int DailyShopStock => dailyShopStock;
    public bool HasLimitedShopStock => dailyShopStock > 0;

    [System.Obsolete("Use BuyableInShops or SellableInShops instead.")]
    public ShopType availableShops
    {
        get => buyableInShops;
        set => buyableInShops = value;
    }

    public bool CanBuyInShop(ShopType shop)
    {
        if (!buyableInShops.HasFlag(shop) || buyPrice <= 0) return false;
        if (shop == ShopType.Tavern)
        {
            return itemType == ItemType.Food || itemType == ItemType.Drink;
        }
        return true;
    }

    public bool CanSellInShop(ShopType shop)
    {
        if (!isSellable || !sellableInShops.HasFlag(shop) || sellPrice <= 0) return false;
        if (shop == ShopType.Tavern)
        {
            return itemType == ItemType.Food || itemType == ItemType.Drink;
        }
        return true;
    }

    public void SetShopPermissions(ShopType buyable, ShopType sellable)
    {
        buyableInShops = buyable;
        sellableInShops = sellable;
    }

    [Header("Description & Value")]
    [Tooltip("Free text shown in the item tooltip.")]
    [TextArea(2, 5)]
    public string description;
    public ItemGrade itemGrade = ItemGrade.Common;

    [Min(0)]
    public int buyPrice;
    [Min(0)]
    public int sellPrice;
    public bool isSellable;

    public ToolType toolType;
    public bool isStackable = false;

    [Min(1)]
    public int maxStackSize = DefaultMaxStackSize;

    [Header("Seed Properties")]
    public CropSeasonFlags validSeasons = CropSeasonFlags.All;
    public bool isRegrowable = false;
    [Min(1)]
    public int regrowthDays = 2;
    [Tooltip("Sprite shown while regrowing after harvest.")]
    public Sprite regrownSprite;
    public TileBase[] growthStages;
    [Tooltip("Optional days spent in each non-final growth stage. If empty or mismatched, each stage takes 1 day.")]
    public int[] stageDays;
    public Sprite witheredSprite;
    public Sprite rottenSprite;
    public int minYield = 1;
    public int maxYield = 3;
    public List<QualityDrop> possibleHarvestDrops;

    public bool CanGrowInSeason(SeasonType season)
    {
        CropSeasonFlags flag = season switch
        {
            SeasonType.Spring => CropSeasonFlags.Spring,
            SeasonType.Summer => CropSeasonFlags.Summer,
            SeasonType.Autumn => CropSeasonFlags.Fall,
            SeasonType.Winter => CropSeasonFlags.Winter,
            _                 => CropSeasonFlags.None
        };
        return (validSeasons & flag) != 0;
    }

    /// <summary>
    /// Returns how many watered days are required to advance past the given growth stage.
    /// </summary>
    public int GetStageDurationDays(int stageIndex)
    {
        if (stageDays != null && stageIndex >= 0 && stageIndex < stageDays.Length)
        {
            return Mathf.Max(0, stageDays[stageIndex]);
        }
        return 1;
    }

    /// <summary>
    /// Returns the total number of watered days required to reach the harvestable stage.
    /// </summary>
    public int GetTotalGrowthDays()
    {
        int transitions = growthStages != null && growthStages.Length > 1 ? growthStages.Length - 1 : 0;
        if (transitions <= 0) return 0;

        int total = 0;
        for (int i = 0; i < transitions; i++)
        {
            total += GetStageDurationDays(i);
        }
        return total;
    }

    [Header("Interior Decor Properties")]
    [Tooltip("Single tile used for flooring or simple walls.")]
    public TileBase interiorTile;
    [Tooltip("Optional default top wall tile fallback for wallpapers.")]
    public TileBase defaultTopWallTile;

    [Tooltip("Legacy tile array fallback for multiple pattern variations.")]
    public TileBase[] tileVariations;

    [Tooltip("Pattern variations supporting separate bottom and top tiles.")]
    public List<TileVariation> complexVariations = new List<TileVariation>();

    [Header("Wallpaper Tile Pairs (Bottom + Top)")]
    [SerializeField] private List<WallTilePair> wallTilePairs = new List<WallTilePair>();
    public IReadOnlyList<WallTilePair> WallTilePairs => wallTilePairs;

    [Header("Placeable Object Properties (Decoration & Functional)")]
    [Tooltip("Prefab instantiated when placed in the scene.")]
    public GameObject placeablePrefab;

    [Tooltip("Grid footprint in cells (0, 0 = auto-calculated from sprite bounds).")]
    [SerializeField, FormerlySerializedAs("gridSize")] private Vector2Int furnitureFootprint = Vector2Int.zero;
    public Vector2Int FurnitureFootprint => GetEffectiveFootprint(0);

    [Tooltip("Legacy alias for furnitureFootprint.")]
    public Vector2Int gridSize
    {
        get => GetEffectiveFootprint(0);
        set => furnitureFootprint = value;
    }

    [Tooltip("Allowed placement surface (FloorOnly, WallOnly, or FloorOrRug).")]
    [SerializeField] private PlacementSurface placementSurface = PlacementSurface.FloorOnly;
    public PlacementSurface PlacementSurface => placementSurface;

    [Tooltip("If true, other furniture can be placed on top of this item.")]
    [SerializeField] private bool isRug = false;
    public bool IsRug => isRug;

    [Tooltip("If true, the player can walk over this object without collision.")]
    public bool isWalkable = false;

    [Header("Outdoor Placement Properties")]
    [Tooltip("If true, this item can be placed outdoors when held in the hotbar.")]
    public bool isOutdoorPlaceable = false;

    [Tooltip("If true, this item can be placed on farmland or crop soil tiles.")]
    public bool allowOnFarmland = false;

    [Tooltip("If true, outdoor instances have no solid collision (e.g. stone paths).")]
    public bool isWalkableOutdoor = false;

    [Tooltip("If true, this outdoor object can be broken with a tool and collected back.")]
    public bool isBreakableOutdoor = true;

    [Tooltip("Required tool type to break this outdoor object.")]
    public OutdoorBreakTool requiredBreakTool = OutdoorBreakTool.AnyTool;

    [Min(1)]
    [Tooltip("Number of tool hits required to break this outdoor object.")]
    public int hitsToBreak = 1;

    [Tooltip("Sprite used for interior placement (falls back to prefab sprite or icon).")]
    [SerializeField] private Sprite interiorSprite;
    public Sprite InteriorSprite => GetInteriorSprite();

    public Sprite GetInteriorSprite()
    {
        if (interiorSprite != null) return interiorSprite;

        if (placeablePrefab != null)
        {
            var sr = placeablePrefab.GetComponentInChildren<SpriteRenderer>();
            if (sr != null && sr.sprite != null) return sr.sprite;
        }

        return icon;
    }

    [Tooltip("Gameplay function for Functional items.")]
    public FunctionalObjectType functionalType = FunctionalObjectType.None;

    [Header("Furnace / Smelting Settings")]
    [Tooltip("If true, this item can be burned as fuel in a furnace.")]
    public bool isFuel = false;

    [Min(1f)]
    [Tooltip("Burn duration in seconds for one unit of this fuel.")]
    public float fuelBurnSeconds = 15f;

    [Tooltip("If true, this item can be smelted or processed in a furnace.")]
    public bool isSmeltable = false;

    [Tooltip("If true, discovering this item automatically reveals its smelting output in the Encyclopedia.")]
    public bool isSmeltUnlockedByDefault = true;

    [Tooltip("Output item produced when one smelt cycle completes.")]
    public ItemData smeltOutputItem;

    [Min(1)]
    [Tooltip("Number of input items consumed per smelt operation.")]
    public int smeltInputAmount = 5;

    [Min(1)]
    [Tooltip("Number of output items produced per smelt operation.")]
    public int smeltOutputAmount = 1;

    [Min(0.5f)]
    [Tooltip("Duration in seconds for one smelt operation.")]
    public float smeltDurationSeconds = 5f;

    [Header("Recipe Scroll Settings")]
    [Tooltip("If true, using this item consumes 1 scroll and permanently unlocks the linked recipe.")]
    public bool isRecipeScroll = false;

    [Tooltip("Optional crafting recipe unlocked when this scroll is used.")]
    public CraftingRecipe recipeToUnlock;

    [Tooltip("Optional multi-input machine recipe unlocked when this scroll is used.")]
    public MachineRecipe machineRecipeToUnlock;

    [Tooltip("Optional smeltable source item whose smelting recipe is unlocked when this scroll is used.")]
    public ItemData smeltItemToUnlock;

    [Header("Food Properties")]
    [Min(0f)]
    [Tooltip("Base energy restored when consumed (10 restores 10 energy at 100 maxEnergy).")]
    public float energyRestoreAmount = 10f;

    [Tooltip("If true, energy restored scales proportionally with player's maxEnergy / 100.")]
    public bool scaleWithMaxEnergy = true;

    public float GetEffectiveEnergyRestore(float playerMaxEnergy)
    {
        if (energyRestoreAmount <= 0f) return 0f;
        return scaleWithMaxEnergy
            ? energyRestoreAmount * (Mathf.Max(1f, playerMaxEnergy) / 100f)
            : energyRestoreAmount;
    }

    public Vector2Int GetGridSize()
    {
        return GetEffectiveFootprint(0);
    }

    /// <summary>
    /// Returns the cell footprint for the given rotation index, swapping width and height on 90/270-degree turns.
    /// </summary>
    public Vector2Int GetEffectiveFootprint(int rotationIndex = 0)
    {
        int rot = ((rotationIndex % 4) + 4) % 4;
        bool isSideways = (rot == 1 || rot == 3);

        int baseW;
        int baseH;

        if (furnitureFootprint.x > 0 && furnitureFootprint.y > 0)
        {
            baseW = furnitureFootprint.x;
            baseH = furnitureFootprint.y;
        }
        else
        {
            Sprite sprite = GetInteriorSprite();
            if (sprite != null)
            {
                baseW = Mathf.Max(1, Mathf.RoundToInt(sprite.bounds.size.x));
                baseH = Mathf.Max(1, Mathf.RoundToInt(sprite.bounds.size.y));
            }
            else
            {
                baseW = 1;
                baseH = 1;
            }
        }

        int effectiveW = isSideways ? baseH : baseW;
        int effectiveH = isSideways ? baseW : baseH;
        return new Vector2Int(effectiveW, effectiveH);
    }

    public Sprite GetDirectionalSprite(int rotationIndex, out bool flipX)
    {
        flipX = false;
        return GetInteriorSprite();
    }

    public int VariationCount
    {
        get
        {
            if (itemType == ItemType.Wallpaper && wallTilePairs != null && wallTilePairs.Count > 0)
                return wallTilePairs.Count;
            if (complexVariations != null && complexVariations.Count > 0) return complexVariations.Count;
            if (tileVariations != null && tileVariations.Length > 0) return tileVariations.Length;
            return interiorTile != null ? 1 : 0;
        }
    }

    public void GetWallTilesForVariation(int variationIndex, out TileBase bottomTile, out TileBase topTile)
    {
        if (wallTilePairs != null && wallTilePairs.Count > 0)
        {
            int safeIdx = Mathf.Abs(variationIndex) % wallTilePairs.Count;
            bottomTile = wallTilePairs[safeIdx].bottomTile;
            topTile = wallTilePairs[safeIdx].topTile;
            if (topTile == null) topTile = bottomTile;
            return;
        }

        bottomTile = GetVariationTile(variationIndex);
        topTile = GetVariationTopTile(variationIndex);
        if (topTile == null) topTile = bottomTile;
    }

    public TileBase GetVariationTile(int index)
    {
        if (complexVariations != null && complexVariations.Count > 0)
        {
            int safeIndex = Mathf.Clamp(index, 0, complexVariations.Count - 1);
            if (complexVariations[safeIndex] != null && complexVariations[safeIndex].tile != null)
                return complexVariations[safeIndex].tile;
        }

        if (tileVariations != null && tileVariations.Length > 0)
        {
            int safeIndex = Mathf.Clamp(index, 0, tileVariations.Length - 1);
            return tileVariations[safeIndex];
        }
        return interiorTile;
    }

    public TileBase GetVariationTopTile(int index)
    {
        if (complexVariations != null && complexVariations.Count > 0)
        {
            int safeIndex = Mathf.Clamp(index, 0, complexVariations.Count - 1);
            if (complexVariations[safeIndex] != null && complexVariations[safeIndex].topTile != null)
                return complexVariations[safeIndex].topTile;
        }

        if (defaultTopWallTile != null) return defaultTopWallTile;
        return GetVariationTile(index);
    }

    public Sprite GetVariationTopSprite(int index)
    {
        if (complexVariations != null && complexVariations.Count > 0)
        {
            int safeIndex = Mathf.Clamp(index, 0, complexVariations.Count - 1);
            if (complexVariations[safeIndex] != null && complexVariations[safeIndex].topPreviewSprite != null)
                return complexVariations[safeIndex].topPreviewSprite;
        }
        return null;
    }

    public string GetStableId()
    {
        return string.IsNullOrEmpty(itemId) ? name : itemId;
    }

    public int GetMaxStackSize()
    {
        if (!isStackable) return 1;
        return maxStackSize >= 1 ? maxStackSize : DefaultMaxStackSize;
    }

    public Sprite GetRotSprite(CropRotType rotType)
    {
        if (rotType == CropRotType.Withered)
            return witheredSprite != null ? witheredSprite : rottenSprite;
        return rottenSprite != null ? rottenSprite : witheredSprite;
    }

    public int GetBuyPrice() => Mathf.Max(0, buyPrice);
    public int GetSellPrice() => !isSellable ? 0 : Mathf.Max(0, sellPrice);

    public string GetGradeLabel()
    {
        string gradeKey = "grade." + itemGrade.ToString().ToLowerInvariant();
        if (LocalizationManager.HasKey(gradeKey))
        {
            return LocalizationManager.Get(gradeKey);
        }

        switch (itemGrade)
        {
            case ItemGrade.Uncommon: return "İyi";
            case ItemGrade.Rare: return "Nadir";
            case ItemGrade.Epic: return "Destansı";
            case ItemGrade.Legendary: return "Efsanevi";
            default: return "Sıradan";
        }
    }

    public Color GetGradeColor() => GetGradeColor(itemGrade);

    public static Color GetGradeColor(ItemGrade value)
    {
        switch (value)
        {
            case ItemGrade.Uncommon: return new Color32(76, 175, 80, 255);
            case ItemGrade.Rare: return new Color32(64, 156, 255, 255);
            case ItemGrade.Epic: return new Color32(170, 102, 255, 255);
            case ItemGrade.Legendary: return new Color32(255, 152, 0, 255);
            default: return new Color32(200, 200, 200, 255);
        }
    }
}
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Represents a player-placed outdoor object (such as a chest, furnace, fence, or path),
/// supporting SaveData v5 persistence, tool-gated breaking with IBreakGuard, and IStorageContainer / IInteractable.
/// </summary>
public class PlacedOutdoorObject : MonoBehaviour, IInteractable, IStorageContainer, IBreakGuard
{
    public static readonly List<PlacedOutdoorObject> AllOutdoorObjects = new List<PlacedOutdoorObject>();

    [Header("Placement State")]
    [SerializeField] private string guid;
    [SerializeField] private string storageId;
    [SerializeField] private ItemData sourceItem;
    [SerializeField] private Vector3Int cell;
    [SerializeField] private int rotationIndex;
    [SerializeField] private int storageCapacity = 27;

    private InventorySlot[] storageSlots;
    private SpriteRenderer visualRenderer;
    private BoxCollider2D bodyCollider;
    private int lastInteractFrame = -1;
    private int currentHits = 0;
    private Vector3 restPosition;
    private Coroutine shakeCoroutine;

    public string Guid => guid;
    public string StorageId => storageId;
    public ItemData SourceItem => sourceItem;
    public Vector3Int Cell => cell;
    public int RotationIndex => rotationIndex;

    public bool CanInteract => sourceItem != null &&
        (sourceItem.functionalType == FunctionalObjectType.Storage || sourceItem.functionalType == FunctionalObjectType.Stove);

    private void OnEnable()
    {
        if (!AllOutdoorObjects.Contains(this))
            AllOutdoorObjects.Add(this);
    }

    private void OnDisable()
    {
        AllOutdoorObjects.Remove(this);
    }

    /// <summary>
    /// Initializes visual representation, collider configuration, and identifiers for an outdoor object.
    /// </summary>
    public void Initialize(ItemData item, Vector3Int gridCell, Vector3 cellSize, int rotIndex = 0, string existingGuid = null, string existingStorageId = null)
    {
        sourceItem = item;
        cell = gridCell;
        rotationIndex = rotIndex;
        currentHits = 0;
        restPosition = transform.position;
        guid = string.IsNullOrEmpty(existingGuid) ? System.Guid.NewGuid().ToString("N") : existingGuid;

        if (item != null && item.functionalType == FunctionalObjectType.Storage)
        {
            storageId = string.IsNullOrEmpty(existingStorageId) ? guid : existingStorageId;
            GetStorageSlots();
        }
        else if (item != null && item.functionalType == FunctionalObjectType.Stove)
        {
            storageId = string.IsNullOrEmpty(existingStorageId) ? guid : existingStorageId;
            if (GetComponent<FurnaceMachine>() == null)
            {
                gameObject.AddComponent<FurnaceMachine>();
            }
        }
        else
        {
            storageId = existingStorageId ?? string.Empty;
        }

        SetupVisualsAndCollision(item, cellSize);
    }

    private void SetupVisualsAndCollision(ItemData item, Vector3 cellSize)
    {
        if (item == null) return;

        if (TryGetComponent(out PlacedFence fence))
        {
            rotationIndex = 0;
            visualRenderer = GetComponent<SpriteRenderer>();
            bodyCollider = GetComponent<BoxCollider2D>();
            fence.InitializeAtCell(cell);
            return;
        }

        visualRenderer = GetComponent<SpriteRenderer>();
        if (visualRenderer == null) visualRenderer = gameObject.AddComponent<SpriteRenderer>();

        Sprite sprite = item.GetInteriorSprite();
        visualRenderer.sprite = sprite;
        visualRenderer.sortingLayerName = "Default";
        visualRenderer.sortingOrder = 10;

        Vector2Int fp = item.GetEffectiveFootprint(rotationIndex);
        transform.localScale = PlacedInteriorObject.CalculateFittedVisualScale(sprite, rotationIndex, fp.x, fp.y, cellSize);

        bodyCollider = GetComponent<BoxCollider2D>();
        if (bodyCollider == null) bodyCollider = gameObject.AddComponent<BoxCollider2D>();
        bodyCollider.isTrigger = item.isWalkableOutdoor;
        bodyCollider.size = new Vector2(cellSize.x * 0.85f, cellSize.y * 0.85f);
        bodyCollider.offset = Vector2.zero;
    }

    public string GetInteractionPrompt()
    {
        return sourceItem != null ? sourceItem.DisplayName : string.Empty;
    }

    public void OnInteract()
    {
        if (!CanInteract) return;
        if (Time.frameCount == lastInteractFrame) return;
        lastInteractFrame = Time.frameCount;

        if (sourceItem.functionalType == FunctionalObjectType.Storage)
        {
            StorageUI.GetOrCreateInstance()?.Open(this);
        }
        else if (sourceItem.functionalType == FunctionalObjectType.Stove)
        {
            FurnaceMachine furnace = GetComponent<FurnaceMachine>();
            if (furnace != null)
            {
                FurnaceUI.GetOrCreateInstance()?.Open(furnace);
            }
        }
    }

    /// <summary>
    /// Blocks breaking while this storage container holds at least one item.
    /// </summary>
    public bool CanBeBroken(out string warningLocalizationKey)
    {
        if (sourceItem != null && sourceItem.functionalType == FunctionalObjectType.Storage && storageSlots != null)
        {
            for (int i = 0; i < storageSlots.Length; i++)
            {
                if (storageSlots[i] != null && !storageSlots[i].isEmpty)
                {
                    warningLocalizationKey = "ui.storage.cannot_break_nonempty";
                    return false;
                }
            }
        }

        warningLocalizationKey = null;
        return true;
    }

    /// <summary>
    /// Processes a primary tool strike, validating breakability, required tool type, and IBreakGuard components.
    /// </summary>
    public bool OnToolHit(ItemData tool)
    {
        if (sourceItem == null) return false;

        if (!sourceItem.isBreakableOutdoor)
        {
            PlayHitShake();
            AudioManager.Instance?.PlayPickupSFX();
            return false;
        }

        if (!IsMatchingBreakTool(tool, sourceItem.requiredBreakTool, out string wrongToolKey))
        {
            PlayHitShake();
            if (!string.IsNullOrEmpty(wrongToolKey))
            {
                PlayerStats.Instance?.ShowStatusToast(LocalizationManager.Get(wrongToolKey));
            }
            return false;
        }

        IBreakGuard[] guards = GetComponents<IBreakGuard>();
        for (int i = 0; i < guards.Length; i++)
        {
            if (guards[i] != null && !guards[i].CanBeBroken(out string guardWarningKey))
            {
                PlayHitShake();
                if (!string.IsNullOrEmpty(guardWarningKey))
                {
                    PlayerStats.Instance?.ShowStatusToast(LocalizationManager.Get(guardWarningKey));
                }
                return false;
            }
        }

        currentHits++;
        int requiredHits = Mathf.Max(1, sourceItem.hitsToBreak);
        if (currentHits < requiredHits)
        {
            PlayHitShake();
            AudioManager.Instance?.PlayPickupSFX();
            return true;
        }

        SpawnWorldPickup(sourceItem, 1, transform.position);
        AudioManager.Instance?.PlayPickupSFX();
        Destroy(gameObject);
        return true;
    }

    private static void SpawnWorldPickup(ItemData item, int amount, Vector3 worldPos)
    {
        if (item == null || amount <= 0) return;

        Vector3 offset = (Vector3)(Random.insideUnitCircle * 0.28f);
        GameObject dropObj = new GameObject($"Drop_{item.name}");
        dropObj.transform.position = worldPos + offset;

        SpriteRenderer sr = dropObj.AddComponent<SpriteRenderer>();
        sr.sprite = item.icon;
        sr.sortingLayerName = "Default";
        sr.sortingOrder = 10;

        CircleCollider2D col = dropObj.AddComponent<CircleCollider2D>();
        col.isTrigger = true;
        col.radius = 0.35f;

        ItemPickup pickup = dropObj.AddComponent<ItemPickup>();
        pickup.Initialize(item, amount);
    }

    private static bool IsMatchingBreakTool(ItemData tool, OutdoorBreakTool required, out string warningKey)
    {
        warningKey = null;
        if (tool == null || tool.itemType != ItemType.Tool)
        {
            warningKey = required == OutdoorBreakTool.Pickaxe
                ? "ui.placement.wrong_tool_pickaxe"
                : "ui.placement.wrong_tool_axe";
            return false;
        }

        switch (required)
        {
            case OutdoorBreakTool.Axe:
                if (tool.toolType != ToolType.Axe)
                {
                    warningKey = "ui.placement.wrong_tool_axe";
                    return false;
                }
                return true;

            case OutdoorBreakTool.Pickaxe:
                if (tool.toolType != ToolType.Pickaxe)
                {
                    warningKey = "ui.placement.wrong_tool_pickaxe";
                    return false;
                }
                return true;

            default:
                return true;
        }
    }

    private void PlayHitShake()
    {
        if (shakeCoroutine != null)
        {
            StopCoroutine(shakeCoroutine);
            transform.position = restPosition;
        }
        shakeCoroutine = StartCoroutine(HitShakeRoutine());
    }

    private IEnumerator HitShakeRoutine()
    {
        const float duration = 0.14f;
        const float amplitude = 0.06f;
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float offsetX = Mathf.Sin(elapsed * 55f) * amplitude * (1f - elapsed / duration);
            transform.position = restPosition + new Vector3(offsetX, 0f, 0f);
            yield return null;
        }

        transform.position = restPosition;
        shakeCoroutine = null;
    }

    private static void GiveOrDropItem(ItemData item, int amount, Vector3 worldPos)
    {
        if (item == null || amount <= 0) return;

        int remaining = amount;
        if (InventoryManager.Instance != null)
        {
            int added = InventoryManager.Instance.AddItemAmount(item, remaining);
            remaining -= added;
        }

        if (remaining > 0)
        {
            GameObject dropObj = new GameObject($"Drop_{item.name}");
            dropObj.transform.position = worldPos + (Vector3)(Random.insideUnitCircle * 0.35f);
            SpriteRenderer sr = dropObj.AddComponent<SpriteRenderer>();
            sr.sprite = item.icon;
            sr.sortingOrder = 10;
            CircleCollider2D col = dropObj.AddComponent<CircleCollider2D>();
            col.isTrigger = true;
            col.radius = 0.35f;
            ItemPickup pickup = dropObj.AddComponent<ItemPickup>();
            pickup.itemData = item;
            pickup.count = remaining;
        }
    }

    public InventorySlot[] GetStorageSlots()
    {
        int cap = Mathf.Max(1, storageCapacity);
        if (storageSlots == null || storageSlots.Length != cap)
        {
            InventorySlot[] newSlots = new InventorySlot[cap];
            for (int i = 0; i < cap; i++)
            {
                newSlots[i] = (storageSlots != null && i < storageSlots.Length && storageSlots[i] != null)
                    ? storageSlots[i]
                    : new InventorySlot(null, 0);
            }
            storageSlots = newSlots;
        }
        return storageSlots;
    }

    public int AddToStorage(ItemData item, int count)
    {
        if (item == null || count <= 0) return 0;

        InventorySlot[] slots = GetStorageSlots();
        int maxStack = item.isStackable ? Mathf.Max(1, item.maxStackSize) : 1;
        int remaining = count;

        if (item.isStackable)
        {
            for (int i = 0; i < slots.Length && remaining > 0; i++)
            {
                InventorySlot slot = slots[i];
                if (slot != null && !slot.isEmpty && slot.item == item && slot.count < maxStack)
                {
                    int add = Mathf.Min(remaining, maxStack - slot.count);
                    slot.count += add;
                    remaining -= add;
                }
            }
        }

        for (int i = 0; i < slots.Length && remaining > 0; i++)
        {
            InventorySlot slot = slots[i];
            if (slot != null && slot.isEmpty)
            {
                int add = Mathf.Min(remaining, maxStack);
                slot.Set(item, add);
                remaining -= add;
            }
        }

        return count - remaining;
    }

    public bool RemoveFromStorageSlot(int slotIndex, int count)
    {
        if (count <= 0) return false;
        InventorySlot[] slots = GetStorageSlots();
        if (slotIndex < 0 || slotIndex >= slots.Length) return false;

        InventorySlot slot = slots[slotIndex];
        if (slot == null || slot.isEmpty) return false;

        slot.count -= Mathf.Min(slot.count, count);
        if (slot.count <= 0) slot.Clear();
        return true;
    }

    public List<InventorySlotSaveData> CaptureStorageData()
    {
        List<InventorySlotSaveData> result = new List<InventorySlotSaveData>();
        if (sourceItem == null || sourceItem.functionalType != FunctionalObjectType.Storage) return result;
        if (storageSlots == null) return result;

        for (int i = 0; i < storageSlots.Length; i++)
        {
            InventorySlot slot = storageSlots[i];
            if (slot == null || slot.isEmpty || slot.item == null) continue;

            result.Add(new InventorySlotSaveData
            {
                slotIndex = i,
                isHotbar = false,
                itemId = slot.item.GetStableId(),
                itemName = slot.item.name,
                count = slot.count
            });
        }

        return result;
    }

    public void RestoreStorageData(List<InventorySlotSaveData> savedItems, ItemDatabase database)
    {
        if (sourceItem == null || sourceItem.functionalType != FunctionalObjectType.Storage) return;

        InventorySlot[] slots = GetStorageSlots();
        for (int i = 0; i < slots.Length; i++) slots[i].Clear();

        if (savedItems == null || savedItems.Count == 0 || database == null) return;

        for (int i = 0; i < savedItems.Count; i++)
        {
            InventorySlotSaveData entry = savedItems[i];
            if (entry == null || entry.count <= 0) continue;
            if (entry.slotIndex < 0 || entry.slotIndex >= slots.Length) continue;

            ItemData item = database.Resolve(entry.itemId, entry.itemName);
            if (item == null) continue;

            slots[entry.slotIndex].Set(item, entry.count);
        }
    }
}

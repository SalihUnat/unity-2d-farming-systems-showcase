using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Scene-placeable, pre-fillable storage chest matching the crafted Wooden Chest's
/// visuals, collider, IStorageContainer interface, and SaveData persistence.
/// Initial items are populated once on a fresh game or when no saved record exists for storageId.
/// </summary>
[RequireComponent(typeof(SpriteRenderer), typeof(BoxCollider2D))]
public class WorldStorageChest : MonoBehaviour, IInteractable, IStorageContainer
{
    [Serializable]
    public class InitialStorageItem
    {
        public ItemData item;
        [Min(1)] public int amount = 1;
    }

    [Header("Identity & Capacity")]
    [SerializeField] private string storageId;
    [SerializeField] private ItemData sourceItem;
    [SerializeField] private int storageCapacity = 27;

    [Header("Initial Contents (New Game Only)")]
    [SerializeField] private List<InitialStorageItem> initialItems = new List<InitialStorageItem>();

    private InventorySlot[] storageSlots;
    private bool hasInitializedFromSaveOrDefaults;
    private int lastInteractFrame = -1;

    public string StorageId => storageId;
    public ItemData SourceItem => sourceItem;

    public bool CanInteract =>
        (InteriorBuildController.Instance == null || !InteriorBuildController.Instance.IsBuildModeActive) &&
        (StorageUI.Instance == null || !StorageUI.Instance.IsOpen);

    private void OnValidate()
    {
        if (string.IsNullOrEmpty(storageId))
        {
            storageId = Guid.NewGuid().ToString("N");
        }
        if (storageCapacity < 1) storageCapacity = 27;
    }

    private void Awake()
    {
        if (string.IsNullOrEmpty(storageId))
        {
            storageId = Guid.NewGuid().ToString("N");
        }
        EnsureSlots();
    }

    private void Start()
    {
        if (!hasInitializedFromSaveOrDefaults)
        {
            if (SaveManager.Instance != null && SaveManager.Instance.TryGetSavedWorldStorage(storageId, out List<InventorySlotSaveData> saved))
            {
                RestoreStorageData(saved);
            }
            else
            {
                PopulateInitialItems();
            }
        }
    }

    public string GetInteractionPrompt()
    {
        return sourceItem != null ? sourceItem.DisplayName : LocalizationManager.Get("storage.title");
    }

    public void OnInteract()
    {
        if (!CanInteract) return;
        if (Time.frameCount == lastInteractFrame) return;
        lastInteractFrame = Time.frameCount;

        StorageUI.GetOrCreateInstance()?.Open(this);
    }

    public InventorySlot[] GetStorageSlots()
    {
        EnsureSlots();
        return storageSlots;
    }

    public int AddToStorage(ItemData item, int count)
    {
        if (item == null || count <= 0) return 0;
        EnsureSlots();

        int remaining = count;
        int maxStack = item.GetMaxStackSize();

        if (item.isStackable)
        {
            for (int i = 0; i < storageSlots.Length && remaining > 0; i++)
            {
                InventorySlot slot = storageSlots[i];
                if (!slot.isEmpty && slot.item == item && slot.count < maxStack)
                {
                    int add = Mathf.Min(remaining, maxStack - slot.count);
                    slot.count += add;
                    remaining -= add;
                }
            }
        }

        for (int i = 0; i < storageSlots.Length && remaining > 0; i++)
        {
            InventorySlot slot = storageSlots[i];
            if (slot.isEmpty)
            {
                int add = item.isStackable ? Mathf.Min(remaining, maxStack) : 1;
                slot.Set(item, add);
                remaining -= add;
            }
        }

        return count - remaining;
    }

    public bool RemoveFromStorageSlot(int slotIndex, int count)
    {
        EnsureSlots();
        if (slotIndex < 0 || slotIndex >= storageSlots.Length || count <= 0) return false;

        InventorySlot slot = storageSlots[slotIndex];
        if (slot.isEmpty || slot.count < count) return false;

        slot.count -= count;
        if (slot.count <= 0) slot.Clear();
        return true;
    }

    public List<InventorySlotSaveData> CaptureStorageData()
    {
        EnsureSlots();
        List<InventorySlotSaveData> list = new List<InventorySlotSaveData>();
        for (int i = 0; i < storageSlots.Length; i++)
        {
            InventorySlot slot = storageSlots[i];
            if (slot == null || slot.isEmpty || slot.item == null) continue;
            list.Add(new InventorySlotSaveData
            {
                slotIndex = i,
                isHotbar = false,
                itemId = slot.item.GetStableId(),
                itemName = slot.item.name,
                count = slot.count
            });
        }
        return list;
    }

    public void RestoreStorageData(List<InventorySlotSaveData> savedItems)
    {
        EnsureSlots();
        for (int i = 0; i < storageSlots.Length; i++)
        {
            storageSlots[i].Clear();
        }

        hasInitializedFromSaveOrDefaults = true;
        if (savedItems == null) return;

        ItemDatabase db = ItemDatabase.Instance;
        if (db == null) return;

        for (int i = 0; i < savedItems.Count; i++)
        {
            InventorySlotSaveData entry = savedItems[i];
            if (entry == null || entry.count <= 0) continue;
            if (entry.slotIndex < 0 || entry.slotIndex >= storageSlots.Length) continue;

            ItemData resolved = db.Resolve(entry.itemId, entry.itemName);
            if (resolved != null)
            {
                storageSlots[entry.slotIndex].Set(resolved, entry.count);
            }
        }
    }

    public void PopulateInitialItems()
    {
        EnsureSlots();
        hasInitializedFromSaveOrDefaults = true;

        for (int i = 0; i < initialItems.Count; i++)
        {
            InitialStorageItem entry = initialItems[i];
            if (entry == null || entry.item == null || entry.amount <= 0) continue;
            AddToStorage(entry.item, entry.amount);
        }
    }

    private void EnsureSlots()
    {
        int cap = Mathf.Max(1, storageCapacity);
        if (storageSlots != null && storageSlots.Length == cap) return;

        storageSlots = new InventorySlot[cap];
        for (int i = 0; i < cap; i++)
        {
            storageSlots[i] = new InventorySlot(null, 0);
        }
    }
}

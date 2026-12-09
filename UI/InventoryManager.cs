using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Mutable container representing a single inventory or hotbar slot.
/// </summary>
[System.Serializable]
public class InventorySlot
{
    public ItemData item;
    public int count;

    public InventorySlot(ItemData item, int count)
    {
        this.item = item;
        this.count = count;
    }

    public bool isEmpty => item == null || count <= 0;

    public void Set(ItemData newItem, int newCount)
    {
        item = newItem;
        count = newCount;
    }

    public void Clear()
    {
        item = null;
        count = 0;
    }
}

/// <summary>
/// Manages the player's hotbar and backpack slots, item stacking/consumption, and inventory save/load serialization.
/// </summary>
public class InventoryManager : MonoBehaviour
{

    public static InventoryManager Instance { get; private set; }

    [Header("Inventory Settings")]
    [SerializeField] private int hotbarSize = 8;
    [SerializeField] private int inventorySize = 24;

    public InventorySlot[] hotbarSlots;
    public InventorySlot[] inventorySlots;
    public int activeSlotIndex = 0;

    public event Action OnInventoryChanged;
    public event Action OnActiveSlotChanged;

    private void Awake()
    {
        // Destroy only this component on duplicates because InventoryManager shares the player GameObject.
        if (Instance == null) Instance = this;
        else Destroy(this);

        // Pre-allocate slots once so UI widgets can safely cache slot references.
        hotbarSlots = new InventorySlot[hotbarSize];
        for (int i = 0; i < hotbarSize; i++) hotbarSlots[i] = new InventorySlot(null, 0);

        inventorySlots = new InventorySlot[inventorySize];
        for (int i = 0; i < inventorySize; i++) inventorySlots[i] = new InventorySlot(null, 0);
    }

    /// <summary>
    /// Item in the currently selected hotbar slot, or null when it is empty.
    /// </summary>
    public ItemData GetActiveItem()
    {
        InventorySlot activeSlot = GetActiveSlot();
        return activeSlot != null && !activeSlot.isEmpty ? activeSlot.item : null;
    }

    /// <summary>
    /// The slot object of the currently selected hotbar slot. Returns null
    /// instead of throwing IndexOutOfRange when the array is empty or the
    /// stored index drifted out of range (it is clamped on every access).
    /// </summary>
    public InventorySlot GetActiveSlot()
    {
        if (hotbarSlots == null || hotbarSlots.Length == 0) return null;

        activeSlotIndex = Mathf.Clamp(activeSlotIndex, 0, hotbarSlots.Length - 1);
        return hotbarSlots[activeSlotIndex];
    }

    /// <summary>
    /// Moves the hotbar selection by "direction" (+1 = next, -1 = previous)
    /// and wraps around at both ends. The event only fires on a real change so
    /// the UI is not repainted needlessly.
    /// </summary>
    public void ChangeActiveSlot(int direction)
    {
        int previousIndex = activeSlotIndex;
        activeSlotIndex += direction;

        if (activeSlotIndex < 0)
        {
            activeSlotIndex = hotbarSize - 1;
        }
        else if (activeSlotIndex >= hotbarSize)
        {
            activeSlotIndex = 0;
        }

        if (activeSlotIndex != previousIndex)
        {
            OnActiveSlotChanged?.Invoke();
        }
    }

    public bool UseActiveItem()
    {
        InventorySlot activeSlot = GetActiveSlot();
        if (activeSlot == null || activeSlot.isEmpty) return false;

        if (activeSlot.item.itemType != ItemType.Seed) return false;

        return ConsumeOne(activeSlot);
    }

    public bool ConsumeOne(InventorySlot slot)
    {
        if (slot == null || slot.isEmpty) return false;

        slot.count--;
        if (slot.count <= 0) slot.Clear();

        OnInventoryChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// Removes up to the specified amount from a slot and notifies listeners.
    /// </summary>
    public bool RemoveFromSlot(InventorySlot slot, int amount)
    {
        if (slot == null || slot.isEmpty || amount <= 0) return false;

        int take = Mathf.Min(slot.count, amount);
        slot.count -= take;
        if (slot.count <= 0) slot.Clear();

        OnInventoryChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// Adds as many units as fit (topping up existing stacks first) and returns the accepted count.
    /// </summary>
    public int AddItemAmount(ItemData item, int count)
    {
        if (item == null || count <= 0) return 0;

        int remaining = InternalAdd(item, count);
        int added = count - remaining;

        if (added > 0)
        {
            EncyclopediaManager.GetOrCreateInstance().MarkDiscovered(item);
            OnInventoryChanged?.Invoke();
        }
        return added;
    }

    /// <summary>
    /// Returns true if at least 1 unit of the given item can fit in the hotbar or backpack.
    /// </summary>
    public bool CanAcceptAny(ItemData item)
    {
        if (item == null) return false;
        int maxStack = item.GetMaxStackSize();

        if (item.isStackable)
        {
            if (HasStackRoomIn(hotbarSlots, item, maxStack) || HasStackRoomIn(inventorySlots, item, maxStack))
                return true;
        }

        return HasEmptySlotIn(hotbarSlots) || HasEmptySlotIn(inventorySlots);
    }

    private static bool HasStackRoomIn(InventorySlot[] slots, ItemData item, int maxStack)
    {
        if (slots == null) return false;
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i] != null && !slots[i].isEmpty && slots[i].item == item && slots[i].count < maxStack)
                return true;
        }
        return false;
    }

    private static bool HasEmptySlotIn(InventorySlot[] slots)
    {
        if (slots == null) return false;
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i] != null && slots[i].isEmpty) return true;
        }
        return false;
    }

    /// <summary>
    /// Convenience wrapper: true only when the WHOLE amount fitted. A partial
    /// add returns false but still leaves the accepted units in the inventory
    /// (see AddItemAmount).
    /// </summary>
    public bool AddItem(ItemData item, int count)
    {
        return AddItemAmount(item, count) == count;
    }

    /// <summary>
    /// Total number of units of an item across the hotbar and the backpack.
    /// Used by shops to know how much the player can sell.
    /// </summary>
    public int GetItemCount(ItemData item)
    {
        if (item == null) return 0;

        return CountIn(hotbarSlots, item) + CountIn(inventorySlots, item);
    }

    /// <summary>
    /// Removes up to "count" units of an item from the hotbar and the backpack.
    /// Returns false (and changes nothing) when the player does not own that
    /// many units, so a shop can never pay for items it failed to take.
    /// </summary>
    public bool RemoveItem(ItemData item, int count)
    {
        if (item == null || count <= 0) return false;
        if (GetItemCount(item) < count) return false;

        int remaining = RemoveFrom(hotbarSlots, item, count);
        remaining = RemoveFrom(inventorySlots, item, remaining);

        // Clear slots in place to preserve array length and cached UI references.
        if (remaining == count) return false;

        OnInventoryChanged?.Invoke();
        return true;
    }

    private static int CountIn(InventorySlot[] slots, ItemData item)
    {
        if (slots == null) return 0;

        int total = 0;

        for (int i = 0; i < slots.Length; i++)
        {
            InventorySlot slot = slots[i];
            if (slot == null || slot.item != item || slot.count <= 0) continue;

            total += slot.count;
        }

        return total;
    }

    private static int RemoveFrom(InventorySlot[] slots, ItemData item, int amount)
    {
        if (slots == null) return amount;

        for (int i = 0; i < slots.Length && amount > 0; i++)
        {
            InventorySlot slot = slots[i];
            if (slot == null || slot.item != item || slot.count <= 0) continue;

            int removed = Mathf.Min(slot.count, amount);
            slot.count -= removed;
            amount -= removed;

            if (slot.count <= 0) slot.Clear();
        }

        return amount;
    }

    private int InternalAdd(ItemData item, int count)
    {
        int remaining = count;

        if (item.isStackable)
        {
            int maxStack = item.GetMaxStackSize();

            remaining -= StackInto(hotbarSlots, item, remaining, maxStack);
            if (remaining <= 0) return 0;

            remaining -= StackInto(inventorySlots, item, remaining, maxStack);
            if (remaining <= 0) return 0;
        }

        remaining -= FillEmptySlots(hotbarSlots, item, remaining);
        if (remaining <= 0) return 0;

        remaining -= FillEmptySlots(inventorySlots, item, remaining);

        return remaining;
    }

    /// <summary>
    /// Tops up existing stacks of the same item up to "maxStack" and returns
    /// the number of units moved.
    /// </summary>
    private static int StackInto(InventorySlot[] slots, ItemData item, int amount, int maxStack)
    {
        if (slots == null) return 0;

        int added = 0;

        for (int i = 0; i < slots.Length && amount > 0; i++)
        {
            InventorySlot slot = slots[i];
            if (slot == null || slot.item != item) continue;

            int space = maxStack - slot.count;
            if (space <= 0) continue;

            int moved = Mathf.Min(space, amount);
            slot.count += moved;
            amount -= moved;
            added += moved;
        }

        return added;
    }

    /// <summary>
    /// Places up to one stack per empty slot and returns the number of units
    /// moved. The slot OBJECT is modified in place (no new InventorySlot is
    /// created) so references already handed to the UI stay valid.
    /// </summary>
    private static int FillEmptySlots(InventorySlot[] slots, ItemData item, int amount)
    {
        if (slots == null) return 0;

        int added = 0;
        int maxStack = item.GetMaxStackSize();

        for (int i = 0; i < slots.Length && amount > 0; i++)
        {
            InventorySlot slot = slots[i];
            if (slot == null || !slot.isEmpty) continue;

            int moved = Mathf.Min(maxStack, amount);
            slot.item = item;
            slot.count = moved;
            amount -= moved;
            added += moved;
        }

        return added;
    }

    /// <summary>
    /// Swaps the contents of two slots (drag &amp; drop) and notifies listeners.
    /// Two stacks of the SAME stackable item are merged instead of swapped: the
    /// amounts are added together and whatever does not fit in the destination
    /// stays in the source slot.
    /// </summary>
    public void SwapSlots(InventorySlot slotA, InventorySlot slotB)
    {
        if (slotA == null || slotB == null || slotA == slotB) return;

        if (CanMergeStacks(slotA, slotB))
        {
            int moved = MergeStacks(slotA, slotB);

            // Skip notification if the destination stack was already full.
            if (moved > 0) OnInventoryChanged?.Invoke();
            return;
        }

        SwapSlotContents(slotA, slotB);
        OnInventoryChanged?.Invoke();
    }

    /// <summary>
    /// Notifies listeners after external UI components modify slots directly.
    /// </summary>
    public void NotifyInventoryChanged()
    {
        OnInventoryChanged?.Invoke();
    }

    /// <summary>
    /// True when both slots hold the same stackable item, which means a drag
    /// should merge instead of swap. Non-stackable items and empty slots are
    /// always swapped.
    /// </summary>
    private static bool CanMergeStacks(InventorySlot source, InventorySlot destination)
    {
        if (source == null || destination == null) return false;
        if (source.isEmpty || destination.isEmpty) return false;
        if (source.item != destination.item) return false;

        return source.item.isStackable;
    }

    /// <summary>
    /// Moves as many units as the destination can still take and returns the
    /// number moved (0 = destination already full). Whatever is left stays in
    /// the source slot.
    /// </summary>
    private static int MergeStacks(InventorySlot source, InventorySlot destination)
    {
        int space = destination.item.GetMaxStackSize() - destination.count;
        if (space <= 0) return 0;

        int moved = Mathf.Min(source.count, space);

        destination.count += moved;
        source.count -= moved;

        if (source.count <= 0) source.Clear();

        return moved;
    }

    private static void SwapSlotContents(InventorySlot slotA, InventorySlot slotB)
    {
        ItemData tempItem = slotA.item;
        int tempCount = slotA.count;

        slotA.item = slotB.item;
        slotA.count = slotB.count;

        slotB.item = tempItem;
        slotB.count = tempCount;
    }

    /// <summary>
    /// Serializes occupied slots with both stable item IDs and legacy asset names for backward compatibility.
    /// </summary>
    public List<InventorySlotSaveData> GetInventorySaveData()
    {
        List<InventorySlotSaveData> list = new List<InventorySlotSaveData>();

        for (int i = 0; i < hotbarSlots.Length; i++)
        {
            if (!hotbarSlots[i].isEmpty && hotbarSlots[i].item != null && hotbarSlots[i].count > 0)
            {
                list.Add(new InventorySlotSaveData
                {
                    slotIndex = i,
                    isHotbar = true,
                    itemId = hotbarSlots[i].item.GetStableId(),
                    itemName = hotbarSlots[i].item.name,
                    count = hotbarSlots[i].count
                });
            }
        }

        for (int i = 0; i < inventorySlots.Length; i++)
        {
            if (!inventorySlots[i].isEmpty && inventorySlots[i].item != null && inventorySlots[i].count > 0)
            {
                list.Add(new InventorySlotSaveData
                {
                    slotIndex = i,
                    isHotbar = false,
                    itemId = inventorySlots[i].item.GetStableId(),
                    itemName = inventorySlots[i].item.name,
                    count = inventorySlots[i].count
                });
            }
        }

#if UNITY_EDITOR
        Debug.Log($"[SaveManager] Envanterden {list.Count} adet eşya kaydedilmek üzere paketlendi.");
#endif
        return list;
    }

    /// <summary>
    /// Restores inventory slots from save data after validating the database and save list.
    /// </summary>
    public void LoadInventoryFromSave(List<InventorySlotSaveData> savedList, int activeIndex, ItemDatabase database)
    {
        // Validate database and list before clearing slots to prevent wiping inventory on missing assets.
        if (database == null)
        {
            Debug.LogError("[InventoryManager] ItemDatabase bulunamadı; envanter yüklenemedi (mevcut envanter korundu).");
            return;
        }

        if (savedList == null)
        {
            Debug.LogWarning("[InventoryManager] Kayıtta envanter listesi yok; mevcut envanter korundu.");
            return;
        }

        for (int i = 0; i < hotbarSlots.Length; i++) hotbarSlots[i].Clear();
        for (int i = 0; i < inventorySlots.Length; i++) inventorySlots[i].Clear();

        int loadedCount = 0;

        foreach (var slotData in savedList)
        {
            if (slotData == null) continue;
            if (string.IsNullOrEmpty(slotData.itemId) && string.IsNullOrEmpty(slotData.itemName)) continue;

            // Resolve by stable ID first, falling back to legacy asset name for older saves.
            ItemData foundItem = database.Resolve(slotData.itemId, slotData.itemName);
            if (foundItem == null)
            {
                continue;
            }

            InventorySlot[] targetSlots = slotData.isHotbar ? hotbarSlots : inventorySlots;
            if (slotData.slotIndex < 0 || slotData.slotIndex >= targetSlots.Length) continue;

            InventorySlot slot = targetSlots[slotData.slotIndex];
            if (slot == null || !slot.isEmpty) continue;

            // Clamp count to valid stack bounds to guard against corrupted save data.
            slot.item = foundItem;
            slot.count = Mathf.Clamp(slotData.count, 1, foundItem.GetMaxStackSize());
            loadedCount++;
        }

        activeSlotIndex = Mathf.Clamp(activeIndex, 0, Mathf.Max(0, hotbarSlots.Length - 1));
        OnInventoryChanged?.Invoke();
        OnActiveSlotChanged?.Invoke();
#if UNITY_EDITOR
        Debug.Log($"[InventoryManager] Envanter başarıyla giydirildi! Yüklenen eşya sayısı: {loadedCount}");
#endif
    }
}

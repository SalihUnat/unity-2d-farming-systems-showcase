/// <summary>
/// Common storage interface shared by interior and outdoor chest/container objects so StorageUI can open either seamlessly.
/// </summary>
public interface IStorageContainer
{
    ItemData SourceItem { get; }
    InventorySlot[] GetStorageSlots();
    int AddToStorage(ItemData item, int count);
    bool RemoveFromStorageSlot(int slotIndex, int count);
}

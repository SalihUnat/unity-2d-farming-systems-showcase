using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

public partial class InteriorBuildController
{
    /// <summary>
    /// Returns all items referenced in the current session (installed at start, removed, or staged)
    /// so the toolbar can immediately display refunded items.
    /// </summary>
    public IEnumerable<ItemData> GetAllKnownSessionItems()
    {
        cachedSessionItems.Clear();
        foreach (var kvp in sessionStartFloorItems) if (kvp.Value != null) cachedSessionItems.Add(kvp.Value);
        foreach (var kvp in sessionStartWallItems) if (kvp.Value != null) cachedSessionItems.Add(kvp.Value);
        foreach (var kvp in workingFloorItems) if (kvp.Value != null) cachedSessionItems.Add(kvp.Value);
        foreach (var kvp in workingWallItems) if (kvp.Value != null) cachedSessionItems.Add(kvp.Value);
        for (int i = 0; i < stagedPlacedObjects.Count; i++)
        {
            if (stagedPlacedObjects[i] != null && stagedPlacedObjects[i].SourceItem != null)
                cachedSessionItems.Add(stagedPlacedObjects[i].SourceItem);
        }
        for (int i = 0; i < sessionRemovedPlacedObjects.Count; i++)
        {
            if (sessionRemovedPlacedObjects[i] != null && sessionRemovedPlacedObjects[i].SourceItem != null)
                cachedSessionItems.Add(sessionRemovedPlacedObjects[i].SourceItem);
        }
        return cachedSessionItems;
    }

    /// <summary>
    /// Returns the net item delta for this session (sessionCurrentCount - sessionStartCount);
    /// positive values consume inventory, negative values refund it.
    /// </summary>
    public int GetNetDeltaInSession(ItemData item)
    {
        if (item == null) return 0;

        if (item.itemType == ItemType.Flooring || item.itemType == ItemType.Wallpaper)
        {
            int startCount = 0;
            int currentCount = 0;

            if (item.itemType == ItemType.Flooring)
            {
                foreach (var kvp in sessionStartFloorItems) if (kvp.Value == item) startCount++;
                foreach (var kvp in workingFloorItems) if (kvp.Value == item) currentCount++;
            }
            else
            {
                foreach (var kvp in sessionStartWallItems) if (kvp.Value == item) startCount++;
                foreach (var kvp in workingWallItems) if (kvp.Value == item) currentCount++;
            }

            return currentCount - startCount;
        }
        else if (item.itemType == ItemType.Decoration || item.itemType == ItemType.Functional)
        {
            int stagedCount = 0;
            for (int i = 0; i < stagedPlacedObjects.Count; i++)
            {
                if (stagedPlacedObjects[i] != null && stagedPlacedObjects[i].SourceItem == item)
                {
                    stagedCount++;
                }
            }

            int removedCount = 0;
            for (int i = 0; i < sessionRemovedPlacedObjects.Count; i++)
            {
                if (sessionRemovedPlacedObjects[i] != null && sessionRemovedPlacedObjects[i].SourceItem == item)
                {
                    removedCount++;
                }
            }

            return stagedCount - removedCount;
        }

        return 0;
    }

    /// <summary>
    /// Returns available placement count accounting for both inventory stock and net session changes.
    /// </summary>
    public int GetRemainingItemCount(ItemData item)
    {
        if (item == null) return 0;
        int totalInInventory = InventoryManager.Instance != null ? InventoryManager.Instance.GetItemCount(item) : 0;
        int netDelta = GetNetDeltaInSession(item);
        return Mathf.Max(0, totalInInventory - netDelta);
    }

    public void EnterBuildMode()
    {
        if (ActiveFloorsTilemap == null) return;

        IsBuildModeActive = true;
        originalFloorTiles.Clear();
        originalWallTiles.Clear();
        sessionStartFloorItems.Clear();
        sessionStartWallItems.Clear();
        workingFloorItems.Clear();
        workingFloorVariations.Clear();
        workingWallItems.Clear();
        workingWallVariations.Clear();
        stagedPlacedObjects.Clear();
        sessionRemovedPlacedObjects.Clear();
        currentRotationIndex = 0;
        CollectExistingPlacedObjects();
        if (currentRoom != null) currentRoom.RebuildOccupiedCells();

        if (currentRoom != null)
        {
            currentRoom.InitializeBaseTiles();
            foreach (var kvp in currentRoom.InstalledFloorItems)
            {
                sessionStartFloorItems[kvp.Key] = kvp.Value;
                workingFloorItems[kvp.Key] = kvp.Value;
            }
            foreach (var kvp in currentRoom.InstalledFloorVariations)
            {
                workingFloorVariations[kvp.Key] = kvp.Value;
            }
            foreach (var kvp in currentRoom.InstalledWallItems)
            {
                sessionStartWallItems[kvp.Key] = kvp.Value;
                workingWallItems[kvp.Key] = kvp.Value;
            }
            foreach (var kvp in currentRoom.InstalledWallVariations)
            {
                workingWallVariations[kvp.Key] = kvp.Value;
            }
        }

        // Snapshot raw tilemap visuals so cancelling restores the exact pre-session state.
        Tilemap floorsMap = ActiveFloorsTilemap;
        Tilemap wallsMap = ActiveWallsTilemap;
        if (floorsMap != null)
        {
            foreach (var pos in floorsMap.cellBounds.allPositionsWithin)
            {
                if (floorsMap.HasTile(pos)) originalFloorTiles[pos] = floorsMap.GetTile(pos);
            }
        }
        RefreshInteriorSurfaceGrid();
        if (wallsMap != null)
        {
            foreach (var pos in wallsMap.cellBounds.allPositionsWithin)
            {
                if (wallsMap.HasTile(pos)) originalWallTiles[pos] = wallsMap.GetTile(pos);
            }
        }

        ResolvePlayerReferences();
        if (playerTransform != null)
        {
            entryPlayerPosition = playerTransform.position;
        }
        if (movementManager != null) movementManager.canMove = false;
        if (playerRigidbody != null)
        {
            playerRigidbody.linearVelocity = Vector2.zero;
            playerRigidbody.simulated = false;
        }
        if (playerInteraction != null) playerInteraction.enabled = false;
        if (playerVisuals != null) playerVisuals.SetActive(false);

        TimeManager.Instance?.SetTimePause(true);

        foreach (var obj in allPlacedObjects)
        {
            if (obj != null) obj.SetEditMode(true);
        }

        if (gameplayHUDToHide != null) gameplayHUDToHide.SetActive(false);
        if (miniToolbarUI != null) miniToolbarUI.gameObject.SetActive(true);
        EnsureCursorVisuals();
        EnsureGhostPreviewRenderer();
        if (gridCursorHighlight != null) gridCursorHighlight.gameObject.SetActive(true);

        SetupBuildCamera();

        UpdatePromptHUD();
        UpdateCursorHighlight();
    }

    private bool AreTileDictionariesEqual(Dictionary<Vector3Int, ItemData> a, Dictionary<Vector3Int, ItemData> b)
    {
        if (a.Count != b.Count) return false;
        foreach (var pair in a)
        {
            if (!b.TryGetValue(pair.Key, out ItemData val) || val != pair.Value)
                return false;
        }
        return true;
    }

    public void RequestExitBuildMode()
    {
        EscapeInputBlocker.ConsumeEscapeThisFrame();

        bool floorModified = !AreTileDictionariesEqual(sessionStartFloorItems, workingFloorItems);
        bool wallModified = !AreTileDictionariesEqual(sessionStartWallItems, workingWallItems);
        bool objectsModified = (stagedPlacedObjects.Count > 0 || sessionRemovedPlacedObjects.Count > 0);

        if (floorModified || wallModified || objectsModified)
        {
            if (ConfirmationModal.Instance != null)
            {
                ConfirmationModal.Instance.Show(
                    LocalizationManager.Get("build.confirm_save_message"),
                    ConfirmChanges,
                    LocalizationManager.Get("build.confirm_save_title"),
                    LocalizationManager.Get("build.confirm_save_button"),
                    LocalizationManager.Get("build.confirm_discard_button"),
                    CancelChanges
                );
            }
            else
            {
                ConfirmChanges();
            }
        }
        else
        {
            ExitBuildModeInstant();
        }
    }

    private void ConfirmChanges()
    {
        if (InventoryManager.Instance != null)
        {
            foreach (var item in GetAllKnownSessionItems())
            {
                if (item == null) continue;
                if (item.itemType == ItemType.Flooring || item.itemType == ItemType.Wallpaper)
                {
                    int netDelta = GetNetDeltaInSession(item);
                    if (netDelta > 0)
                    {
                        InventoryManager.Instance.RemoveItem(item, netDelta);
                    }
                    else if (netDelta < 0)
                    {
                        InventoryManager.Instance.AddItem(item, Mathf.Abs(netDelta));
                    }
                }
            }

            foreach (var placed in stagedPlacedObjects)
            {
                if (placed != null && placed.SourceItem != null)
                {
                    InventoryManager.Instance.RemoveItem(placed.SourceItem, 1);
                    placed.IsTemporary = false;
                }
            }

            foreach (var removed in sessionRemovedPlacedObjects)
            {
                if (removed != null && removed.SourceItem != null)
                {
                    InventoryManager.Instance.AddItem(removed.SourceItem, 1);
                    Destroy(removed.gameObject);
                }
            }
        }

        if (currentRoom != null)
        {
            currentRoom.InstalledFloorItems.Clear();
            foreach (var kvp in workingFloorItems)
            {
                currentRoom.InstalledFloorItems[kvp.Key] = kvp.Value;
            }
            currentRoom.InstalledFloorVariations.Clear();
            foreach (var kvp in workingFloorVariations)
            {
                currentRoom.InstalledFloorVariations[kvp.Key] = kvp.Value;
            }

            currentRoom.InstalledWallItems.Clear();
            foreach (var kvp in workingWallItems)
            {
                currentRoom.InstalledWallItems[kvp.Key] = kvp.Value;
            }
            currentRoom.InstalledWallVariations.Clear();
            foreach (var kvp in workingWallVariations)
            {
                currentRoom.InstalledWallVariations[kvp.Key] = kvp.Value;
            }
            currentRoom.RebuildOccupiedCells();
        }

        sessionStartFloorItems.Clear();
        sessionStartWallItems.Clear();
        workingFloorItems.Clear();
        workingFloorVariations.Clear();
        workingWallItems.Clear();
        workingWallVariations.Clear();
        originalFloorTiles.Clear();
        originalWallTiles.Clear();
        stagedPlacedObjects.Clear();
        sessionRemovedPlacedObjects.Clear();

        miniToolbarUI?.RefreshToolbar();
        ExitBuildModeInstant();
    }

    private void CancelChanges()
    {
        Tilemap floorsMap = ActiveFloorsTilemap;
        Tilemap wallsMap = ActiveWallsTilemap;

        if (floorsMap != null)
        {
            foreach (var pair in originalFloorTiles)
            {
                floorsMap.SetTile(pair.Key, pair.Value);
            }
        }

        if (wallsMap != null)
        {
            foreach (var pair in originalWallTiles)
            {
                wallsMap.SetTile(pair.Key, pair.Value);
            }
        }

        foreach (var placed in stagedPlacedObjects)
        {
            if (placed != null)
            {
                allPlacedObjects.Remove(placed);
                if (currentRoom != null) currentRoom.UnregisterFurniture(placed);
                Destroy(placed.gameObject);
            }
        }

        foreach (var removed in sessionRemovedPlacedObjects)
        {
            if (removed != null)
            {
                removed.gameObject.SetActive(true);
                allPlacedObjects.Add(removed);
                if (currentRoom != null) currentRoom.RegisterFurniture(removed);
            }
        }

        if (currentRoom != null) currentRoom.RebuildOccupiedCells();

        sessionStartFloorItems.Clear();
        sessionStartWallItems.Clear();
        workingFloorItems.Clear();
        workingFloorVariations.Clear();
        workingWallItems.Clear();
        workingWallVariations.Clear();
        originalFloorTiles.Clear();
        originalWallTiles.Clear();
        stagedPlacedObjects.Clear();
        sessionRemovedPlacedObjects.Clear();

        if (AudioManager.Instance != null)
        {
            if (revertTileSFX != null) AudioManager.Instance.PlaySFX(revertTileSFX, 1f, 0f);
            else AudioManager.Instance.PlayFurnitureRemoveSFX();
        }

        miniToolbarUI?.RefreshToolbar();
        ExitBuildModeInstant();
    }

    private void ExitBuildModeInstant()
    {
        IsBuildModeActive = false;

        TimeManager.Instance?.SetTimePause(false);

        ResolvePlayerReferences();
        if (playerTransform != null)
        {
            playerTransform.position = entryPlayerPosition;
        }
        if (playerRigidbody != null)
        {
            playerRigidbody.linearVelocity = Vector2.zero;
            playerRigidbody.simulated = true;
        }
        if (playerVisuals != null) playerVisuals.SetActive(true);
        if (movementManager != null) movementManager.canMove = true;
        if (playerInteraction != null) playerInteraction.enabled = true;

        foreach (var obj in allPlacedObjects)
        {
            if (obj != null) obj.SetEditMode(false);
        }

        if (gameplayHUDToHide != null) gameplayHUDToHide.SetActive(true);
        if (miniToolbarUI != null) miniToolbarUI.gameObject.SetActive(false);
        if (gridCursorHighlight != null) gridCursorHighlight.gameObject.SetActive(false);
        if (ghostObjectPreview != null)
        {
            ghostObjectPreview.gameObject.SetActive(false);
            ghostObjectPreview.transform.rotation = Quaternion.identity;
        }
        if (ghostObjectPreviewTop != null) ghostObjectPreviewTop.gameObject.SetActive(false);

        RestoreCamera();
        PlacementGridOverlay.Instance?.Hide();

        UpdatePromptHUD();
    }
}

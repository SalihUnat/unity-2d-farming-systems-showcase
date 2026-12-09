using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Tilemaps;

public partial class InteriorBuildController
{
    private Tilemap GetCurrentTargetTilemap()
    {
        if (activeSelectedItem != null && activeSelectedItem.itemType == ItemType.Wallpaper)
        {
            return ActiveWallsTilemap;
        }
        return ActiveFloorsTilemap;
    }

    /// <summary>
    /// Walks downward from hoveredCell to find the bottom anchorCell and returns all contiguous wall cells upward.
    /// </summary>
    public List<Vector3Int> GetWallColumnCells(Vector3Int hoveredCell, out Vector3Int anchorCell)
    {
        if (currentRoom != null)
        {
            return currentRoom.GetWallColumnCells(hoveredCell, out anchorCell);
        }

        cachedWallColumnCells.Clear();
        Tilemap wallsMap = ActiveWallsTilemap;
        if (wallsMap == null || !wallsMap.HasTile(hoveredCell))
        {
            anchorCell = hoveredCell;
            return cachedWallColumnCells;
        }

        Vector3Int cur = hoveredCell;
        while (wallsMap.HasTile(cur + Vector3Int.down))
        {
            cur += Vector3Int.down;
        }
        anchorCell = cur;

        while (wallsMap.HasTile(cur))
        {
            cachedWallColumnCells.Add(cur);
            cur += Vector3Int.up;
        }

        return cachedWallColumnCells;
    }

    private void PaintTileAt(Tilemap tilemap, Vector3Int cellPos)
    {
        if (activeSelectedItem == null || tilemap == null) return;

        if (activeSelectedItem.itemType == ItemType.Wallpaper)
        {
            Tilemap wallsMap = ActiveWallsTilemap;
            if (wallsMap == null) return;

            List<Vector3Int> columnCells = GetWallColumnCells(cellPos, out Vector3Int anchorCell);
            if (columnCells == null || columnCells.Count < 2) return;

            activeSelectedItem.GetWallTilesForVariation(currentVariationIndex, out TileBase bottomTile, out TileBase topTile);
            if (bottomTile == null) return;
            if (topTile == null) topTile = bottomTile;

            bool hasPrevious = workingWallItems.TryGetValue(anchorCell, out ItemData prevItem);
            bool isSameItem = hasPrevious && prevItem == activeSelectedItem;

            if (isSameItem)
            {
                // Variation-only update on an already painted column costs no extra stock.
                bool anyDifferent = false;
                for (int i = 0; i < columnCells.Count; i++)
                {
                    TileBase expected = (i == 0) ? bottomTile : topTile;
                    if (wallsMap.GetTile(columnCells[i]) != expected)
                    {
                        anyDifferent = true;
                        break;
                    }
                }
                if (!anyDifferent) return;

                wallsMap.SetTile(columnCells[0], bottomTile);
                for (int i = 1; i < columnCells.Count; i++)
                {
                    wallsMap.SetTile(columnCells[i], topTile);
                }
                workingWallVariations[anchorCell] = currentVariationIndex;

                PlayPaintFeedbackSFX();
                return;
            }

            if (GetRemainingItemCount(activeSelectedItem) <= 0)
            {
                return;
            }

            wallsMap.SetTile(columnCells[0], bottomTile);
            for (int i = 1; i < columnCells.Count; i++)
            {
                wallsMap.SetTile(columnCells[i], topTile);
            }

            // A full vertical wall column consumes 1 wallpaper item keyed by its anchorCell.
            workingWallItems[anchorCell] = activeSelectedItem;
            workingWallVariations[anchorCell] = currentVariationIndex;

            PlayPaintFeedbackSFX();
            miniToolbarUI?.RefreshToolbar();
            return;
        }

        TileBase targetTile = activeSelectedItem.GetVariationTile(currentVariationIndex);
        if (targetTile == null || !tilemap.HasTile(cellPos)) return;

        TileBase currentTile = tilemap.GetTile(cellPos);

        bool hasPrevFloor = workingFloorItems.TryGetValue(cellPos, out ItemData prevFloor);
        bool isSameFloor = hasPrevFloor && prevFloor == activeSelectedItem;

        if (isSameFloor)
        {
            if (currentTile == targetTile) return;
            tilemap.SetTile(cellPos, targetTile);
            workingFloorVariations[cellPos] = currentVariationIndex;
            PlayPaintFeedbackSFX();
            return;
        }

        if (GetRemainingItemCount(activeSelectedItem) <= 0)
        {
            return;
        }

        tilemap.SetTile(cellPos, targetTile);
        workingFloorItems[cellPos] = activeSelectedItem;
        workingFloorVariations[cellPos] = currentVariationIndex;

        PlayPaintFeedbackSFX();
        miniToolbarUI?.RefreshToolbar();
    }

    private void PlayPaintFeedbackSFX()
    {
        if (AudioManager.Instance == null) return;
        if (paintTileSFX != null) AudioManager.Instance.PlaySFX(paintTileSFX, 0.7f, 0.05f);
        else AudioManager.Instance.PlayFurniturePlaceSFX();
    }

    private void PlayRevertFeedbackSFX()
    {
        if (AudioManager.Instance == null) return;
        if (revertTileSFX != null) AudioManager.Instance.PlaySFX(revertTileSFX, 0.7f, 0.05f);
        else AudioManager.Instance.PlayFurnitureRemoveSFX();
    }

    /// <summary>
    /// Reverts a player-placed tile back to its base tile and stages it for inventory refund.
    /// </summary>
    private bool TryRevertTileAt(Vector3Int cellPos)
    {
        Tilemap floorsMap = ActiveFloorsTilemap;
        Tilemap wallsMap = ActiveWallsTilemap;

        if (TryRevertSingleMapTile(wallsMap, cellPos, false)) return true;
        if (TryRevertSingleMapTile(floorsMap, cellPos, true)) return true;

        return false;
    }

    private bool TryRevertSingleMapTile(Tilemap tilemap, Vector3Int cellPos, bool isFloor)
    {
        if (tilemap == null) return false;

        if (!isFloor)
        {
            List<Vector3Int> columnCells = GetWallColumnCells(cellPos, out Vector3Int anchorCell);
            if (workingWallItems.TryGetValue(anchorCell, out ItemData _))
            {
                for (int i = 0; i < columnCells.Count; i++)
                {
                    Vector3Int c = columnCells[i];
                    TileBase baseTile = null;
                    if (currentRoom != null)
                    {
                        baseTile = currentRoom.GetBaseWallTile(c);
                    }
                    else
                    {
                        originalWallTiles.TryGetValue(c, out baseTile);
                    }

                    if (baseTile != null)
                    {
                        tilemap.SetTile(c, baseTile);
                    }
                }

                workingWallItems.Remove(anchorCell);
                workingWallVariations.Remove(anchorCell);

                PlayRevertFeedbackSFX();
                miniToolbarUI?.RefreshToolbar();
                return true;
            }
            return false;
        }
        else
        {
            if (!tilemap.HasTile(cellPos)) return false;

            if (workingFloorItems.TryGetValue(cellPos, out ItemData _))
            {
                TileBase baseTile = null;
                if (currentRoom != null)
                {
                    baseTile = currentRoom.GetBaseFloorTile(cellPos);
                }
                else
                {
                    originalFloorTiles.TryGetValue(cellPos, out baseTile);
                }

                if (baseTile != null)
                {
                    tilemap.SetTile(cellPos, baseTile);
                }

                workingFloorItems.Remove(cellPos);
                workingFloorVariations.Remove(cellPos);

                PlayRevertFeedbackSFX();
                miniToolbarUI?.RefreshToolbar();
                return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Validates furniture placement against surface rules, existing furniture/rugs,
    /// door clearance, player feet collision, and room bounds.
    /// </summary>
    public bool CanPlaceFurnitureAt(Vector3Int anchorCell, ItemData item, int rotationIndex, out List<Vector3Int> occupiedCells)
    {
        occupiedCells = new List<Vector3Int>();
        if (item == null) return false;

        Tilemap floorsMap = ActiveFloorsTilemap;
        Tilemap wallsMap = ActiveWallsTilemap;
        Tilemap primaryMap = (item.PlacementSurface == PlacementSurface.WallOnly) ? wallsMap : floorsMap;
        if (primaryMap == null) primaryMap = floorsMap != null ? floorsMap : wallsMap;
        if (primaryMap == null) return false;

        if (GetRemainingItemCount(item) <= 0) return false;

        Vector2Int fp = item.GetEffectiveFootprint(rotationIndex);
        occupiedCells = PlacedInteriorObject.GetOccupiedCells(anchorCell, fp, 0);
        if (occupiedCells == null || occupiedCells.Count == 0) return false;

        int w = fp.x;
        int h = fp.y;

        bool isRug = item.IsRug || item.PlacementSurface == PlacementSurface.FloorOrRug;
        bool isWall = item.PlacementSurface == PlacementSurface.WallOnly;

        List<DoorTeleport> roomDoors = currentRoom != null ? currentRoom.GetRoomDoors() : null;
        Bounds? playerFeetBounds = GetPlayerFeetBounds();

        foreach (var checkCell in occupiedCells)
        {
            if (currentRoom != null)
            {
                if (!currentRoom.IsCellBuildable(checkCell, item.PlacementSurface)) return false;
            }
            else
            {
                switch (item.PlacementSurface)
                {
                    case PlacementSurface.FloorOnly:
                    case PlacementSurface.FloorOrRug:
                        if (floorsMap == null || !floorsMap.HasTile(checkCell)) return false;
                        break;

                    case PlacementSurface.WallOnly:
                        if (wallsMap == null || !wallsMap.HasTile(checkCell)) return false;
                        break;
                }
            }

            for (int i = 0; i < allPlacedObjects.Count; i++)
            {
                var placed = allPlacedObjects[i];
                if (placed == null || !placed.gameObject.activeSelf) continue;
                if (!placed.OccupiesCell(checkCell)) continue;

                bool placedIsWall = placed.SourceItem != null && placed.SourceItem.PlacementSurface == PlacementSurface.WallOnly;
                if (isWall != placedIsWall) continue;

                bool placedIsRug = placed.SourceItem != null && (placed.SourceItem.IsRug || placed.SourceItem.PlacementSurface == PlacementSurface.FloorOrRug);

                if (isRug)
                {
                    // Rugs cannot overlap any existing furniture or other rugs.
                    return false;
                }
                else
                {
                    // Solid furniture may sit on top of rugs, but not on other solid furniture.
                    if (!placedIsRug) return false;
                }
            }

            Vector3 cellCenter = primaryMap.GetCellCenterWorld(checkCell);
            Vector3 worldCellSize = GetWorldCellSize(primaryMap, checkCell);
            Bounds cellBounds = new Bounds(cellCenter, new Vector3(worldCellSize.x * 0.95f, worldCellSize.y * 0.95f, 1f));

            if (roomDoors != null)
            {
                for (int i = 0; i < roomDoors.Count; i++)
                {
                    var door = roomDoors[i];
                    if (door == null) continue;
                    Collider2D doorCol = door.GetComponent<Collider2D>();
                    if (doorCol != null && doorCol.bounds.Intersects(cellBounds))
                    {
                        return false;
                    }
                }
            }

            if (!item.isWalkable && !isRug && !isWall && playerFeetBounds.HasValue)
            {
                if (playerFeetBounds.Value.Intersects(cellBounds))
                {
                    return false;
                }
            }
        }

        Collider2D bounds = ActiveRoomBounds;
        if (bounds != null)
        {
            Vector3 worldCellSize = GetWorldCellSize(primaryMap, anchorCell);
            Vector3 worldMin = primaryMap.CellToWorld(anchorCell);
            Vector3 worldMax = worldMin + new Vector3(w * worldCellSize.x, h * worldCellSize.y, 0f);
            Vector3 worldCenter = (worldMin + worldMax) * 0.5f;

            if (!bounds.OverlapPoint(worldCenter)) return false;
            if (!bounds.OverlapPoint(worldMin + new Vector3(0.05f, 0.05f, 0f))) return false;
            if (!bounds.OverlapPoint(worldMax - new Vector3(0.05f, 0.05f, 0f))) return false;
        }

        return true;
    }

    private Bounds? GetPlayerFeetBounds()
    {
        ResolvePlayerReferences();
        if (playerTransform == null) return null;

        Collider2D col = playerTransform.GetComponent<Collider2D>();
        if (col is BoxCollider2D box)
        {
            Vector3 center = entryPlayerPosition + (Vector3)box.offset;
            return new Bounds(center, new Vector3(box.size.x, box.size.y, 1f));
        }
        else if (col != null)
        {
            Vector3 center = entryPlayerPosition + (col.bounds.center - playerTransform.position);
            return new Bounds(center, col.bounds.size);
        }

        return new Bounds(entryPlayerPosition, new Vector3(0.6f, 0.6f, 1f));
    }

    private bool IsPlacementValid(Vector3Int baseCell, ItemData item, out List<Vector3Int> occupiedCells)
    {
        return CanPlaceFurnitureAt(baseCell, item, currentRotationIndex, out occupiedCells);
    }

    private void TryPlaceObject(Vector3Int baseCell)
    {
        if (activeSelectedItem == null) return;
        if (GetRemainingItemCount(activeSelectedItem) <= 0) return;

        Tilemap targetMap = (activeSelectedItem.PlacementSurface == PlacementSurface.WallOnly) ? ActiveWallsTilemap : ActiveFloorsTilemap;
        if (targetMap == null) targetMap = ActiveFloorsTilemap != null ? ActiveFloorsTilemap : ActiveWallsTilemap;
        if (targetMap == null) return;

        if (!CanPlaceFurnitureAt(baseCell, activeSelectedItem, currentRotationIndex, out _)) return;

        Transform targetParent = ActivePlacedContainer;
        if (targetParent == null)
        {
            EnsurePlacedContainer();
            targetParent = placedObjectsContainer;
        }

        int rot = currentRotationIndex;
        Vector2Int fp = activeSelectedItem.GetEffectiveFootprint(rot);
        int w = fp.x;
        int h = fp.y;

        Vector3 worldCellSize = GetWorldCellSize(targetMap, baseCell);
        Vector3 anchorCellCenter = targetMap.GetCellCenterWorld(baseCell);
        Sprite interiorSprite = activeSelectedItem.GetInteriorSprite();

        PlacedInteriorObject.CalculateTopEdgeFlushPlacement(
            anchorCellCenter,
            worldCellSize,
            w,
            h,
            interiorSprite,
            rot,
            out Vector3 footprintCenter,
            out _,
            out _,
            targetMap,
            baseCell
        );

        GameObject spawnedObj;
        if (activeSelectedItem.placeablePrefab != null)
        {
            spawnedObj = Instantiate(activeSelectedItem.placeablePrefab, footprintCenter, Quaternion.identity, targetParent);
        }
        else
        {
            spawnedObj = new GameObject(activeSelectedItem.itemName);
            spawnedObj.transform.position = footprintCenter;
            spawnedObj.transform.SetParent(targetParent);

            var sr = spawnedObj.AddComponent<SpriteRenderer>();
            sr.sprite = interiorSprite;
            sr.sortingOrder = 10;

            var col = spawnedObj.AddComponent<BoxCollider2D>();
            col.size = new Vector2(w * worldCellSize.x, h * worldCellSize.y);
        }

        PlacedInteriorObject placedComp = spawnedObj.GetComponent<PlacedInteriorObject>();
        if (placedComp == null) placedComp = spawnedObj.AddComponent<PlacedInteriorObject>();

        placedComp.Setup(activeSelectedItem, baseCell, fp, true, currentVariationIndex, rot);
        placedComp.ApplyRotationVisual(rot);
        placedComp.ConfigureCollision(activeSelectedItem);
        placedComp.SetEditMode(true);

        stagedPlacedObjects.Add(placedComp);
        allPlacedObjects.Add(placedComp);
        if (currentRoom != null)
        {
            currentRoom.RegisterFurniture(placedComp);
        }

        PlayPaintFeedbackSFX();
        miniToolbarUI?.RefreshToolbar();
        UpdateCursorHighlight();
    }

    private bool TryRevertPlacedObject(Vector3Int cellPos)
    {
        PlacedInteriorObject target = stagedPlacedObjects.Find(x => x != null && x.OccupiesCell(cellPos));
        if (target != null)
        {
            stagedPlacedObjects.Remove(target);
            allPlacedObjects.Remove(target);
            if (currentRoom != null) currentRoom.UnregisterFurniture(target);
            Destroy(target.gameObject);

            PlayRevertFeedbackSFX();
            miniToolbarUI?.RefreshToolbar();
            UpdateCursorHighlight();
            return true;
        }

        target = allPlacedObjects.Find(x => x != null && x.OccupiesCell(cellPos));
        if (target == null && currentRoom != null)
        {
            target = currentRoom.GetFurnitureAt(cellPos);
        }

        if (target != null)
        {
            allPlacedObjects.Remove(target);
            if (currentRoom != null) currentRoom.UnregisterFurniture(target);

            sessionRemovedPlacedObjects.Add(target);
            target.gameObject.SetActive(false);

            PlayRevertFeedbackSFX();
            miniToolbarUI?.RefreshToolbar();
            UpdateCursorHighlight();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Computes localScale to fit a sprite's world size (pixels / PPU) into targetWidth x targetHeight.
    /// </summary>
    public static Vector3 CalculateSpriteScale(Sprite sprite, float targetWidth, float targetHeight)
    {
        if (sprite == null) return new Vector3(targetWidth, targetHeight, 1f);

        float ppu = sprite.pixelsPerUnit > 0.0001f ? sprite.pixelsPerUnit : 100f;
        float spriteWorldWidth = sprite.rect.width / ppu;
        float spriteWorldHeight = sprite.rect.height / ppu;

        float scaleX = (spriteWorldWidth > 0.0001f) ? (targetWidth / spriteWorldWidth) : targetWidth;
        float scaleY = (spriteWorldHeight > 0.0001f) ? (targetHeight / spriteWorldHeight) : targetHeight;

        return new Vector3(scaleX, scaleY, 1f);
    }

    /// <summary>
    /// Returns exact world-space dimensions of a single tilemap cell, accounting for grid gap, lossyScale,
    /// and any per-tile transform matrix scale.
    /// </summary>
    public Vector3 GetWorldCellSize(Tilemap map, Vector3Int? sampleCell = null)
    {
        if (map == null)
        {
            map = ActiveFloorsTilemap != null ? ActiveFloorsTilemap : ActiveWallsTilemap;
        }

        if (map == null) return Vector3.one;

        Vector3 rawCellSize = map.cellSize;
        Vector3 cellGap = Vector3.zero;

        if (map.layoutGrid != null)
        {
            rawCellSize = map.layoutGrid.cellSize;
            cellGap = map.layoutGrid.cellGap;
        }

        Vector3 totalCellSize = rawCellSize + cellGap;
        Vector3 lossy = map.transform.lossyScale;
        Vector3 baseWorldSize = new Vector3(
            Mathf.Abs(totalCellSize.x * lossy.x),
            Mathf.Abs(totalCellSize.y * lossy.y),
            1f
        );

        Vector3Int refCell = sampleCell.HasValue ? sampleCell.Value : Vector3Int.zero;
        Vector3 p0 = map.CellToWorld(refCell);
        Vector3 pRight = map.CellToWorld(refCell + Vector3Int.right);
        Vector3 pUp = map.CellToWorld(refCell + Vector3Int.up);

        float measuredWidth = Mathf.Abs(pRight.x - p0.x);
        float measuredHeight = Mathf.Abs(pUp.y - p0.y);

        if (measuredWidth > 0.0001f) baseWorldSize.x = measuredWidth;
        if (measuredHeight > 0.0001f) baseWorldSize.y = measuredHeight;

        if (sampleCell.HasValue && map.HasTile(sampleCell.Value))
        {
            Matrix4x4 tileMatrix = map.GetTransformMatrix(sampleCell.Value);
            Vector3 tileScale = tileMatrix.lossyScale;
            baseWorldSize.x *= Mathf.Abs(tileScale.x);
            baseWorldSize.y *= Mathf.Abs(tileScale.y);
        }

        return baseWorldSize;
    }

    private void UpdateCursorHighlight()
    {
        if (!IsBuildModeActive) return;
        if (Mouse.current == null || mainCamera == null) return;

        EnsureCursorVisuals();
        EnsureGhostPreviewRenderer();
        if (gridCursorHighlight == null) return;

        Vector2 mouseScreenPos = Mouse.current.position.ReadValue();
        Vector3 mouseWorldPos = GetMouseWorldPosition(mouseScreenPos);

        gridCursorHighlight.gameObject.SetActive(true);

        if (activeSelectedItem == null)
        {
            if (ghostObjectPreview != null) ghostObjectPreview.gameObject.SetActive(false);
            if (ghostObjectPreviewTop != null) ghostObjectPreviewTop.gameObject.SetActive(false);

            Tilemap targetMap = ActiveFloorsTilemap != null ? ActiveFloorsTilemap : ActiveWallsTilemap;
            Vector3Int cellPos = targetMap != null ? targetMap.WorldToCell(mouseWorldPos) : new Vector3Int(Mathf.FloorToInt(mouseWorldPos.x), Mathf.FloorToInt(mouseWorldPos.y), 0);
            Vector3 worldCellSize = GetWorldCellSize(targetMap, cellPos);
            Vector3 cellCenter = targetMap != null ? targetMap.GetCellCenterWorld(cellPos) : new Vector3(cellPos.x + 0.5f, cellPos.y + 0.5f, 0f);
            cellCenter.z = 0f;

            gridCursorHighlight.transform.position = cellCenter;
            gridCursorHighlight.transform.localScale = CalculateSpriteScale(gridCursorHighlight.sprite, worldCellSize.x, worldCellSize.y);
            gridCursorHighlight.color = new Color(1f, 1f, 1f, 0.35f);
            return;
        }

        if (activeSelectedItem.itemType == ItemType.Wallpaper)
        {
            if (ghostObjectPreview != null) ghostObjectPreview.transform.rotation = Quaternion.identity;
            Tilemap targetTilemap = ActiveWallsTilemap;
            if (targetTilemap == null) return;

            Vector3Int hoveredCell = targetTilemap.WorldToCell(mouseWorldPos);
            List<Vector3Int> columnCells = GetWallColumnCells(hoveredCell, out Vector3Int anchorCell);
            int columnHeight = Mathf.Max(2, columnCells.Count);

            Vector3 worldCellSize = GetWorldCellSize(targetTilemap, anchorCell);
            float width = worldCellSize.x;
            float height = worldCellSize.y * columnHeight;

            Vector3 anchorWorldMin = targetTilemap.CellToWorld(anchorCell);
            Vector3 centerPos = anchorWorldMin + new Vector3(width * 0.5f, height * 0.5f, 0f);
            centerPos.z = 0f;

            gridCursorHighlight.transform.position = centerPos;
            gridCursorHighlight.transform.localScale = CalculateSpriteScale(gridCursorHighlight.sprite, width, height);

            bool isValidColumn = columnCells.Count >= 2;
            bool hasStock = GetRemainingItemCount(activeSelectedItem) > 0;
            bool alreadyPaintedWithSame = workingWallItems.TryGetValue(anchorCell, out ItemData prevItem) && prevItem == activeSelectedItem;

            bool isValid = isValidColumn && (hasStock || alreadyPaintedWithSame);
            gridCursorHighlight.color = isValid ? new Color(0.2f, 1f, 0.2f, 0.5f) : new Color(1f, 0.2f, 0.2f, 0.5f);

            if (ghostObjectPreview != null)
            {
                ghostObjectPreview.gameObject.SetActive(true);

                activeSelectedItem.GetWallTilesForVariation(currentVariationIndex, out TileBase bottomTile, out TileBase topTile);
                Sprite bottomSprite = GetTileSprite(bottomTile);
                Sprite topSprite = GetTileSprite(topTile);

                if (bottomSprite != null && topSprite != null && bottomTile != topTile)
                {
                    Vector3 bottomCenter = targetTilemap.GetCellCenterWorld(anchorCell);
                    bottomCenter.z = 0f;
                    ghostObjectPreview.transform.position = bottomCenter;
                    ghostObjectPreview.sprite = bottomSprite;
                    ghostObjectPreview.transform.localScale = CalculateSpriteScale(bottomSprite, worldCellSize.x, worldCellSize.y);
                    ghostObjectPreview.color = isValid ? new Color(1f, 1f, 1f, 0.7f) : new Color(1f, 0.35f, 0.35f, 0.6f);

                    if (ghostObjectPreviewTop != null)
                    {
                        ghostObjectPreviewTop.gameObject.SetActive(true);
                        Vector3 topCenter = targetTilemap.GetCellCenterWorld(anchorCell + Vector3Int.up);
                        topCenter.z = 0f;
                        ghostObjectPreviewTop.transform.position = topCenter;
                        ghostObjectPreviewTop.sprite = topSprite;
                        ghostObjectPreviewTop.transform.localScale = CalculateSpriteScale(topSprite, worldCellSize.x, worldCellSize.y);
                        ghostObjectPreviewTop.color = isValid ? new Color(1f, 1f, 1f, 0.7f) : new Color(1f, 0.35f, 0.35f, 0.6f);
                    }
                }
                else
                {
                    if (ghostObjectPreviewTop != null) ghostObjectPreviewTop.gameObject.SetActive(false);

                    ghostObjectPreview.transform.position = centerPos;
                    ghostObjectPreview.sprite = bottomSprite != null ? bottomSprite : topSprite;
                    ghostObjectPreview.transform.localScale = CalculateSpriteScale(ghostObjectPreview.sprite, width, height);
                    ghostObjectPreview.color = isValid ? new Color(1f, 1f, 1f, 0.7f) : new Color(1f, 0.35f, 0.35f, 0.6f);
                }
            }
        }
        else if (activeSelectedItem.itemType == ItemType.Flooring)
        {
            if (ghostObjectPreviewTop != null) ghostObjectPreviewTop.gameObject.SetActive(false);
            if (ghostObjectPreview != null) ghostObjectPreview.transform.rotation = Quaternion.identity;

            Tilemap targetTilemap = ActiveFloorsTilemap;
            if (targetTilemap == null) return;

            Vector3Int cellPos = targetTilemap.WorldToCell(mouseWorldPos);
            Vector3 worldCellSize = GetWorldCellSize(targetTilemap, cellPos);
            Vector3 cellCenter = targetTilemap.GetCellCenterWorld(cellPos);
            cellCenter.z = 0f;

            gridCursorHighlight.transform.position = cellCenter;
            gridCursorHighlight.transform.localScale = CalculateSpriteScale(gridCursorHighlight.sprite, worldCellSize.x, worldCellSize.y);

            bool hasStock = GetRemainingItemCount(activeSelectedItem) > 0;
            bool alreadyPaintedWithSame = workingFloorItems.TryGetValue(cellPos, out ItemData prevItem) && prevItem == activeSelectedItem;

            bool isValid = targetTilemap.HasTile(cellPos) && (hasStock || alreadyPaintedWithSame);
            gridCursorHighlight.color = isValid ? new Color(0.2f, 1f, 0.2f, 0.5f) : new Color(1f, 0.2f, 0.2f, 0.5f);

            if (ghostObjectPreview != null)
            {
                ghostObjectPreview.gameObject.SetActive(true);
                ghostObjectPreview.transform.position = cellCenter;

                TileBase activeTile = activeSelectedItem.GetVariationTile(currentVariationIndex);
                Sprite tileSprite = GetTileSprite(activeTile);
                ghostObjectPreview.sprite = tileSprite;
                ghostObjectPreview.transform.localScale = CalculateSpriteScale(tileSprite, worldCellSize.x, worldCellSize.y);
                ghostObjectPreview.color = isValid ? new Color(1f, 1f, 1f, 0.7f) : new Color(1f, 0.35f, 0.35f, 0.6f);
            }
        }
        else if (activeSelectedItem.itemType == ItemType.Decoration || activeSelectedItem.itemType == ItemType.Functional)
        {
            if (ghostObjectPreviewTop != null) ghostObjectPreviewTop.gameObject.SetActive(false);
            Tilemap targetMap = (activeSelectedItem.PlacementSurface == PlacementSurface.WallOnly) ? ActiveWallsTilemap : ActiveFloorsTilemap;
            if (targetMap == null) targetMap = ActiveFloorsTilemap != null ? ActiveFloorsTilemap : ActiveWallsTilemap;
            if (targetMap == null) return;

            Vector3Int baseCell = targetMap.WorldToCell(mouseWorldPos);
            int rot = currentRotationIndex;
            Vector2Int fp = activeSelectedItem.GetEffectiveFootprint(rot);
            int w = fp.x;
            int h = fp.y;

            Vector3 worldCellSize = GetWorldCellSize(targetMap, baseCell);
            Vector3 anchorCellCenter = targetMap.GetCellCenterWorld(baseCell);
            Sprite previewSprite = activeSelectedItem.GetInteriorSprite();

            PlacedInteriorObject.CalculateTopEdgeFlushPlacement(
                anchorCellCenter,
                worldCellSize,
                w,
                h,
                previewSprite,
                rot,
                out Vector3 footprintCenter,
                out Vector3 visualPos,
                out Quaternion rotQuat,
                targetMap,
                baseCell
            );

            gridCursorHighlight.transform.position = footprintCenter;
            gridCursorHighlight.transform.rotation = Quaternion.identity;
            gridCursorHighlight.transform.localScale = CalculateSpriteScale(gridCursorHighlight.sprite, w * worldCellSize.x, h * worldCellSize.y);

            bool isValid = CanPlaceFurnitureAt(baseCell, activeSelectedItem, rot, out _);
            gridCursorHighlight.color = isValid ? new Color(0.2f, 1f, 0.2f, 0.5f) : new Color(1f, 0.2f, 0.2f, 0.5f);

            if (ghostObjectPreview != null)
            {
                ghostObjectPreview.gameObject.SetActive(true);
                ghostObjectPreview.sprite = previewSprite;
                ghostObjectPreview.flipX = false;
                ghostObjectPreview.color = isValid ? new Color(1f, 1f, 1f, 0.65f) : new Color(1f, 0.3f, 0.3f, 0.65f);

                ghostObjectPreview.transform.position = visualPos;
                ghostObjectPreview.transform.rotation = rotQuat;
                ghostObjectPreview.transform.localScale = PlacedInteriorObject.CalculateFittedVisualScale(previewSprite, rot, w, h, worldCellSize);
            }
        }
    }

    private Vector3 GetMouseWorldPosition(Vector2 screenPos)
    {
        if (mainCamera == null) return Vector3.zero;
        float zDepth = Mathf.Abs(mainCamera.transform.position.z);
        if (zDepth < mainCamera.nearClipPlane) zDepth = mainCamera.nearClipPlane;
        Vector3 worldPos = mainCamera.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, zDepth));
        worldPos.z = 0f;
        return worldPos;
    }
}

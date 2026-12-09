using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// Represents an editable interior space (house, greenhouse, barn, etc.), holding its bounds, floor/wall tilemaps,
/// and placed object container.
/// </summary>
[DisallowMultipleComponent]
public class EditableInteriorRoom : MonoBehaviour
{
    /// <summary>
    /// Active editable rooms in the scene, used by InteriorBuildController to detect room entry.
    /// </summary>
    public static readonly List<EditableInteriorRoom> AllRooms = new List<EditableInteriorRoom>();

    [Header("Room Identity")]
    [Tooltip("Unique identifier used to match rooms during save/load (e.g., player_house, greenhouse).")]
    [SerializeField] private string roomId = "player_house";

    [Header("Room Bounds")]
    [Tooltip("Collider2D defining the physical bounds of the room.")]
    [SerializeField] private Collider2D roomBounds;

    [Header("Tilemap References")]
    [Tooltip("Tilemap used for flooring in this room.")]
    [SerializeField] private Tilemap floorsTilemap;
    [Tooltip("Tilemap used for wallpapers in this room.")]
    [SerializeField] private Tilemap wallsTilemap;

    [Header("Default Base Tiles")]
    [Tooltip("Optional fallback base tile restored when flooring is removed.")]
    [SerializeField] private TileBase defaultFloorTile;
    [Tooltip("Optional fallback base tile restored when wallpaper is removed.")]
    [SerializeField] private TileBase defaultWallTile;

    [Header("Placed Objects Container")]
    [Tooltip("Parent Transform for furniture and decorative objects placed in this room.")]
    [SerializeField] private Transform placedObjectsContainer;

    public string RoomId => roomId;
    public Collider2D RoomBounds => roomBounds;
    public Tilemap FloorsTilemap => floorsTilemap;
    public Tilemap WallsTilemap => wallsTilemap;
    public TileBase DefaultFloorTile => defaultFloorTile;
    public TileBase DefaultWallTile => defaultWallTile;
    public Transform PlacedObjectsContainer => placedObjectsContainer;

    // Initial base tiles preserved so removing flooring/wallpaper never exposes empty void.
    private readonly Dictionary<Vector3Int, TileBase> initialFloorBaseTiles = new Dictionary<Vector3Int, TileBase>();
    private readonly Dictionary<Vector3Int, TileBase> initialWallBaseTiles = new Dictionary<Vector3Int, TileBase>();

    // Cells present in Installed* dictionaries represent player-placed decor; absent cells are base tiles.
    public Dictionary<Vector3Int, ItemData> InstalledFloorItems { get; } = new Dictionary<Vector3Int, ItemData>();
    public Dictionary<Vector3Int, int> InstalledFloorVariations { get; } = new Dictionary<Vector3Int, int>();

    public Dictionary<Vector3Int, ItemData> InstalledWallItems { get; } = new Dictionary<Vector3Int, ItemData>();
    public Dictionary<Vector3Int, int> InstalledWallVariations { get; } = new Dictionary<Vector3Int, int>();

    public Dictionary<Vector3Int, PlacedInteriorObject> OccupiedFurnitureCells { get; } = new Dictionary<Vector3Int, PlacedInteriorObject>();
    public Dictionary<Vector3Int, PlacedInteriorObject> OccupiedRugCells { get; } = new Dictionary<Vector3Int, PlacedInteriorObject>();

    private void Awake()
    {
        EnsureRoomId();
        EnsureRoomBounds();
        EnsureTilemaps();
        InitializeBaseTiles();
        EnsurePlacedObjectsContainer();
        RebuildOccupiedCells();
    }

    private void Start()
    {
        RebuildOccupiedCells();
    }

    private void OnValidate()
    {
        EnsureRoomId();
    }

    private void OnEnable()
    {
        if (!AllRooms.Contains(this))
        {
            AllRooms.Add(this);
        }
    }

    private void OnDisable()
    {
        AllRooms.Remove(this);
    }

    public bool ContainsPoint(Vector2 worldPos)
    {
        return roomBounds != null && roomBounds.OverlapPoint(worldPos);
    }

    public bool ContainsCell(Vector3Int cell)
    {
        EnsureTilemaps();
        if (floorsTilemap != null && floorsTilemap.HasTile(cell)) return true;
        if (wallsTilemap != null && wallsTilemap.HasTile(cell)) return true;
        if (roomBounds != null && floorsTilemap != null)
        {
            Vector3 worldPos = floorsTilemap.GetCellCenterWorld(cell);
            return roomBounds.OverlapPoint(worldPos);
        }
        return false;
    }

    /// <summary>
    /// Returns true if the cell supports placement on the requested surface.
    /// Floor cells remain buildable even when wall trim/shadows overlap them.
    /// </summary>
    public bool IsCellBuildable(Vector3Int cell, PlacementSurface surface = PlacementSurface.FloorOnly)
    {
        EnsureTilemaps();
        switch (surface)
        {
            case PlacementSurface.WallOnly:
                return wallsTilemap != null && wallsTilemap.HasTile(cell);
            case PlacementSurface.FloorOnly:
            case PlacementSurface.FloorOrRug:
            default:
                return floorsTilemap != null && floorsTilemap.HasTile(cell);
        }
    }

    private void EnsureRoomId()
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            roomId = gameObject.name.ToLowerInvariant().Replace(' ', '_');
        }
    }

    private void EnsureRoomBounds()
    {
        if (roomBounds == null)
        {
            roomBounds = GetComponent<Collider2D>();
            if (roomBounds == null)
            {
                roomBounds = GetComponentInChildren<Collider2D>();
            }
        }
    }

    private void EnsureTilemaps()
    {
        if (floorsTilemap == null || wallsTilemap == null)
        {
            Tilemap[] tilemaps = GetComponentsInChildren<Tilemap>(true);
            foreach (var tm in tilemaps)
            {
                string tmName = tm.gameObject.name.ToLowerInvariant();
                if (floorsTilemap == null && (tmName.Contains("floor") || tmName.Contains("zemin")))
                {
                    floorsTilemap = tm;
                }
                else if (wallsTilemap == null && (tmName.Contains("wall") || tmName.Contains("duvar")))
                {
                    wallsTilemap = tm;
                }
            }
        }
    }

    private void EnsurePlacedObjectsContainer()
    {
        if (placedObjectsContainer == null)
        {
            Transform existing = transform.Find("PlacedObjects");
            if (existing != null)
            {
                placedObjectsContainer = existing;
            }
            else
            {
                GameObject containerObj = new GameObject("PlacedObjects");
                containerObj.transform.SetParent(transform);
                containerObj.transform.localPosition = Vector3.zero;
                containerObj.transform.localRotation = Quaternion.identity;
                containerObj.transform.localScale = Vector3.one;
                placedObjectsContainer = containerObj.transform;
            }
        }
    }

    /// <summary>
    /// Snapshots initial floor and wall tiles so removed decor can revert without leaving empty cells.
    /// </summary>
    public void InitializeBaseTiles()
    {
        EnsureTilemaps();

        if (floorsTilemap != null && initialFloorBaseTiles.Count == 0)
        {
            BoundsInt bounds = floorsTilemap.cellBounds;
            foreach (var pos in bounds.allPositionsWithin)
            {
                if (floorsTilemap.HasTile(pos))
                {
                    initialFloorBaseTiles[pos] = floorsTilemap.GetTile(pos);
                }
            }
        }

        if (wallsTilemap != null && initialWallBaseTiles.Count == 0)
        {
            BoundsInt bounds = wallsTilemap.cellBounds;
            foreach (var pos in bounds.allPositionsWithin)
            {
                if (wallsTilemap.HasTile(pos))
                {
                    initialWallBaseTiles[pos] = wallsTilemap.GetTile(pos);
                }
            }
        }
    }

    public TileBase GetBaseFloorTile(Vector3Int cell)
    {
        InitializeBaseTiles();
        if (initialFloorBaseTiles.TryGetValue(cell, out TileBase tile) && tile != null)
        {
            return tile;
        }
        if (defaultFloorTile != null) return defaultFloorTile;
        foreach (var kvp in initialFloorBaseTiles)
        {
            if (kvp.Value != null) return kvp.Value;
        }
        return null;
    }

    public TileBase GetBaseWallTile(Vector3Int cell)
    {
        InitializeBaseTiles();
        if (initialWallBaseTiles.TryGetValue(cell, out TileBase tile) && tile != null)
        {
            return tile;
        }
        if (defaultWallTile != null) return defaultWallTile;
        foreach (var kvp in initialWallBaseTiles)
        {
            if (kvp.Value != null) return kvp.Value;
        }
        return null;
    }

    /// <summary>
    /// Walks downward from hoveredCell to find the bottom-most wall anchorCell and validates the column.
    /// </summary>
    public Vector3Int GetWallAnchorCell(Vector3Int hoveredCell, out bool isValidColumn)
    {
        EnsureTilemaps();
        if (wallsTilemap == null || !wallsTilemap.HasTile(hoveredCell))
        {
            isValidColumn = false;
            return hoveredCell;
        }

        Vector3Int candidateAnchor = hoveredCell;
        while (wallsTilemap.HasTile(candidateAnchor + Vector3Int.down))
        {
            candidateAnchor += Vector3Int.down;
        }

        isValidColumn = wallsTilemap.HasTile(candidateAnchor) && wallsTilemap.HasTile(candidateAnchor + Vector3Int.up);
        return candidateAnchor;
    }

    /// <summary>
    /// Returns all contiguous wall cells in the column ordered from bottom anchorCell upward.
    /// </summary>
    public List<Vector3Int> GetWallColumnCells(Vector3Int cellPos, out Vector3Int anchorCell)
    {
        List<Vector3Int> cells = new List<Vector3Int>();
        EnsureTilemaps();
        if (wallsTilemap == null || !wallsTilemap.HasTile(cellPos))
        {
            anchorCell = cellPos;
            return cells;
        }

        Vector3Int cur = cellPos;
        while (wallsTilemap.HasTile(cur + Vector3Int.down))
        {
            cur += Vector3Int.down;
        }
        anchorCell = cur;

        while (wallsTilemap.HasTile(cur))
        {
            cells.Add(cur);
            cur += Vector3Int.up;
        }
        return cells;
    }

    public int FindFloorVariationIndex(ItemData item, TileBase tile)
    {
        if (item == null || tile == null) return 0;
        int count = item.VariationCount;
        for (int i = 0; i < count; i++)
        {
            if (item.GetVariationTile(i) == tile) return i;
        }
        return 0;
    }

    public int FindWallVariationIndex(ItemData item, TileBase bottomTile)
    {
        if (item == null || bottomTile == null) return 0;
        int count = item.VariationCount;
        for (int i = 0; i < count; i++)
        {
            item.GetWallTilesForVariation(i, out TileBase b, out TileBase _);
            if (b == bottomTile) return i;
        }
        return 0;
    }

    public void RegisterFurniture(PlacedInteriorObject obj)
    {
        if (obj == null) return;
        List<Vector3Int> cells = obj.GetOccupiedCells();
        bool isRug = obj.SourceItem != null && (obj.SourceItem.IsRug || obj.SourceItem.PlacementSurface == PlacementSurface.FloorOrRug);

        foreach (var cell in cells)
        {
            if (isRug)
            {
                OccupiedRugCells[cell] = obj;
            }
            else
            {
                OccupiedFurnitureCells[cell] = obj;
            }
        }
    }

    public void UnregisterFurniture(PlacedInteriorObject obj)
    {
        if (obj == null) return;
        List<Vector3Int> cells = obj.GetOccupiedCells();
        bool isRug = obj.SourceItem != null && (obj.SourceItem.IsRug || obj.SourceItem.PlacementSurface == PlacementSurface.FloorOrRug);

        foreach (var cell in cells)
        {
            if (isRug)
            {
                if (OccupiedRugCells.TryGetValue(cell, out var cur) && cur == obj)
                {
                    OccupiedRugCells.Remove(cell);
                }
            }
            else
            {
                if (OccupiedFurnitureCells.TryGetValue(cell, out var cur) && cur == obj)
                {
                    OccupiedFurnitureCells.Remove(cell);
                }
            }
        }
    }

    public void RebuildOccupiedCells()
    {
        OccupiedFurnitureCells.Clear();
        OccupiedRugCells.Clear();
        if (placedObjectsContainer == null) return;

        PlacedInteriorObject[] placedObjs = placedObjectsContainer.GetComponentsInChildren<PlacedInteriorObject>(true);
        foreach (var obj in placedObjs)
        {
            if (obj == null || obj.IsTemporary || !obj.gameObject.activeSelf) continue;
            if (obj.SourceItem != null) obj.ConfigureCollision(obj.SourceItem);
            RegisterFurniture(obj);
        }
    }

    /// <summary>
    /// Returns the furniture occupying the cell, prioritizing solid furniture over rugs.
    /// </summary>
    public PlacedInteriorObject GetFurnitureAt(Vector3Int cell)
    {
        if (OccupiedFurnitureCells.TryGetValue(cell, out var obj) && obj != null) return obj;
        if (OccupiedRugCells.TryGetValue(cell, out var rug) && rug != null) return rug;
        return null;
    }

    public List<DoorTeleport> GetRoomDoors()
    {
        List<DoorTeleport> list = new List<DoorTeleport>();
        DoorTeleport[] inChildren = GetComponentsInChildren<DoorTeleport>(true);
        if (inChildren != null && inChildren.Length > 0)
        {
            list.AddRange(inChildren);
        }

        DoorTeleport[] allDoors = Object.FindObjectsByType<DoorTeleport>(FindObjectsInactive.Exclude);
        foreach (var d in allDoors)
        {
            if (d == null || list.Contains(d)) continue;
            if (roomBounds != null && roomBounds.OverlapPoint(d.transform.position))
            {
                list.Add(d);
            }
            else
            {
                Collider2D col = d.GetComponent<Collider2D>();
                if (col != null && roomBounds != null && roomBounds.bounds.Intersects(col.bounds))
                {
                    list.Add(d);
                }
            }
        }
        return list;
    }

    /// <summary>
    /// Serializes installed flooring, wallpaper columns, and placed furniture into SavedInteriorRoomData.
    /// </summary>
    public SavedInteriorRoomData CaptureRoomState()
    {
        EnsureRoomId();
        EnsurePlacedObjectsContainer();
        InitializeBaseTiles();

        SavedInteriorRoomData roomData = new SavedInteriorRoomData
        {
            roomId = this.roomId
        };

        foreach (var kvp in InstalledFloorItems)
        {
            if (kvp.Value == null) continue;
            int varIdx = 0;
            if (InstalledFloorVariations.TryGetValue(kvp.Key, out int v))
            {
                varIdx = v;
            }
            else if (floorsTilemap != null)
            {
                varIdx = FindFloorVariationIndex(kvp.Value, floorsTilemap.GetTile(kvp.Key));
            }

            roomData.floorTiles.Add(new SavedTileEntry
            {
                cell = kvp.Key,
                itemId = kvp.Value.GetStableId(),
                itemName = kvp.Value.name,
                variationIndex = varIdx
            });
        }

        // Wall columns are keyed by their bottom anchorCell.
        foreach (var kvp in InstalledWallItems)
        {
            if (kvp.Value == null) continue;
            int varIdx = 0;
            if (InstalledWallVariations.TryGetValue(kvp.Key, out int v))
            {
                varIdx = v;
            }
            else if (wallsTilemap != null)
            {
                varIdx = FindWallVariationIndex(kvp.Value, wallsTilemap.GetTile(kvp.Key));
            }

            roomData.wallColumns.Add(new SavedTileEntry
            {
                cell = kvp.Key,
                itemId = kvp.Value.GetStableId(),
                itemName = kvp.Value.name,
                variationIndex = varIdx
            });
        }

        if (placedObjectsContainer != null)
        {
            PlacedInteriorObject[] placedObjs = placedObjectsContainer.GetComponentsInChildren<PlacedInteriorObject>(true);
            foreach (var obj in placedObjs)
            {
                if (obj == null || obj.IsTemporary) continue;
                if (obj.SourceItem == null) continue;

                roomData.placedObjects.Add(new SavedPlacedObjectEntry
                {
                    itemId = obj.SourceItem.GetStableId(),
                    itemName = obj.SourceItem.name,
                    localPosition = obj.transform.localPosition,
                    localRotation = obj.transform.localRotation,
                    variationIndex = obj.VariationIndex,
                    baseCell = obj.BaseCell,
                    rotationIndex = obj.RotationIndex,
                    storedItems = obj.CaptureStorageData()
                });
            }
        }

        return roomData;
    }

    /// <summary>
    /// Resets the room to its initial base tiles, clears dynamic objects, and restores SavedInteriorRoomData.
    /// </summary>
    public void RestoreRoomState(SavedInteriorRoomData data, ItemDatabase database)
    {
        EnsureRoomId();
        EnsureTilemaps();
        EnsurePlacedObjectsContainer();
        InitializeBaseTiles();

        if (floorsTilemap != null)
        {
            foreach (var kvp in initialFloorBaseTiles)
            {
                floorsTilemap.SetTile(kvp.Key, kvp.Value);
            }
        }
        InstalledFloorItems.Clear();
        InstalledFloorVariations.Clear();

        if (wallsTilemap != null)
        {
            foreach (var kvp in initialWallBaseTiles)
            {
                wallsTilemap.SetTile(kvp.Key, kvp.Value);
            }
        }
        InstalledWallItems.Clear();
        InstalledWallVariations.Clear();

        if (placedObjectsContainer != null)
        {
            PlacedInteriorObject[] existing = placedObjectsContainer.GetComponentsInChildren<PlacedInteriorObject>(true);
            for (int i = existing.Length - 1; i >= 0; i--)
            {
                if (existing[i] != null)
                {
                    Destroy(existing[i].gameObject);
                }
            }
        }
        OccupiedFurnitureCells.Clear();
        OccupiedRugCells.Clear();

        if (data == null) return;

        if (data.floorTiles != null && floorsTilemap != null)
        {
            foreach (var entry in data.floorTiles)
            {
                if (entry == null) continue;
                ItemData item = database != null ? database.Resolve(entry.itemId, entry.itemName) : null;
                if (item == null || item.itemType != ItemType.Flooring) continue;

                TileBase tile = item.GetVariationTile(entry.variationIndex);
                if (tile == null) tile = item.interiorTile;
                if (tile == null) continue;

                floorsTilemap.SetTile(entry.cell, tile);
                InstalledFloorItems[entry.cell] = item;
                InstalledFloorVariations[entry.cell] = entry.variationIndex;
            }
        }

        if (data.wallColumns != null && wallsTilemap != null)
        {
            foreach (var entry in data.wallColumns)
            {
                if (entry == null) continue;
                ItemData item = database != null ? database.Resolve(entry.itemId, entry.itemName) : null;
                if (item == null || item.itemType != ItemType.Wallpaper) continue;

                item.GetWallTilesForVariation(entry.variationIndex, out TileBase bottomTile, out TileBase topTile);
                if (bottomTile == null) bottomTile = item.interiorTile;
                if (topTile == null) topTile = bottomTile;
                if (bottomTile == null) continue;

                List<Vector3Int> columnCells = GetWallColumnCells(entry.cell, out Vector3Int anchorCell);
                if (columnCells == null || columnCells.Count == 0)
                {
                    columnCells = new List<Vector3Int> { entry.cell, entry.cell + Vector3Int.up };
                    anchorCell = entry.cell;
                }

                wallsTilemap.SetTile(columnCells[0], bottomTile);
                for (int i = 1; i < columnCells.Count; i++)
                {
                    wallsTilemap.SetTile(columnCells[i], topTile);
                }

                InstalledWallItems[anchorCell] = item;
                InstalledWallVariations[anchorCell] = entry.variationIndex;
            }
        }

        if (data.placedObjects != null && placedObjectsContainer != null)
        {
            foreach (var entry in data.placedObjects)
            {
                if (entry == null) continue;
                ItemData item = database != null ? database.Resolve(entry.itemId, entry.itemName) : null;
                if (item == null) continue;

                GameObject spawnedObj;
                if (item.placeablePrefab != null)
                {
                    spawnedObj = Instantiate(item.placeablePrefab, placedObjectsContainer);
                }
                else
                {
                    spawnedObj = new GameObject(item.itemName);
                    spawnedObj.transform.SetParent(placedObjectsContainer, false);
                    spawnedObj.AddComponent<SpriteRenderer>();
                    spawnedObj.AddComponent<BoxCollider2D>();
                }

                PlacedInteriorObject placedComp = spawnedObj.GetComponent<PlacedInteriorObject>();
                if (placedComp == null) placedComp = spawnedObj.AddComponent<PlacedInteriorObject>();

                placedComp.Setup(item, entry.baseCell, item.GetEffectiveFootprint(entry.rotationIndex), false, entry.variationIndex, entry.rotationIndex);
                placedComp.ApplyRotationVisual(entry.rotationIndex);
                placedComp.ConfigureCollision(item);
                placedComp.RestoreStorageData(entry.storedItems, database);
                placedComp.SetEditMode(false);
                RegisterFurniture(placedComp);
            }
        }
    }
}

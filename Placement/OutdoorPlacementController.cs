using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Tilemaps;

/// <summary>
/// Handles outdoor grid-snapped placement of placeable items (e.g., Chests, Furnaces, Paths)
/// with farmland protection, modular Inspector range/grid settings, and ghost preview tinting.
/// </summary>
public class OutdoorPlacementController : MonoBehaviour
{
    public static OutdoorPlacementController Instance { get; private set; }

    [Header("Modular Placement & Grid Settings")]
    [Range(1, 10)] public int placementRangeCells = 3;
    public bool syncGridRadiusWithRange = true;
    [Range(1, 10)] public int customGridRadiusCells = 3;
    public bool useCircularRange = false;
    public bool showOutdoorGrid = true;
    public bool showGhostPreview = true;

    [Header("Ghost Preview Colors")]
    [SerializeField] private Color validGhostColor = new Color(0.45f, 1f, 0.55f, 0.65f);
    [SerializeField] private Color invalidGhostColor = new Color(1f, 0.35f, 0.35f, 0.65f);

    private PlayerInteraction playerInteraction;
    private SpriteRenderer ghostRenderer;
    private GameControls inputActions;
    private readonly List<Vector3> validGridCells = new List<Vector3>();
    private readonly Collider2D[] overlapBuffer = new Collider2D[16];

    private Vector3Int lastPlayerCell = new Vector3Int(int.MinValue, int.MinValue, 0);
    private ItemData lastActiveItem;
    private bool wasActive;
    private bool dirtyGridRefresh;

    public bool IsPlacementActive { get; private set; }

    public static OutdoorPlacementController GetOrCreateInstance()
    {
        if (Instance != null) return Instance;

        OutdoorPlacementController existing = FindAnyObjectByType<OutdoorPlacementController>(FindObjectsInactive.Include);
        if (existing != null)
        {
            Instance = existing;
            return existing;
        }

        GameObject go = new GameObject("OutdoorPlacementController");
        return go.AddComponent<OutdoorPlacementController>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        inputActions = new GameControls();
        ControlsManager.ApplySavedOverrides(inputActions);
        CreateGhostRenderer();
    }

    private void OnEnable()
    {
        ControlsManager.OnControlsChanged += ReloadControlsOverrides;
        if (inputActions != null) inputActions.Player.Enable();
    }

    private void OnDisable()
    {
        ControlsManager.OnControlsChanged -= ReloadControlsOverrides;
        if (inputActions != null) inputActions.Player.Disable();
    }

    private void ReloadControlsOverrides()
    {
        if (inputActions != null) ControlsManager.ApplySavedOverrides(inputActions);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void OnValidate()
    {
        dirtyGridRefresh = true;
    }

    private void CreateGhostRenderer()
    {
        GameObject ghostObj = new GameObject("OutdoorGhostPreview");
        ghostObj.transform.SetParent(transform, false);
        ghostRenderer = ghostObj.AddComponent<SpriteRenderer>();
        ghostRenderer.sortingLayerName = "Default";
        ghostRenderer.sortingOrder = 25;
        ghostRenderer.enabled = false;
    }

    private void Update()
    {
        EnsurePlayerInteraction();

        ItemData activeItem = InventoryManager.Instance != null ? InventoryManager.Instance.GetActiveItem() : null;
        bool shouldBeActive = ShouldActivate(activeItem);

        if (!shouldBeActive)
        {
            if (wasActive)
            {
                DeactivatePreviewAndGrid();
            }
            IsPlacementActive = false;
            wasActive = false;
            return;
        }

        IsPlacementActive = true;
        wasActive = true;

        Tilemap groundMap = playerInteraction.GroundTilemap;
        if (groundMap == null)
        {
            DeactivatePreviewAndGrid();
            return;
        }

        Vector3Int playerCell = groundMap.WorldToCell(playerInteraction.transform.position);
        if (dirtyGridRefresh || playerCell != lastPlayerCell || activeItem != lastActiveItem)
        {
            dirtyGridRefresh = false;
            lastPlayerCell = playerCell;
            lastActiveItem = activeItem;
            RebuildValidGridOverlay(groundMap, playerCell, activeItem);
        }

        UpdateGhostAndHandleClick(groundMap, activeItem);
    }

    private void EnsurePlayerInteraction()
    {
        if (playerInteraction == null)
        {
            playerInteraction = FindAnyObjectByType<PlayerInteraction>();
        }
    }

    private bool ShouldActivate(ItemData activeItem)
    {
        if (activeItem == null || !activeItem.isOutdoorPlaceable) return false;
        if (playerInteraction == null || playerInteraction.GroundTilemap == null) return false;
        if (UIWindowStack.HasAnyOpenWindow()) return false;
        if (InteriorBuildController.Instance != null && InteriorBuildController.Instance.IsBuildModeActive) return false;
        if (IsPlayerIndoors()) return false;
        return true;
    }

    private bool IsPlayerIndoors()
    {
        if (playerInteraction == null) return false;
        Vector2 pos = playerInteraction.transform.position;
        for (int i = 0; i < EditableInteriorRoom.AllRooms.Count; i++)
        {
            EditableInteriorRoom room = EditableInteriorRoom.AllRooms[i];
            if (room != null && room.ContainsPoint(pos)) return true;
        }
        return false;
    }

    private void DeactivatePreviewAndGrid()
    {
        if (ghostRenderer != null) ghostRenderer.enabled = false;
        if (InteriorBuildController.Instance == null || !InteriorBuildController.Instance.IsBuildModeActive)
        {
            PlacementGridOverlay.Instance?.Hide();
        }
        lastPlayerCell = new Vector3Int(int.MinValue, int.MinValue, 0);
        lastActiveItem = null;
    }

    private void RebuildValidGridOverlay(Tilemap groundMap, Vector3Int playerCell, ItemData item)
    {
        if (!showOutdoorGrid)
        {
            PlacementGridOverlay.Instance?.Hide();
            return;
        }

        int gridRadius = syncGridRadiusWithRange ? placementRangeCells : customGridRadiusCells;
        validGridCells.Clear();

        for (int dx = -gridRadius; dx <= gridRadius; dx++)
        {
            for (int dy = -gridRadius; dy <= gridRadius; dy++)
            {
                if (useCircularRange && (dx * dx + dy * dy) > (gridRadius * gridRadius))
                    continue;

                Vector3Int cell = new Vector3Int(playerCell.x + dx, playerCell.y + dy, 0);
                if (CanPlaceAt(cell, item))
                {
                    validGridCells.Add(groundMap.GetCellCenterWorld(cell));
                }
            }
        }

        Vector3 cs = groundMap.cellSize;
        PlacementGridOverlay.GetOrCreateInstance().SetCells(validGridCells, new Vector2(cs.x, cs.y));
    }

    private Camera cachedMainCamera;

    private Camera GetMainCamera()
    {
        if (cachedMainCamera == null)
        {
            cachedMainCamera = Camera.main;
        }
        return cachedMainCamera;
    }

    private void UpdateGhostAndHandleClick(Tilemap groundMap, ItemData activeItem)
    {
        Camera cam = GetMainCamera();
        if (Mouse.current == null || cam == null) return;

        Vector2 screenPos = Mouse.current.position.ReadValue();
        Vector3 worldPos = cam.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, -cam.transform.position.z));
        worldPos.z = 0f;

        Vector3Int hoveredCell = groundMap.WorldToCell(worldPos);
        Vector3 cellCenter = groundMap.GetCellCenterWorld(hoveredCell);
        bool valid = CanPlaceAt(hoveredCell, activeItem);

        if (ghostRenderer != null)
        {
            if (showGhostPreview)
            {
                PlacedFence fencePrefab = activeItem.placeablePrefab != null
                    ? activeItem.placeablePrefab.GetComponent<PlacedFence>()
                    : null;

                Sprite sprite = fencePrefab != null
                    ? fencePrefab.GetPreviewSpriteAtCell(hoveredCell)
                    : activeItem.GetInteriorSprite();

                ghostRenderer.sprite = sprite;
                ghostRenderer.color = valid ? validGhostColor : invalidGhostColor;
                ghostRenderer.transform.position = cellCenter;
                ghostRenderer.transform.rotation = Quaternion.identity;

                if (fencePrefab != null)
                {
                    ghostRenderer.sortingLayerName = "Objects";
                    ghostRenderer.sortingOrder = 25;
                    ghostRenderer.transform.localScale = Vector3.one;
                }
                else
                {
                    ghostRenderer.sortingLayerName = "Default";
                    ghostRenderer.sortingOrder = 25;
                    Vector2Int fp = activeItem.GetEffectiveFootprint(0);
                    ghostRenderer.transform.localScale = PlacedInteriorObject.CalculateFittedVisualScale(sprite, 0, fp.x, fp.y, groundMap.cellSize);
                }

                ghostRenderer.enabled = sprite != null;
            }
            else
            {
                ghostRenderer.enabled = false;
            }
        }

        InputAction useToolAction = inputActions != null ? inputActions.Player.UseTool : null;
        if (useToolAction != null && useToolAction.WasPressedThisFrame())
        {
            bool isPointer = useToolAction.activeControl != null && useToolAction.activeControl.device is Pointer;
            if (isPointer && EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
            if (!valid) return;

            PlaceObjectAt(hoveredCell, groundMap, activeItem);
        }
    }

    private bool IsWithinRange(Vector3Int playerCell, Vector3Int targetCell)
    {
        int dx = targetCell.x - playerCell.x;
        int dy = targetCell.y - playerCell.y;
        if (useCircularRange)
        {
            return (dx * dx + dy * dy) <= (placementRangeCells * placementRangeCells);
        }
        return Mathf.Abs(dx) <= placementRangeCells && Mathf.Abs(dy) <= placementRangeCells;
    }

    /// <summary>
    /// Validates range, farmland protection, existing outdoor objects, and world obstacles for a target cell.
    /// </summary>
    public bool CanPlaceAt(Vector3Int cell, ItemData item)
    {
        if (item == null || !item.isOutdoorPlaceable || playerInteraction == null) return false;

        Tilemap groundMap = playerInteraction.GroundTilemap;
        if (groundMap == null || !groundMap.HasTile(cell)) return false;

        Vector3Int playerCell = groundMap.WorldToCell(playerInteraction.transform.position);
        if (!IsWithinRange(playerCell, cell))
        {
            return false;
        }

        // Farmland protection: prevent placing non-farmland structures on tillable, tilled, or planted cells.
        if (!item.allowOnFarmland)
        {
            if (playerInteraction.FarmlandTilemap != null && playerInteraction.FarmlandTilemap.HasTile(cell)) return false;
            if (playerInteraction.SoilTilemap != null && playerInteraction.SoilTilemap.HasTile(cell)) return false;
            if (playerInteraction.CropTilemap != null && playerInteraction.CropTilemap.HasTile(cell)) return false;
            if (CropManager.Instance != null && CropManager.Instance.HasCropAt(cell)) return false;
        }

        if (IsCellOccupiedByOutdoorObject(cell)) return false;

        Vector3 cellCenter = groundMap.GetCellCenterWorld(cell);
        Vector2 boxSize = new Vector2(groundMap.cellSize.x * 0.72f, groundMap.cellSize.y * 0.72f);
        ContactFilter2D filter = new ContactFilter2D { useTriggers = true };
        int hitCount = Physics2D.OverlapBox(cellCenter, boxSize, 0f, filter, overlapBuffer);

        for (int i = 0; i < hitCount; i++)
        {
            Collider2D col = overlapBuffer[i];
            if (col == null) continue;

            if (col.GetComponent<PlacedOutdoorObject>() != null) return false;
            if (col.GetComponent<ResourceNode>() != null) return false;
            if (col.GetComponent<MerchantNPC>() != null) return false;
            if (col.GetComponent<DoorTeleport>() != null) return false;

            if (!item.isWalkableOutdoor && col.CompareTag("Player")) return false;

            if (!col.isTrigger)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsCellOccupiedByOutdoorObject(Vector3Int cell)
    {
        for (int i = 0; i < PlacedOutdoorObject.AllOutdoorObjects.Count; i++)
        {
            PlacedOutdoorObject obj = PlacedOutdoorObject.AllOutdoorObjects[i];
            if (obj != null && obj.Cell == cell) return true;
        }
        return false;
    }

    private void PlaceObjectAt(Vector3Int cell, Tilemap groundMap, ItemData item)
    {
        PlacedOutdoorObject placed = SpawnOutdoorObject(item, cell, groundMap);
        if (placed == null) return;

        if (InventoryManager.Instance != null)
        {
            InventorySlot activeSlot = InventoryManager.Instance.GetActiveSlot();
            if (activeSlot != null && activeSlot.item == item)
            {
                InventoryManager.Instance.RemoveFromSlot(activeSlot, 1);
            }
        }

        AudioManager.Instance?.PlayPickupSFX();
        QuestManager.Instance?.NotifyObjectPlaced(item);
        RebuildValidGridOverlay(groundMap, groundMap.WorldToCell(playerInteraction.transform.position), item);
    }

    /// <summary>
    /// Instantiates and registers a PlacedOutdoorObject at the specified grid cell (used by placement and save loading).
    /// </summary>
    public PlacedOutdoorObject SpawnOutdoorObject(ItemData item, Vector3Int cell, Tilemap groundMap, int rotationIndex = 0, string guid = null, string storageId = null)
    {
        if (item == null || groundMap == null) return null;

        Vector3 center = groundMap.GetCellCenterWorld(cell);
        bool isFence = item.placeablePrefab != null && item.placeablePrefab.GetComponent<PlacedFence>() != null;

        GameObject obj;
        if (isFence)
        {
            obj = Instantiate(item.placeablePrefab, center, Quaternion.identity);
            obj.name = $"Outdoor_{item.name}_{cell.x}_{cell.y}";
            rotationIndex = 0;
        }
        else
        {
            obj = new GameObject($"Outdoor_{item.name}_{cell.x}_{cell.y}");
            obj.transform.position = center;
        }

        PlacedOutdoorObject placed = obj.GetComponent<PlacedOutdoorObject>();
        if (placed == null)
        {
            placed = obj.AddComponent<PlacedOutdoorObject>();
        }
        placed.Initialize(item, cell, groundMap.cellSize, rotationIndex, guid, storageId);
        return placed;
    }
}

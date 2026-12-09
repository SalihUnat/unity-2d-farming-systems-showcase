using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Tilemaps;
using UnityEngine.UI;

/// <summary>
/// Represents a placed Decoration or Functional interior object, managing its grid footprint,
/// rotation alignment, collision layers, storage slots, and player interaction.
/// </summary>
public class PlacedInteriorObject : MonoBehaviour, IInteractable, IStorageContainer
{
    [Header("Item and Placement")]
    [SerializeField] private ItemData sourceItem;
    [SerializeField] private Vector3Int baseCell;
    [SerializeField] private Vector2Int gridSize = Vector2Int.one;
    [SerializeField] private int variationIndex = 0;
    [SerializeField] private int rotationIndex = 0;

    [Header("Interaction Triggers")]
    [Tooltip("Trigger colliders used for normal-mode interaction; temporarily disabled during build mode.")]
    [SerializeField] private Collider2D[] interactionTriggers;

    [Header("Visuals")]
    [SerializeField] private SpriteRenderer mainRenderer;

    [Header("Interaction Prompt")]
    [SerializeField] private GameObject interactPrompt;
    [SerializeField] private TMP_Text promptKeyText;
    [SerializeField] private Image promptKeyIcon;
    [SerializeField] private TMP_Text promptFallbackKeyLabel;
    [Tooltip("Applies a pixel-art frame to the interaction prompt when enabled.")]
    [SerializeField] private bool usePixelArtSkin = true;

    [Header("Storage Settings")]
    [SerializeField] private int storageCapacity = 18;

    private InventorySlot[] storageSlots;

    public ItemData SourceItem => sourceItem;
    public Vector3Int BaseCell => baseCell;
    public Vector3Int AnchorCell => baseCell;
    public Vector2Int GridSize => gridSize;
    public int VariationIndex => variationIndex;
    public int RotationIndex => rotationIndex;
    public bool IsTemporary { get; set; } = false;

    public bool CanInteract
    {
        get
        {
            if (sourceItem == null || sourceItem.itemType != ItemType.Functional) return false;
            if (InteriorBuildController.Instance != null && InteriorBuildController.Instance.IsBuildModeActive) return false;
            if (ConfirmationModal.Instance != null && ConfirmationModal.Instance.IsOpen) return false;
            return true;
        }
    }

    private bool isPlayerInRange = false;
    private GameControls inputActions;
    private int lastInteractFrame = -1;

    private void Awake()
    {
        if (sourceItem != null)
        {
            ConfigureCollision(sourceItem);
        }
        FindTriggersIfEmpty();
        inputActions = new GameControls();
        ControlsManager.ApplySavedOverrides(inputActions);
    }

    private void Start()
    {
        if (sourceItem != null)
        {
            ConfigureCollision(sourceItem);
        }
    }

    private void Update()
    {
        UpdatePromptVisual();
    }

    private void OnEnable()
    {
        inputActions?.Player.Enable();
        ControlsManager.OnControlsChanged += ReloadControls;
        if (inputActions != null)
        {
            inputActions.Player.Interact.started += OnInteractInput;
        }
    }

    private void OnDisable()
    {
        ControlsManager.OnControlsChanged -= ReloadControls;
        if (inputActions != null)
        {
            inputActions.Player.Interact.started -= OnInteractInput;
            inputActions.Player.Disable();
        }
        isPlayerInRange = false;
        if (interactPrompt != null)
        {
            interactPrompt.SetActive(false);
        }
    }

    private void OnDestroy()
    {
        ControlsManager.OnControlsChanged -= ReloadControls;
        if (inputActions != null)
        {
            inputActions.Player.Interact.started -= OnInteractInput;
            inputActions.Player.Disable();
            inputActions.Dispose();
            inputActions = null;
        }
    }

    private void ReloadControls()
    {
        if (inputActions != null)
        {
            ControlsManager.ApplySavedOverrides(inputActions);
        }
    }

    public void Setup(ItemData item, Vector3Int cell, Vector2Int size, bool isTemporary, int variation = 0, int rotation = 0)
    {
        sourceItem = item;
        baseCell = cell;
        gridSize = size;
        IsTemporary = isTemporary;
        variationIndex = variation;
        rotationIndex = ((rotation % 4) + 4) % 4;

        ApplyRotationVisual(rotationIndex);
        ConfigureCollision(sourceItem);
        FindTriggersIfEmpty();
    }

    /// <summary>
    /// Applies the item sprite and Z-rotation using top-left anchor alignment and flush edge snapping.
    /// </summary>
    public void ApplyRotationVisual(int rotation)
    {
        rotationIndex = ((rotation % 4) + 4) % 4;
        if (sourceItem == null) return;

        Sprite sprite = sourceItem.GetInteriorSprite();
        Vector2Int fp = sourceItem.GetEffectiveFootprint(rotationIndex);
        gridSize = fp;
        int w = Mathf.Max(1, fp.x);
        int h = Mathf.Max(1, fp.y);

        Vector3 cellSize = Vector3.one;
        Vector3 anchorCellCenter = new Vector3(baseCell.x + 0.5f, baseCell.y + 0.5f, 0f);

        Tilemap refTilemap = null;
        if (InteriorBuildController.Instance != null)
        {
            refTilemap = (sourceItem != null && sourceItem.PlacementSurface == PlacementSurface.WallOnly)
                ? InteriorBuildController.Instance.ActiveWallsTilemap
                : InteriorBuildController.Instance.ActiveFloorsTilemap;
            if (refTilemap == null)
            {
                refTilemap = InteriorBuildController.Instance.ActiveFloorsTilemap ?? InteriorBuildController.Instance.ActiveWallsTilemap;
            }
        }

        if (refTilemap != null)
        {
            cellSize = InteriorBuildController.Instance.GetWorldCellSize(refTilemap, baseCell);
            anchorCellCenter = refTilemap.GetCellCenterWorld(baseCell);
        }
        else
        {
            for (int i = 0; i < EditableInteriorRoom.AllRooms.Count; i++)
            {
                var r = EditableInteriorRoom.AllRooms[i];
                if (r != null)
                {
                    Tilemap map = (sourceItem != null && sourceItem.PlacementSurface == PlacementSurface.WallOnly && r.WallsTilemap != null)
                        ? r.WallsTilemap
                        : (r.FloorsTilemap ?? r.WallsTilemap);

                    if (map != null && (r.ContainsCell(baseCell) || map.HasTile(baseCell)))
                    {
                        cellSize = map.cellSize;
                        anchorCellCenter = map.GetCellCenterWorld(baseCell);
                        break;
                    }
                }
            }
        }

        CalculateTopEdgeFlushPlacement(anchorCellCenter, cellSize, w, h, sprite, rotationIndex,
            out Vector3 footprintCenter, out Vector3 visualPos, out Quaternion rotQuat,
            refTilemap, baseCell);

        transform.position = footprintCenter;
        transform.rotation = Quaternion.identity;

        Transform visualT = transform.Find("[Visual]");
        if (visualT == null) visualT = transform.Find("Visual");
        if (visualT == null)
        {
            GameObject visualObj = new GameObject("[Visual]");
            visualObj.transform.SetParent(transform, false);
            visualT = visualObj.transform;
        }

        if (mainRenderer == null) mainRenderer = visualT.GetComponent<SpriteRenderer>();
        if (mainRenderer == null) mainRenderer = GetComponent<SpriteRenderer>();
        if (mainRenderer == null) mainRenderer = visualT.gameObject.AddComponent<SpriteRenderer>();

        // Disable any legacy root SpriteRenderer to avoid duplicate rendering.
        SpriteRenderer rootSr = GetComponent<SpriteRenderer>();
        if (rootSr != null && rootSr != mainRenderer)
        {
            rootSr.enabled = false;
        }

        visualT.localPosition = visualPos - footprintCenter;
        visualT.localRotation = rotQuat;
        visualT.localScale = CalculateFittedVisualScale(sprite, rotationIndex, w, h, cellSize);

        if (sprite != null)
        {
            mainRenderer.enabled = true;
            mainRenderer.sprite = sprite;
            mainRenderer.flipX = false;
            mainRenderer.sortingOrder = (sourceItem != null && sourceItem.PlacementSurface == PlacementSurface.WallOnly) ? 5 : 0;
        }

        BoxCollider2D boxCol = GetComponent<BoxCollider2D>();
        if (boxCol == null)
        {
            boxCol = gameObject.AddComponent<BoxCollider2D>();
        }
        boxCol.size = new Vector2(w * cellSize.x, h * cellSize.y);
        boxCol.offset = Vector2.zero;

        ConfigureCollision(sourceItem);

        if (interactPrompt != null)
        {
            float topOffset = (h * cellSize.y * 0.5f) + 0.35f;
            interactPrompt.transform.localPosition = new Vector3(0f, topOffset, 0f);
        }

        Transform oldParts = transform.Find("[VisualParts]");
        if (oldParts != null)
        {
            Destroy(oldParts.gameObject);
        }
    }

    /// <summary>
    /// Computes the geometric footprint center, flush-aligned visual position, and Z-rotation quaternion
    /// using the top-left anchorCell as the pivot reference.
    /// </summary>
    public static void CalculateTopEdgeFlushPlacement(
        Vector3 anchorCellCenter,
        Vector3 cellSize,
        int w,
        int h,
        Sprite sprite,
        int rotationIndex,
        out Vector3 footprintCenter,
        out Vector3 visualPos,
        out Quaternion rotQuat,
        Tilemap floorTilemap = null,
        Vector3Int baseCell = default)
    {
        w = Mathf.Max(1, w);
        h = Mathf.Max(1, h);
        int rot = ((rotationIndex % 4) + 4) % 4;

        float leftEdgeWorldX = anchorCellCenter.x - cellSize.x * 0.5f;
        float rightEdgeWorldX = leftEdgeWorldX + w * cellSize.x;
        float topEdgeWorldY = anchorCellCenter.y + cellSize.y * 0.5f;
        float bottomEdgeWorldY = topEdgeWorldY - h * cellSize.y;

        float footprintCenterX = (leftEdgeWorldX + rightEdgeWorldX) * 0.5f;
        float footprintCenterY = (bottomEdgeWorldY + topEdgeWorldY) * 0.5f;

        footprintCenter = new Vector3(footprintCenterX, footprintCenterY, 0f);

        float zAngle = -rot * 90f;
        rotQuat = Quaternion.Euler(0f, 0f, zAngle);

        if (sprite != null)
        {
            Bounds b = sprite.bounds;
            Vector3 p1 = rotQuat * new Vector3(b.min.x, b.min.y, 0f);
            Vector3 p2 = rotQuat * new Vector3(b.max.x, b.min.y, 0f);
            Vector3 p3 = rotQuat * new Vector3(b.min.x, b.max.y, 0f);
            Vector3 p4 = rotQuat * new Vector3(b.max.x, b.max.y, 0f);

            float rotatedMinX = Mathf.Min(Mathf.Min(p1.x, p2.x), Mathf.Min(p3.x, p4.x));
            float rotatedMaxX = Mathf.Max(Mathf.Max(p1.x, p2.x), Mathf.Max(p3.x, p4.x));
            float rotatedMinY = Mathf.Min(Mathf.Min(p1.y, p2.y), Mathf.Min(p3.y, p4.y));
            float rotatedMaxY = Mathf.Max(Mathf.Max(p1.y, p2.y), Mathf.Max(p3.y, p4.y));

            float rotatedCenterX = (rotatedMinX + rotatedMaxX) * 0.5f;
            float rotatedCenterY = (rotatedMinY + rotatedMaxY) * 0.5f;

            bool adjTop = false, adjBottom = false, adjLeft = false, adjRight = false;
            if (floorTilemap != null)
            {
                for (int dx = 0; dx < w; dx++)
                {
                    if (!floorTilemap.HasTile(baseCell + new Vector3Int(dx, 1, 0))) adjTop = true;
                    if (!floorTilemap.HasTile(baseCell + new Vector3Int(dx, -h, 0))) adjBottom = true;
                }
                for (int dy = 0; dy < h; dy++)
                {
                    if (!floorTilemap.HasTile(baseCell + new Vector3Int(-1, -dy, 0))) adjLeft = true;
                    if (!floorTilemap.HasTile(baseCell + new Vector3Int(w, -dy, 0))) adjRight = true;
                }
            }

            float posY;
            if (rot == 0)
            {
                posY = topEdgeWorldY - rotatedMaxY;
            }
            else if (rot == 2)
            {
                posY = bottomEdgeWorldY - rotatedMinY;
            }
            else
            {
                if (adjBottom && !adjTop) posY = bottomEdgeWorldY - rotatedMinY;
                else if (adjTop && !adjBottom) posY = topEdgeWorldY - rotatedMaxY;
                else posY = footprintCenterY - rotatedCenterY;
            }

            float posX;
            if (adjRight && !adjLeft)
            {
                posX = rightEdgeWorldX - rotatedMaxX;
            }
            else if (adjLeft && !adjRight)
            {
                posX = leftEdgeWorldX - rotatedMinX;
            }
            else if (rot == 1)
            {
                posX = rightEdgeWorldX - rotatedMaxX;
            }
            else if (rot == 3)
            {
                posX = leftEdgeWorldX - rotatedMinX;
            }
            else
            {
                posX = footprintCenterX - rotatedCenterX;
            }

            visualPos = new Vector3(posX, posY, 0f);
        }
        else
        {
            visualPos = footprintCenter;
        }
    }

    public static Vector3 CalculateFittedVisualScale(Sprite sprite, int rotationIndex, int w, int h, Vector3 cellSize)
    {
        if (sprite == null) return Vector3.one;

        int rot = ((rotationIndex % 4) + 4) % 4;
        bool sideways = (rot == 1 || rot == 3);
        Vector2 spriteSize = sprite.bounds.size;
        float rotW = sideways ? spriteSize.y : spriteSize.x;
        float rotH = sideways ? spriteSize.x : spriteSize.y;

        float maxW = Mathf.Max(0.1f, w) * cellSize.x;
        float maxH = Mathf.Max(0.1f, h) * cellSize.y;

        float factor = 1f;
        if (rotW > maxW) factor = Mathf.Min(factor, maxW / rotW);
        if (rotH > maxH) factor = Mathf.Min(factor, maxH / rotH);

        return new Vector3(factor, factor, 1f);
    }

    /// <summary>
    /// Configures solid vs. trigger collision and physics layer based on isWalkable/IsRug,
    /// keeping the solid BoxCollider2D separate from interactionTriggers.
    /// </summary>
    public void ConfigureCollision(ItemData item)
    {
        if (item == null) item = sourceItem;
        if (item == null) return;

        bool isRug = item.IsRug || item.PlacementSurface == PlacementSurface.FloorOrRug;
        bool isWall = item.PlacementSurface == PlacementSurface.WallOnly;
        bool shouldBeSolid = !item.isWalkable && !isRug && !isWall;

        BoxCollider2D boxCol = GetComponent<BoxCollider2D>();
        if (boxCol == null)
        {
            boxCol = gameObject.AddComponent<BoxCollider2D>();
        }

        boxCol.isTrigger = !shouldBeSolid;

        // Exclude the solid collider from interactionTriggers so SetEditMode never disables physics blocking.
        if (interactionTriggers != null && interactionTriggers.Length > 0)
        {
            List<Collider2D> cleanTriggers = new List<Collider2D>();
            for (int i = 0; i < interactionTriggers.Length; i++)
            {
                Collider2D col = interactionTriggers[i];
                if (col != null && col != boxCol && col.isTrigger)
                {
                    cleanTriggers.Add(col);
                }
            }
            interactionTriggers = cleanTriggers.ToArray();
        }

        int targetLayer = 0;
        if (shouldBeSolid)
        {
            EditableInteriorRoom room = null;
            if (InteriorBuildController.Instance != null && InteriorBuildController.Instance.CurrentRoom != null)
            {
                room = InteriorBuildController.Instance.CurrentRoom;
            }
            else
            {
                for (int i = 0; i < EditableInteriorRoom.AllRooms.Count; i++)
                {
                    var r = EditableInteriorRoom.AllRooms[i];
                    if (r != null && r.ContainsCell(baseCell))
                    {
                        room = r;
                        break;
                    }
                }
            }

            if (room != null && room.WallsTilemap != null && room.WallsTilemap.gameObject.layer != 0)
            {
                targetLayer = room.WallsTilemap.gameObject.layer;
            }
            else
            {
                int wallsLayer = LayerMask.NameToLayer("Walls");
                int obstaclesLayer = LayerMask.NameToLayer("Obstacles");
                if (obstaclesLayer >= 0) targetLayer = obstaclesLayer;
                else if (wallsLayer >= 0) targetLayer = wallsLayer;
                else targetLayer = 0;
            }
        }
        else
        {
            int objectsLayer = LayerMask.NameToLayer("Objects");
            targetLayer = (objectsLayer >= 0) ? objectsLayer : 0;
        }

        SetLayerRecursively(gameObject, targetLayer);
    }

    private static void SetLayerRecursively(GameObject obj, int layer)
    {
        if (obj == null) return;
        obj.layer = layer;
        foreach (Transform child in obj.transform)
        {
            if (child != null)
            {
                SetLayerRecursively(child.gameObject, layer);
            }
        }
    }

    private void FindTriggersIfEmpty()
    {
        BoxCollider2D mainCol = GetComponent<BoxCollider2D>();
        if (interactionTriggers == null || interactionTriggers.Length == 0)
        {
            List<Collider2D> triggers = new List<Collider2D>();
            Collider2D[] allColliders = GetComponentsInChildren<Collider2D>(true);
            foreach (var col in allColliders)
            {
                if (col.isTrigger && col != mainCol)
                {
                    triggers.Add(col);
                }
            }
            interactionTriggers = triggers.ToArray();
        }
    }

    /// <summary>
    /// Enables or disables interaction triggers for build mode without affecting the solid BoxCollider2D.
    /// </summary>
    public void SetEditMode(bool inEditMode)
    {
        FindTriggersIfEmpty();

        BoxCollider2D mainCol = GetComponent<BoxCollider2D>();
        if (interactionTriggers != null)
        {
            foreach (var trig in interactionTriggers)
            {
                if (trig != null && trig != mainCol)
                {
                    trig.enabled = !inEditMode;
                }
            }
        }

        if (inEditMode)
        {
            isPlayerInRange = false;
            if (interactPrompt != null)
            {
                interactPrompt.SetActive(false);
            }
        }
    }

    private void OnTriggerEnter2D(Collider2D collision)
    {
        if (InteriorBuildController.Instance != null && InteriorBuildController.Instance.IsBuildModeActive) return;

        if (collision.CompareTag("Player") || collision.GetComponent<MovementManager>() != null)
        {
            isPlayerInRange = true;
        }
    }

    private void OnTriggerExit2D(Collider2D collision)
    {
        if (collision.CompareTag("Player") || collision.GetComponent<MovementManager>() != null)
        {
            isPlayerInRange = false;
        }
    }

    private void OnCollisionEnter2D(Collision2D collision)
    {
        if (InteriorBuildController.Instance != null && InteriorBuildController.Instance.IsBuildModeActive) return;

        if (collision.collider.CompareTag("Player") || collision.collider.GetComponent<MovementManager>() != null)
        {
            isPlayerInRange = true;
        }
    }

    private void OnCollisionStay2D(Collision2D collision)
    {
        if (InteriorBuildController.Instance != null && InteriorBuildController.Instance.IsBuildModeActive) return;

        if (collision.collider.CompareTag("Player") || collision.collider.GetComponent<MovementManager>() != null)
        {
            isPlayerInRange = true;
        }
    }

    private void OnCollisionExit2D(Collision2D collision)
    {
        if (collision.collider.CompareTag("Player") || collision.collider.GetComponent<MovementManager>() != null)
        {
            isPlayerInRange = false;
        }
    }

    private void OnInteractInput(InputAction.CallbackContext context)
    {
        if (!isPlayerInRange) return;
        if (!CanInteract) return;

        OnInteract();
    }

    /// <summary>
    /// Returns all occupied grid cells expanding right (+x) and down (-y) from the top-left baseCell.
    /// </summary>
    public List<Vector3Int> GetOccupiedCells()
    {
        Vector2Int fp = (sourceItem != null) ? sourceItem.GetEffectiveFootprint(rotationIndex) : gridSize;
        List<Vector3Int> cells = new List<Vector3Int>();
        for (int x = 0; x < fp.x; x++)
        {
            for (int y = 0; y < fp.y; y++)
            {
                cells.Add(new Vector3Int(baseCell.x + x, baseCell.y - y, baseCell.z));
            }
        }
        return cells;
    }

    /// <summary>
    /// Computes occupied grid cells for a given top-left anchorCell, footprint, and rotation.
    /// </summary>
    public static List<Vector3Int> GetOccupiedCells(Vector3Int anchorCell, Vector2Int footprint, int rotation)
    {
        List<Vector3Int> cells = new List<Vector3Int>();
        int rot = ((rotation % 4) + 4) % 4;
        int w = (rot == 1 || rot == 3) ? footprint.y : footprint.x;
        int h = (rot == 1 || rot == 3) ? footprint.x : footprint.y;
        w = Mathf.Max(1, w);
        h = Mathf.Max(1, h);

        for (int x = 0; x < w; x++)
        {
            for (int y = 0; y < h; y++)
            {
                cells.Add(new Vector3Int(anchorCell.x + x, anchorCell.y - y, anchorCell.z));
            }
        }
        return cells;
    }

    public bool OccupiesCell(Vector3Int cell)
    {
        Vector2Int fp = (sourceItem != null) ? sourceItem.GetEffectiveFootprint(rotationIndex) : gridSize;
        return (cell.x >= baseCell.x && cell.x < baseCell.x + fp.x &&
                cell.y <= baseCell.y && cell.y > baseCell.y - fp.y &&
                cell.z == baseCell.z);
    }

    public string GetInteractionPrompt()
    {
        if (sourceItem == null || sourceItem.itemType != ItemType.Functional) return string.Empty;

        switch (sourceItem.functionalType)
        {
            case FunctionalObjectType.Bed:
                return LocalizationManager.Get("interact.bed");
            case FunctionalObjectType.Storage:
                return LocalizationManager.Get("interact.storage");
            case FunctionalObjectType.Crafting:
                return LocalizationManager.Get("interact.crafting");
            case FunctionalObjectType.Stove:
                return LocalizationManager.Get("interact.stove");
            default:
                return LocalizationManager.Get("interact.default", sourceItem.DisplayName);
        }
    }

    public virtual void OnInteract()
    {
        if (!CanInteract) return;
        if (Time.frameCount == lastInteractFrame) return;
        lastInteractFrame = Time.frameCount;

        switch (sourceItem.functionalType)
        {
            case FunctionalObjectType.Bed:
                InteractWithBed();
                break;
            case FunctionalObjectType.Storage:
                StorageUI.GetOrCreateInstance().Open(this);
                break;
            case FunctionalObjectType.Crafting:
#if UNITY_EDITOR
                Debug.Log($"[PlacedInteriorObject] {sourceItem.itemName} (Tezgah) ile etkileşime girildi.");
#endif
                break;
            case FunctionalObjectType.Stove:
#if UNITY_EDITOR
                Debug.Log($"[PlacedInteriorObject] {sourceItem.itemName} (Ocak) ile etkileşime girildi.");
#endif
                break;
            default:
#if UNITY_EDITOR
                Debug.Log($"[PlacedInteriorObject] {sourceItem.itemName} ile etkileşime girildi.");
#endif
                break;
        }
    }

    private void InteractWithBed()
    {
        if (ConfirmationModal.Instance != null)
        {
            ConfirmationModal.Instance.Show(
                message: LocalizationManager.Get("sleep.confirm_message"),
                onConfirm: () =>
                {
                    StartCoroutine(SleepRoutine());
                },
                title: LocalizationManager.Get("sleep.confirm_title"),
                confirmLabel: LocalizationManager.Get("sleep.confirm_button"),
                cancelLabel: LocalizationManager.Get("common.cancel")
            );
        }
        else
        {
            StartCoroutine(SleepRoutine());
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
                if (storageSlots != null && i < storageSlots.Length && storageSlots[i] != null)
                    newSlots[i] = storageSlots[i];
                else
                    newSlots[i] = new InventorySlot(null, 0);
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
                slot.item = item;
                slot.count = add;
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

            slots[entry.slotIndex].item = item;
            slots[entry.slotIndex].count = entry.count;
        }
    }

    private IEnumerator SleepRoutine()
    {
        MovementManager mm = FindAnyObjectByType<MovementManager>();
        if (mm != null) mm.canMove = false;

        AudioManager.Instance?.PlaySleepSFX();

        int completedDay = TimeManager.Instance != null ? TimeManager.Instance.Day : 1;
        int completedMonth = TimeManager.Instance != null ? TimeManager.Instance.Month : 1;
        int goldEarned = PlayerStats.Instance != null ? PlayerStats.Instance.DailyGoldEarned : 0;
        int cropsHarvested = PlayerStats.Instance != null ? PlayerStats.Instance.DailyCropsHarvested : 0;
        int itemsSold = PlayerStats.Instance != null ? PlayerStats.Instance.DailyItemsSold : 0;

        try
        {
            if (ScreenFader.Instance != null)
            {
                yield return ScreenFader.Instance.FadeOut(0.4f);
            }
            else
            {
                yield return new WaitForSeconds(0.2f);
            }

            if (TimeManager.Instance != null)
            {
                TimeManager.Instance.ChangeToNextDay();
            }

            if (PlayerStats.Instance != null)
            {
                PlayerStats.Instance.TeleportToBedOrHome();
                PlayerStats.Instance.RestoreEnergy(PlayerStats.Instance.MaxEnergy);
                PlayerStats.Instance.ResetDailyStats();
            }

            if (SaveManager.Instance != null)
            {
                SaveManager.Instance.SaveGame(SaveManager.Instance.ActiveSaveSlot);
#if UNITY_EDITOR
                Debug.Log("[PlacedInteriorObject] Uyku tamamlandı, yeni güne geçildi ve otomatik kayıt alındı.");
#endif
            }

            bool summaryDone = false;
            var report = new DaySummaryReport
            {
                completedDay = completedDay,
                completedMonth = completedMonth,
                newDay = TimeManager.Instance != null ? TimeManager.Instance.Day : completedDay + 1,
                newMonth = TimeManager.Instance != null ? TimeManager.Instance.Month : completedMonth,
                newSeason = TimeManager.Instance != null ? TimeManager.Instance.CurrentSeason : SeasonType.Spring,
                goldEarned = goldEarned,
                cropsHarvested = cropsHarvested,
                itemsSold = itemsSold,
                passedOut = false,
                passOutFee = 0,
                morningEnergyPercent = 100
            };

            TimeManager.Instance?.SetTimePause(true);
            EndOfDaySummaryUI.GetOrCreateInstance().Show(report, () => summaryDone = true);
            while (!summaryDone)
            {
                yield return null;
            }
            TimeManager.Instance?.SetTimePause(false);

            if (ScreenFader.Instance != null)
            {
                yield return ScreenFader.Instance.FadeIn(0.4f);
            }

            AudioManager.Instance?.PlayMorningJingleSFX();
        }
        finally
        {
            if (mm != null) mm.canMove = true;
            TimeManager.Instance?.SetTimePause(false);
        }
    }

    private void UpdatePromptVisual()
    {
        bool show = isPlayerInRange && CanInteract;

        if (show && interactPrompt == null)
        {
            EnsureInteractPrompt();
        }

        if (interactPrompt != null)
        {
            if (interactPrompt.activeSelf != show)
            {
                interactPrompt.SetActive(show);
            }

            if (show && promptKeyText != null)
            {
                string keyDisplay = "E";
                string bindingPath = "<Keyboard>/e";
                if (inputActions != null)
                {
                    string bound = inputActions.Player.Interact.GetBindingDisplayString();
                    if (!string.IsNullOrEmpty(bound)) keyDisplay = bound.ToUpper();
                    if (inputActions.Player.Interact.bindings.Count > 0 &&
                        !string.IsNullOrEmpty(inputActions.Player.Interact.bindings[0].effectivePath))
                    {
                        bindingPath = inputActions.Player.Interact.bindings[0].effectivePath;
                    }
                }

                Sprite keySprite = KeySpriteProvider.GetKeySprite(bindingPath, out _);
                if (promptKeyIcon != null && keySprite != null)
                {
                    promptKeyIcon.sprite = keySprite;
                    promptKeyIcon.color = Color.white;
                    promptKeyIcon.gameObject.SetActive(true);

                    if (promptFallbackKeyLabel != null)
                    {
                        promptFallbackKeyLabel.gameObject.SetActive(false);
                    }

                    promptKeyText.text = GetInteractionPrompt();
                }
                else
                {
                    if (promptKeyIcon != null) promptKeyIcon.gameObject.SetActive(false);
                    if (promptFallbackKeyLabel != null) promptFallbackKeyLabel.gameObject.SetActive(false);
                    promptKeyText.text = $"[{keyDisplay}] {GetInteractionPrompt()}";
                }
            }
        }
    }

    private void EnsureInteractPrompt()
    {
        if (interactPrompt != null) return;
        if (sourceItem == null || sourceItem.itemType != ItemType.Functional) return;

        Transform existing = transform.Find("[InteractPrompt]");
        if (existing != null)
        {
            interactPrompt = existing.gameObject;
            promptKeyText = interactPrompt.transform.Find("Text")?.GetComponent<TMP_Text>()
                            ?? interactPrompt.GetComponentInChildren<TMP_Text>();
            promptKeyIcon = interactPrompt.transform.Find("KeyIcon")?.GetComponent<Image>();
            return;
        }

        GameObject promptObj = new GameObject("[InteractPrompt]");
        promptObj.transform.SetParent(transform, false);

        float topOffset = (gridSize.y * 0.5f) + 0.35f;
        promptObj.transform.localPosition = new Vector3(0f, topOffset, 0f);

        Canvas canvas = promptObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 50;

        RectTransform rt = promptObj.GetComponent<RectTransform>();
        if (rt != null)
        {
            rt.sizeDelta = new Vector2(4f, 1f);
            rt.localScale = new Vector3(0.015f, 0.015f, 1f);
        }

        UISkinAssets skin = usePixelArtSkin ? UIFontProvider.SkinAssets : null;
        if (skin != null && skin.tooltipFrame != null)
        {
            Image bgImg = promptObj.AddComponent<Image>();
            UIFontProvider.ApplySlicedSprite(bgImg, skin.tooltipFrame, new Color(1f, 1f, 1f, 0.96f));
            bgImg.raycastTarget = false;
        }

        HorizontalLayoutGroup hlg = promptObj.AddComponent<HorizontalLayoutGroup>();
        hlg.padding = new RectOffset(14, 14, 6, 6);
        hlg.spacing = 6f;
        hlg.childAlignment = TextAnchor.MiddleCenter;
        hlg.childControlWidth = false;
        hlg.childControlHeight = false;
        hlg.childForceExpandWidth = false;
        hlg.childForceExpandHeight = false;

        ContentSizeFitter csf = promptObj.AddComponent<ContentSizeFitter>();
        csf.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        GameObject iconObj = new GameObject("KeyIcon");
        iconObj.transform.SetParent(promptObj.transform, false);
        RectTransform iconRt = iconObj.AddComponent<RectTransform>();
        iconRt.sizeDelta = new Vector2(24f, 24f);
        LayoutElement iconLe = iconObj.AddComponent<LayoutElement>();
        iconLe.preferredWidth = 24f;
        iconLe.preferredHeight = 24f;
        promptKeyIcon = iconObj.AddComponent<Image>();
        promptKeyIcon.preserveAspect = true;
        promptKeyIcon.raycastTarget = false;

        GameObject fallbackObj = new GameObject("FallbackLabel");
        fallbackObj.transform.SetParent(iconObj.transform, false);
        RectTransform fbRt = fallbackObj.AddComponent<RectTransform>();
        fbRt.anchorMin = Vector2.zero;
        fbRt.anchorMax = Vector2.one;
        fbRt.offsetMin = Vector2.zero;
        fbRt.offsetMax = Vector2.zero;
        TextMeshProUGUI fbTmp = fallbackObj.AddComponent<TextMeshProUGUI>();
        fbTmp.alignment = TextAlignmentOptions.Center;
        fbTmp.fontSize = 12;
        fbTmp.color = Color.black;
        UIFontProvider.ApplyMicroFont(fbTmp);
        fallbackObj.SetActive(false);
        promptFallbackKeyLabel = fbTmp;

        GameObject textObj = new GameObject("Text");
        textObj.transform.SetParent(promptObj.transform, false);
        TextMeshProUGUI tmp = textObj.AddComponent<TextMeshProUGUI>();
        tmp.alignment = TextAlignmentOptions.MidlineLeft;
        tmp.fontSize = 20;
        tmp.color = Color.white;
        tmp.outlineWidth = 0.25f;
        tmp.outlineColor = Color.black;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        UIFontProvider.ApplyPrimaryFont(tmp);

        ContentSizeFitter textCsf = textObj.AddComponent<ContentSizeFitter>();
        textCsf.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        textCsf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        interactPrompt = promptObj;
        promptKeyText = tmp;
        InteractPromptSorting.ApplyTopWorldSorting(interactPrompt);
        interactPrompt.SetActive(false);
    }
}

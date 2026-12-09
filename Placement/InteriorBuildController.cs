using System.Collections.Generic;
using TMPro;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.Tilemaps;
using UnityEngine.UI;

/// <summary>
/// Manages interior build mode: room detection, build session state, tile/furniture placement,
/// cursor previews, and free-pan camera control.
/// </summary>
public partial class InteriorBuildController : MonoBehaviour
{
    public static InteriorBuildController Instance { get; private set; }

    [Header("Room and Player")]
    [SerializeField] private Transform playerTransform;
    [Tooltip("Player visuals object hidden while build mode is active.")]
    [SerializeField] private GameObject playerVisuals;

    [Header("Legacy Fallback References")]
    [Tooltip("Fallback floor Tilemap used when no EditableInteriorRoom is present.")]
    [SerializeField] private Tilemap intFloorsTilemap;
    [Tooltip("Fallback wall Tilemap used when no EditableInteriorRoom is present.")]
    [SerializeField] private Tilemap intWallsTilemap;
    [Tooltip("Fallback room bounds Collider2D used when no EditableInteriorRoom is present.")]
    [SerializeField] private Collider2D interiorBounds;
    [Tooltip("Fallback parent Transform for placed objects when no EditableInteriorRoom is present.")]
    [SerializeField] private Transform placedObjectsContainer;

    [Header("Preview Cursors")]
    [SerializeField] private SpriteRenderer gridCursorHighlight;
    [Tooltip("Ghost preview renderer shown under the cursor for Decoration and Functional items.")]
    [SerializeField] private SpriteRenderer ghostObjectPreview;

    [Header("UI - HUD Management")]
    [Tooltip("Main gameplay HUD root hidden while build mode is active.")]
    [SerializeField] private GameObject gameplayHUDToHide;
    [Tooltip("Categorized scrollable mini decor toolbar.")]
    [SerializeField] private MiniDecorToolbarUI miniToolbarUI;

    [Header("UI - Control Prompts")]
    [Tooltip("Root object for the '[B] Build Mode' prompt shown inside editable rooms.")]
    [SerializeField] private GameObject roomEntryPromptHUD;
    [Tooltip("Control guide HUD displayed while build mode is active.")]
    [SerializeField] private GameObject buildControlsHUD;
    [Tooltip("Counter text next to the R key prompt (e.g., 1/4 or rotation angle).")]
    [SerializeField] private TextMeshProUGUI variationCounterText;
    [Tooltip("Group hidden when the selected tile has no variations.")]
    [SerializeField] private GameObject variationPromptGroup;

    [Header("Sound Effects")]
    [SerializeField] private AudioClip paintTileSFX;
    [SerializeField] private AudioClip revertTileSFX;

    [Header("Camera Management")]
    [Tooltip("Free-pan camera speed in build mode.")]
    [SerializeField] private float cameraPanSpeed = 10f;
    [Tooltip("Optional: auto-detects the active CinemachineCamera if left unassigned.")]
    [SerializeField] private CinemachineCamera activeVirtualCamera;

    [Header("Grid Overlay")]
    [Tooltip("Displays the surface-aware corner '+' grid while Build Mode is active.")]
    [SerializeField] private bool showInteriorGrid = true;

    private Transform originalCameraFollow;
    private Transform originalCameraLookAt;
    private Transform buildCameraTarget;

    public bool IsBuildModeActive { get; private set; } = false;

    private EditableInteriorRoom currentRoom;
    public EditableInteriorRoom CurrentRoom => currentRoom;

    public Tilemap ActiveFloorsTilemap => currentRoom != null && currentRoom.FloorsTilemap != null ? currentRoom.FloorsTilemap : intFloorsTilemap;
    public Tilemap ActiveWallsTilemap => currentRoom != null && currentRoom.WallsTilemap != null ? currentRoom.WallsTilemap : intWallsTilemap;
    public Collider2D ActiveRoomBounds => currentRoom != null && currentRoom.RoomBounds != null ? currentRoom.RoomBounds : interiorBounds;
    public Transform ActivePlacedContainer => currentRoom != null && currentRoom.PlacedObjectsContainer != null ? currentRoom.PlacedObjectsContainer : placedObjectsContainer;

    private ItemData activeSelectedItem;
    private int currentVariationIndex = 0;
    private int currentRotationIndex = 0;

    // Snapshots for session revert/cancel and inventory net-delta calculation.
    private readonly Dictionary<Vector3Int, TileBase> originalFloorTiles = new Dictionary<Vector3Int, TileBase>();
    private readonly Dictionary<Vector3Int, TileBase> originalWallTiles = new Dictionary<Vector3Int, TileBase>();

    private readonly Dictionary<Vector3Int, ItemData> sessionStartFloorItems = new Dictionary<Vector3Int, ItemData>();
    private readonly Dictionary<Vector3Int, ItemData> sessionStartWallItems = new Dictionary<Vector3Int, ItemData>();

    private readonly Dictionary<Vector3Int, ItemData> workingFloorItems = new Dictionary<Vector3Int, ItemData>();
    private readonly Dictionary<Vector3Int, int> workingFloorVariations = new Dictionary<Vector3Int, int>();
    private readonly Dictionary<Vector3Int, ItemData> workingWallItems = new Dictionary<Vector3Int, ItemData>();
    private readonly Dictionary<Vector3Int, int> workingWallVariations = new Dictionary<Vector3Int, int>();

    private readonly List<PlacedInteriorObject> stagedPlacedObjects = new List<PlacedInteriorObject>();
    private readonly List<PlacedInteriorObject> sessionRemovedPlacedObjects = new List<PlacedInteriorObject>();
    private readonly List<PlacedInteriorObject> allPlacedObjects = new List<PlacedInteriorObject>();

    private readonly HashSet<ItemData> cachedSessionItems = new HashSet<ItemData>();
    private readonly List<Vector3Int> cachedWallColumnCells = new List<Vector3Int>();
    private static readonly string[] RotationLabels = { "0°", "90°", "180°", "270°" };

    private Vector3 entryPlayerPosition;
    private MovementManager movementManager;
    private Rigidbody2D playerRigidbody;
    private PlayerInteraction playerInteraction;
    private Camera mainCamera;
    private bool isPlayerInsideRoom = false;
    private GameControls inputActions;

    private static Sprite defaultSquareSprite;
    private SpriteRenderer ghostObjectPreviewTop;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else
        {
            Debug.LogWarning($"[InteriorBuildController] Sahnede birden fazla InteriorBuildController bulundu ({gameObject.name} üzerinde). Fazlalık bileşen kaldırılıyor.");
            Destroy(this);
            return;
        }

        mainCamera = Camera.main;

        inputActions = new GameControls();
        ControlsManager.ApplySavedOverrides(inputActions);

        EnsurePlacedContainer();
        EnsureCursorVisuals();
        EnsureGhostPreviewRenderer();
    }

    private void OnEnable()
    {
        inputActions?.Player.Enable();
        ControlsManager.OnControlsChanged += ReloadControls;
        if (inputActions != null)
        {
            inputActions.Player.BuildMode.started += OnBuildModeAction;
        }
    }

    private void OnDisable()
    {
        ControlsManager.OnControlsChanged -= ReloadControls;
        if (inputActions != null)
        {
            inputActions.Player.BuildMode.started -= OnBuildModeAction;
            inputActions.Player.Disable();
        }
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            inputActions?.Dispose();
            inputActions = null;

            if (gridCursorHighlight != null && gridCursorHighlight.gameObject != null && gridCursorHighlight.gameObject.name == "[GridCursorHighlight]")
            {
                Destroy(gridCursorHighlight.gameObject);
            }
            if (ghostObjectPreview != null && ghostObjectPreview.gameObject != null && ghostObjectPreview.gameObject.name == "[GhostObjectPreview]")
            {
                Destroy(ghostObjectPreview.gameObject);
            }
            if (ghostObjectPreviewTop != null && ghostObjectPreviewTop.gameObject != null && ghostObjectPreviewTop.gameObject.name == "[GhostObjectPreviewTop]")
            {
                Destroy(ghostObjectPreviewTop.gameObject);
            }
            if (buildCameraTarget != null && buildCameraTarget.gameObject != null && buildCameraTarget.gameObject.name == "[BuildCameraTarget]")
            {
                Destroy(buildCameraTarget.gameObject);
            }
            Instance = null;
        }
    }

    private void ReloadControls()
    {
        if (inputActions != null)
        {
            ControlsManager.ApplySavedOverrides(inputActions);
        }
        UpdateRoomEntryPromptKeyIcon();
    }

    private void Start()
    {
        if (mainCamera == null) mainCamera = Camera.main;

        ResolvePlayerReferences();
        UpdateRoomEntryPromptKeyIcon();
        ExitBuildModeInstant();
    }

    private void ResolvePlayerReferences()
    {
        if (playerTransform == null && PlayerStats.Instance != null)
        {
            playerTransform = PlayerStats.Instance.transform;
        }

        if (playerTransform != null)
        {
            if (movementManager == null) movementManager = playerTransform.GetComponent<MovementManager>();
            if (playerRigidbody == null) playerRigidbody = playerTransform.GetComponent<Rigidbody2D>();
            if (playerInteraction == null) playerInteraction = playerTransform.GetComponent<PlayerInteraction>();

            if (playerVisuals == null)
            {
                var anim = playerTransform.GetComponentInChildren<Animator>();
                if (anim != null) playerVisuals = anim.gameObject;
            }
        }
    }

    private void EnsurePlacedContainer()
    {
        if (placedObjectsContainer == null)
        {
            GameObject containerObj = GameObject.Find("[Placed Interior Objects]");
            if (containerObj == null)
            {
                containerObj = new GameObject("[Placed Interior Objects]");
            }
            placedObjectsContainer = containerObj.transform;
        }
    }

    private void EnsureCursorVisuals()
    {
        if (gridCursorHighlight != null && gridCursorHighlight.gameObject != null && gridCursorHighlight.gameObject.name != "[GridCursorHighlight]")
        {
            gridCursorHighlight = null;
        }

        if (gridCursorHighlight == null)
        {
            GameObject existing = GameObject.Find("[GridCursorHighlight]");
            if (existing != null)
            {
                gridCursorHighlight = existing.GetComponent<SpriteRenderer>();
            }

            if (gridCursorHighlight == null)
            {
                GameObject cursorObj = new GameObject("[GridCursorHighlight]");
                gridCursorHighlight = cursorObj.AddComponent<SpriteRenderer>();
            }
        }

        // Detach from any scaled parent so cursor dimensions stay in world units.
        if (gridCursorHighlight != null && gridCursorHighlight.transform.parent != null)
        {
            gridCursorHighlight.transform.SetParent(null, true);
        }

        if (gridCursorHighlight != null)
        {
            gridCursorHighlight.drawMode = SpriteDrawMode.Simple;

            if (gridCursorHighlight.sprite == null)
            {
                if (defaultSquareSprite == null)
                {
                    Texture2D whiteTex = new Texture2D(1, 1);
                    whiteTex.SetPixel(0, 0, Color.white);
                    whiteTex.Apply();
                    defaultSquareSprite = Sprite.Create(whiteTex, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f), 1f);
                }
                gridCursorHighlight.sprite = defaultSquareSprite;
            }

            int uiLayerId = SortingLayer.NameToID("UI");
            if (SortingLayer.IsValid(uiLayerId))
            {
                gridCursorHighlight.sortingLayerName = "UI";
            }
            gridCursorHighlight.sortingOrder = 500;
        }
    }

    private void EnsureGhostPreviewRenderer()
    {
        if (ghostObjectPreview == null)
        {
            GameObject existing = GameObject.Find("[GhostObjectPreview]");
            if (existing != null)
            {
                ghostObjectPreview = existing.GetComponent<SpriteRenderer>();
            }

            if (ghostObjectPreview == null)
            {
                GameObject ghostObj = new GameObject("[GhostObjectPreview]");
                ghostObjectPreview = ghostObj.AddComponent<SpriteRenderer>();
            }
        }

        if (ghostObjectPreviewTop == null)
        {
            GameObject existing = GameObject.Find("[GhostObjectPreviewTop]");
            if (existing != null)
            {
                ghostObjectPreviewTop = existing.GetComponent<SpriteRenderer>();
            }

            if (ghostObjectPreviewTop == null)
            {
                GameObject ghostTopObj = new GameObject("[GhostObjectPreviewTop]");
                ghostObjectPreviewTop = ghostTopObj.AddComponent<SpriteRenderer>();
            }
        }

        // Detach from any scaled parent so ghost preview dimensions stay in world units.
        if (ghostObjectPreview != null && ghostObjectPreview.transform.parent != null)
        {
            ghostObjectPreview.transform.SetParent(null, true);
        }
        if (ghostObjectPreviewTop != null && ghostObjectPreviewTop.transform.parent != null)
        {
            ghostObjectPreviewTop.transform.SetParent(null, true);
        }

        int uiLayerId = SortingLayer.NameToID("UI");

        if (ghostObjectPreview != null)
        {
            ghostObjectPreview.drawMode = SpriteDrawMode.Simple;

            if (SortingLayer.IsValid(uiLayerId))
            {
                ghostObjectPreview.sortingLayerName = "UI";
            }
            ghostObjectPreview.sortingOrder = 501;
            ghostObjectPreview.gameObject.SetActive(false);
        }

        if (ghostObjectPreviewTop != null)
        {
            ghostObjectPreviewTop.drawMode = SpriteDrawMode.Simple;

            if (SortingLayer.IsValid(uiLayerId))
            {
                ghostObjectPreviewTop.sortingLayerName = "UI";
            }
            ghostObjectPreviewTop.sortingOrder = 502;
            ghostObjectPreviewTop.gameObject.SetActive(false);
        }
    }

    private void CollectExistingPlacedObjects()
    {
        allPlacedObjects.Clear();

        Transform container = ActivePlacedContainer;
        if (container != null)
        {
            PlacedInteriorObject[] inContainer = container.GetComponentsInChildren<PlacedInteriorObject>(true);
            if (inContainer != null && inContainer.Length > 0)
            {
                allPlacedObjects.AddRange(inContainer);
                return;
            }
        }

        PlacedInteriorObject[] existing = FindObjectsByType<PlacedInteriorObject>(FindObjectsInactive.Exclude);
        if (existing != null)
        {
            Collider2D bounds = ActiveRoomBounds;
            foreach (var obj in existing)
            {
                if (obj == null) continue;
                if (bounds != null && bounds.OverlapPoint(obj.transform.position))
                {
                    allPlacedObjects.Add(obj);
                }
                else if (bounds == null)
                {
                    allPlacedObjects.Add(obj);
                }
            }
        }
    }

    private void Update()
    {
        if (playerTransform == null)
        {
            ResolvePlayerReferences();
            if (playerTransform == null) return;
        }

        if (!IsBuildModeActive)
        {
            Vector2 playerPos = playerTransform.position;
            EditableInteriorRoom detectedRoom = null;

            for (int i = 0; i < EditableInteriorRoom.AllRooms.Count; i++)
            {
                var room = EditableInteriorRoom.AllRooms[i];
                if (room != null && room.ContainsPoint(playerPos))
                {
                    detectedRoom = room;
                    break;
                }
            }

            bool insideFallback = (detectedRoom == null && interiorBounds != null && interiorBounds.OverlapPoint(playerPos));

            bool roomChanged = (currentRoom != detectedRoom);
            currentRoom = detectedRoom;

            bool wasInside = isPlayerInsideRoom;
            isPlayerInsideRoom = (currentRoom != null || insideFallback);

            if (roomChanged || isPlayerInsideRoom != wasInside)
            {
                UpdatePromptHUD();
            }
            return;
        }

        HandleCameraPanInput();
        HandleBuildModeInput();
        UpdateCursorHighlight();
    }

    /// <summary>
    /// Explicitly assigns the active room (e.g., after a save load or door transition).
    /// </summary>
    public void SetCurrentRoom(EditableInteriorRoom room)
    {
        bool roomChanged = (currentRoom != room);
        currentRoom = room;
        bool wasInside = isPlayerInsideRoom;
        isPlayerInsideRoom = (currentRoom != null);

        if (roomChanged || isPlayerInsideRoom != wasInside)
        {
            UpdatePromptHUD();
        }
    }

    private void UpdatePromptHUD()
    {
        if (IsBuildModeActive)
        {
            if (roomEntryPromptHUD != null) roomEntryPromptHUD.SetActive(false);
            if (buildControlsHUD != null) buildControlsHUD.SetActive(true);

            if (activeSelectedItem != null)
            {
                if (activeSelectedItem.itemType == ItemType.Flooring || activeSelectedItem.itemType == ItemType.Wallpaper)
                {
                    bool hasVariations = activeSelectedItem.VariationCount > 1;
                    if (variationPromptGroup != null) variationPromptGroup.SetActive(hasVariations);
                    if (variationCounterText != null && hasVariations)
                    {
                        variationCounterText.text = $"({currentVariationIndex + 1}/{activeSelectedItem.VariationCount})";
                    }
                }
                else if (activeSelectedItem.itemType == ItemType.Decoration || activeSelectedItem.itemType == ItemType.Functional)
                {
                    if (variationPromptGroup != null) variationPromptGroup.SetActive(true);
                    if (variationCounterText != null)
                    {
                        variationCounterText.text = $"({RotationLabels[currentRotationIndex % 4]})";
                    }
                }
                else
                {
                    if (variationPromptGroup != null) variationPromptGroup.SetActive(false);
                }
            }
            else
            {
                if (variationPromptGroup != null) variationPromptGroup.SetActive(false);
            }
        }
        else
        {
            if (buildControlsHUD != null) buildControlsHUD.SetActive(false);
            bool shouldShowEntryPrompt = isPlayerInsideRoom && (currentRoom != null || ActiveFloorsTilemap != null);
            if (roomEntryPromptHUD != null)
            {
                if (shouldShowEntryPrompt && !roomEntryPromptHUD.activeSelf)
                {
                    UpdateRoomEntryPromptKeyIcon();
                }
                roomEntryPromptHUD.SetActive(shouldShowEntryPrompt);
            }
        }
    }

    private void UpdateRoomEntryPromptKeyIcon()
    {
        if (roomEntryPromptHUD == null) return;

        Transform iconT = roomEntryPromptHUD.transform.Find("BuildMode/Icon");
        if (iconT == null) return;

        string bindingPath = (inputActions != null && inputActions.Player.BuildMode.bindings.Count > 0)
            ? inputActions.Player.BuildMode.bindings[0].effectivePath
            : "<Keyboard>/b";
        if (string.IsNullOrEmpty(bindingPath)) bindingPath = "<Keyboard>/b";

        Sprite keySprite = KeySpriteProvider.GetKeySprite(bindingPath, out bool isFallbackBlank);
        Image iconImage = iconT.GetComponent<Image>();
        if (iconImage != null && keySprite != null)
        {
            iconImage.sprite = keySprite;
            iconImage.type = Image.Type.Simple;
            iconImage.preserveAspect = true;
            iconImage.color = Color.white;
        }

        TMP_Text labelText = iconT.GetComponentInChildren<TMP_Text>(true);
        if (labelText != null)
        {
            if (keySprite != null && !isFallbackBlank)
            {
                labelText.gameObject.SetActive(false);
            }
            else
            {
                labelText.gameObject.SetActive(true);
                labelText.text = KeySpriteProvider.GetShortKeyLabel(bindingPath);
            }
        }
    }

    public void SetActiveItem(ItemData item)
    {
        activeSelectedItem = item;
        currentVariationIndex = 0;
        currentRotationIndex = 0;
        UpdatePromptHUD();
        UpdateCursorHighlight();
        RefreshInteriorSurfaceGrid();
    }

    /// <summary>
    /// Updates PlacementGridOverlay to match the selected item's target surface:
    /// hidden when empty, 1x1 floor grid, 1x2 vertical wallpaper strips, or 1x1 wall decor grid.
    /// </summary>
    public void RefreshInteriorSurfaceGrid()
    {
        if (!IsBuildModeActive || !showInteriorGrid || activeSelectedItem == null)
        {
            PlacementGridOverlay.Instance?.Hide();
            return;
        }

        if (activeSelectedItem.itemType == ItemType.Wallpaper)
        {
            Tilemap wallsMap = ActiveWallsTilemap;
            if (wallsMap == null)
            {
                PlacementGridOverlay.Instance?.Hide();
                return;
            }

            var columnMinMax = new Dictionary<int, (int minY, int maxY)>();
            foreach (var pos in wallsMap.cellBounds.allPositionsWithin)
            {
                bool valid = currentRoom != null
                    ? currentRoom.IsCellBuildable(pos, PlacementSurface.WallOnly)
                    : wallsMap.HasTile(pos);
                if (!valid) continue;

                if (columnMinMax.TryGetValue(pos.x, out var range))
                {
                    columnMinMax[pos.x] = (Mathf.Min(range.minY, pos.y), Mathf.Max(range.maxY, pos.y));
                }
                else
                {
                    columnMinMax[pos.x] = (pos.y, pos.y);
                }
            }

            var strips = new List<(Vector3 bottomCenter, Vector3 topCenter)>(columnMinMax.Count);
            foreach (var kvp in columnMinMax)
            {
                Vector3 bot = wallsMap.GetCellCenterWorld(new Vector3Int(kvp.Key, kvp.Value.minY, 0));
                Vector3 top = wallsMap.GetCellCenterWorld(new Vector3Int(kvp.Key, kvp.Value.maxY, 0));
                strips.Add((bot, top));
            }

            Vector3 cs = wallsMap.cellSize;
            PlacementGridOverlay.GetOrCreateInstance().SetVerticalStrips(strips, new Vector2(cs.x, cs.y));
            return;
        }

        if (activeSelectedItem.PlacementSurface == PlacementSurface.WallOnly)
        {
            Tilemap wallsMap = ActiveWallsTilemap;
            if (wallsMap == null)
            {
                PlacementGridOverlay.Instance?.Hide();
                return;
            }

            var wallCells = new List<Vector3>();
            foreach (var pos in wallsMap.cellBounds.allPositionsWithin)
            {
                bool valid = currentRoom != null
                    ? currentRoom.IsCellBuildable(pos, PlacementSurface.WallOnly)
                    : wallsMap.HasTile(pos);
                if (valid)
                {
                    wallCells.Add(wallsMap.GetCellCenterWorld(pos));
                }
            }

            Vector3 cs = wallsMap.cellSize;
            PlacementGridOverlay.GetOrCreateInstance().SetCells(wallCells, new Vector2(cs.x, cs.y));
            return;
        }

        Tilemap floorsMap = ActiveFloorsTilemap;
        if (floorsMap == null)
        {
            PlacementGridOverlay.Instance?.Hide();
            return;
        }

        var floorCells = new List<Vector3>();
        foreach (var pos in floorsMap.cellBounds.allPositionsWithin)
        {
            bool valid = currentRoom != null
                ? currentRoom.IsCellBuildable(pos, PlacementSurface.FloorOrRug)
                : floorsMap.HasTile(pos);
            if (valid)
            {
                floorCells.Add(floorsMap.GetCellCenterWorld(pos));
            }
        }

        Vector3 floorCellSize = floorsMap.cellSize;
        PlacementGridOverlay.GetOrCreateInstance().SetCells(floorCells, new Vector2(floorCellSize.x, floorCellSize.y));
    }

    private Sprite GetTileSprite(TileBase tile)
    {
        if (tile == null) return null;
        if (tile is Tile t && t.sprite != null) return t.sprite;

        TileData tileData = new TileData();
        tile.GetTileData(Vector3Int.zero, null, ref tileData);
        if (tileData.sprite != null) return tileData.sprite;

        return activeSelectedItem != null ? activeSelectedItem.icon : null;
    }
}

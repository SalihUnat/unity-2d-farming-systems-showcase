using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Controls auto-connecting visuals, layered cardinal/diagonal attachments, Side-Part extensions,
/// and foot-level collision for player-placed outdoor wooden fences based on 8-neighbor cells.
/// </summary>
[DisallowMultipleComponent]
public class PlacedFence : MonoBehaviour
{
    private static readonly Dictionary<Vector3Int, PlacedFence> FencesByCell = new Dictionary<Vector3Int, PlacedFence>();

    private static readonly Vector3Int[] NeighborOffsets8 =
    {
        new Vector3Int(0, 1, 0),   // N
        new Vector3Int(1, 1, 0),   // NE
        new Vector3Int(1, 0, 0),   // E
        new Vector3Int(1, -1, 0),  // SE
        new Vector3Int(0, -1, 0),  // S
        new Vector3Int(-1, -1, 0), // SW
        new Vector3Int(-1, 0, 0),  // W
        new Vector3Int(-1, 1, 0)   // NW
    };

    [Header("Sorting & Collision")]
    [SerializeField] private string fenceSortingLayerName = "Objects";
    [SerializeField] private int fenceSortingOrder = 0;
    [SerializeField] private Vector2 footColliderSize = new Vector2(0.85f, 0.55f);
    [SerializeField] private Vector2 footColliderOffset = new Vector2(0f, -0.15f);

    [Header("Cardinal & Junction Sprites (fence_01_16x16)")]
    [SerializeField] private Sprite isolatedSprite;           // slice 7
    [SerializeField] private Sprite endUpSprite;              // slice 10 (connects Up)
    [SerializeField] private Sprite endRightSprite;           // slice 19 (connects Right)
    [SerializeField] private Sprite endDownSprite;            // slice 9  (connects Down)
    [SerializeField] private Sprite endLeftSprite;            // slice 20 (connects Left)
    [SerializeField] private Sprite horizontalSprite;         // slice 1  (Left + Right)
    [SerializeField] private Sprite verticalSprite;           // slice 3  (Up + Down)
    [SerializeField] private Sprite cornerTopLeftSprite;      // slice 0  (Right + Down)
    [SerializeField] private Sprite cornerTopRightSprite;     // slice 2  (Left + Down)
    [SerializeField] private Sprite cornerBottomLeftSprite;   // slice 6  (Up + Right)
    [SerializeField] private Sprite cornerBottomRightSprite;  // slice 8  (Up + Left)
    [SerializeField] private Sprite junctionHorizontalSprite; // slice 4  (T/Cross with L+R)
    [SerializeField] private Sprite junctionVerticalSprite;   // slice 5  (T with U+D)

    [Header("Diagonal Corner Sprites & Side-Parts (Fence_C1..C4)")]
    [SerializeField] private Sprite c1MainSprite; // slice 14 (SW: -1, -1)
    [SerializeField] private Sprite c1SideSprite; // slice 18 (offset 0, -1)
    [SerializeField] private Sprite c2MainSprite; // slice 17 (NE: +1, +1)
    [SerializeField] private Sprite c2SideSprite; // slice 13 (offset 0, +1)
    [SerializeField] private Sprite c3MainSprite; // slice 11 (SE: +1, -1)
    [SerializeField] private Sprite c3SideSprite; // slice 15 (offset 0, -1)
    [SerializeField] private Sprite c4MainSprite; // slice 16 (NW: -1, +1)
    [SerializeField] private Sprite c4SideSprite; // slice 12 (offset 0, +1)

    private SpriteRenderer mainRenderer;
    private SpriteRenderer sidePartRenderer;
    private SpriteRenderer junctionPartRenderer;
    private readonly List<SpriteRenderer> extraLayerRenderers = new List<SpriteRenderer>();
    private BoxCollider2D footCollider;
    private Vector3Int registeredCell;
    private bool isRegistered;

    private void Awake()
    {
        EnsureComponents();
    }

    private void OnEnable()
    {
        if (TryGetComponent(out PlacedOutdoorObject outdoor) && outdoor.SourceItem != null)
        {
            RegisterCell(outdoor.Cell);
        }
    }

    private void OnDisable()
    {
        Vector3Int prevCell = registeredCell;
        bool wasRegistered = isRegistered;
        UnregisterCell();

        if (wasRegistered && gameObject.scene.isLoaded)
        {
            RefreshNeighborsOf(prevCell);
        }
    }

    /// <summary>
    /// Configures components, registers this fence at the given cell, and refreshes self + 8 neighbors.
    /// </summary>
    public void InitializeAtCell(Vector3Int cell)
    {
        EnsureComponents();
        transform.localScale = Vector3.one;
        transform.localRotation = Quaternion.identity;

        if (mainRenderer != null)
        {
            mainRenderer.sortingLayerName = fenceSortingLayerName;
            mainRenderer.sortingOrder = fenceSortingOrder;
        }

        if (footCollider != null)
        {
            footCollider.isTrigger = false;
            footCollider.size = footColliderSize;
            footCollider.offset = footColliderOffset;
        }

        RegisterCell(cell);
        RefreshConnections();
        RefreshNeighborsOf(cell);
    }

    /// <summary>
    /// Resets all auxiliary sprite layers, then applies cardinal and diagonal connections independently.
    /// </summary>
    public void RefreshConnections()
    {
        EnsureComponents();
        if (mainRenderer == null || !isRegistered) return;

        ResetAuxiliaryLayers();

        bool u = HasFenceAt(registeredCell + new Vector3Int(0, 1, 0));
        bool r = HasFenceAt(registeredCell + new Vector3Int(1, 0, 0));
        bool d = HasFenceAt(registeredCell + new Vector3Int(0, -1, 0));
        bool l = HasFenceAt(registeredCell + new Vector3Int(-1, 0, 0));

        bool ne = HasFenceAt(registeredCell + new Vector3Int(1, 1, 0));
        bool nw = HasFenceAt(registeredCell + new Vector3Int(-1, 1, 0));
        bool se = HasFenceAt(registeredCell + new Vector3Int(1, -1, 0));
        bool sw = HasFenceAt(registeredCell + new Vector3Int(-1, -1, 0));

        int cardinalMask = (u ? 1 : 0) | (r ? 2 : 0) | (d ? 4 : 0) | (l ? 8 : 0);

        mainRenderer.sortingLayerName = fenceSortingLayerName;
        mainRenderer.sortingOrder = fenceSortingOrder;
        mainRenderer.sprite = ResolveCardinalSprite(cardinalMask, out Sprite junctionOverlay);

        if (junctionOverlay != null && junctionPartRenderer != null)
        {
            ApplyLayerRenderer(junctionPartRenderer, junctionOverlay, Vector3.zero, -1);
        }

        // Diagonal connections are layered independently so cardinal + diagonal neighbors combine seamlessly.
        int extraIdx = 0;
        bool usedSidePart = false;

        if (sw && !d && !l && c1MainSprite != null)
        {
            ApplyDiagonalPair(c1MainSprite, c1SideSprite, new Vector3(0f, -1f, 0f), ref usedSidePart, ref extraIdx);
        }

        if (ne && !u && !r && c2MainSprite != null)
        {
            ApplyDiagonalPair(c2MainSprite, c2SideSprite, new Vector3(0f, 1f, 0f), ref usedSidePart, ref extraIdx);
        }

        if (se && !d && !r && c3MainSprite != null)
        {
            ApplyDiagonalPair(c3MainSprite, c3SideSprite, new Vector3(0f, -1f, 0f), ref usedSidePart, ref extraIdx);
        }

        if (nw && !u && !l && c4MainSprite != null)
        {
            ApplyDiagonalPair(c4MainSprite, c4SideSprite, new Vector3(0f, 1f, 0f), ref usedSidePart, ref extraIdx);
        }
    }

    /// <summary>
    /// Returns the primary preview sprite for a fence placed at targetCell.
    /// </summary>
    public Sprite GetPreviewSpriteAtCell(Vector3Int targetCell)
    {
        bool u = HasFenceAt(targetCell + new Vector3Int(0, 1, 0));
        bool r = HasFenceAt(targetCell + new Vector3Int(1, 0, 0));
        bool d = HasFenceAt(targetCell + new Vector3Int(0, -1, 0));
        bool l = HasFenceAt(targetCell + new Vector3Int(-1, 0, 0));

        int mask = (u ? 1 : 0) | (r ? 2 : 0) | (d ? 4 : 0) | (l ? 8 : 0);
        if (mask != 0)
        {
            return ResolveCardinalSprite(mask, out _);
        }

        if (HasFenceAt(targetCell + new Vector3Int(-1, -1, 0)) && c1MainSprite != null) return c1MainSprite;
        if (HasFenceAt(targetCell + new Vector3Int(1, 1, 0)) && c2MainSprite != null) return c2MainSprite;
        if (HasFenceAt(targetCell + new Vector3Int(1, -1, 0)) && c3MainSprite != null) return c3MainSprite;
        if (HasFenceAt(targetCell + new Vector3Int(-1, 1, 0)) && c4MainSprite != null) return c4MainSprite;

        return isolatedSprite;
    }

    /// <summary>
    /// Refreshes visual connections for every currently active PlacedFence in the scene.
    /// </summary>
    public static void RefreshAllFences()
    {
        foreach (KeyValuePair<Vector3Int, PlacedFence> kvp in FencesByCell)
        {
            if (kvp.Value != null)
            {
                kvp.Value.RefreshConnections();
            }
        }
    }

    public static bool HasFenceAt(Vector3Int cell)
    {
        return FencesByCell.TryGetValue(cell, out PlacedFence fence) && fence != null;
    }

    private void ResetAuxiliaryLayers()
    {
        if (sidePartRenderer != null)
        {
            sidePartRenderer.sprite = null;
            sidePartRenderer.gameObject.SetActive(false);
        }

        if (junctionPartRenderer != null)
        {
            junctionPartRenderer.sprite = null;
            junctionPartRenderer.gameObject.SetActive(false);
        }

        for (int i = 0; i < extraLayerRenderers.Count; i++)
        {
            if (extraLayerRenderers[i] != null)
            {
                extraLayerRenderers[i].sprite = null;
                extraLayerRenderers[i].gameObject.SetActive(false);
            }
        }
    }

    private void ApplyDiagonalPair(
        Sprite diagMain,
        Sprite diagSide,
        Vector3 sideLocalPos,
        ref bool usedSidePart,
        ref int extraIdx)
    {
        SpriteRenderer mainLayer = GetOrCreateExtraLayer(extraIdx++);
        ApplyLayerRenderer(mainLayer, diagMain, Vector3.zero, -1);

        if (diagSide == null) return;

        if (!usedSidePart && sidePartRenderer != null)
        {
            usedSidePart = true;
            ApplyLayerRenderer(sidePartRenderer, diagSide, sideLocalPos, 0);
        }
        else
        {
            SpriteRenderer sideLayer = GetOrCreateExtraLayer(extraIdx++);
            ApplyLayerRenderer(sideLayer, diagSide, sideLocalPos, 0);
        }
    }

    private void ApplyLayerRenderer(SpriteRenderer sr, Sprite sprite, Vector3 localPos, int orderOffset)
    {
        sr.sprite = sprite;
        sr.sortingLayerName = fenceSortingLayerName;
        sr.sortingOrder = fenceSortingOrder + orderOffset;
        sr.transform.localPosition = localPos;
        sr.gameObject.SetActive(true);
    }

    private Sprite ResolveCardinalSprite(int mask, out Sprite junctionOverlay)
    {
        junctionOverlay = null;
        Sprite result;

        switch (mask)
        {
            case 0:
                result = isolatedSprite;
                break;
            case 1:
                result = endUpSprite;
                break;
            case 2:
                result = endRightSprite;
                break;
            case 4:
                result = endDownSprite;
                break;
            case 8:
                result = endLeftSprite;
                break;
            case 1 | 4:
                result = verticalSprite;
                break;
            case 2 | 8:
                result = horizontalSprite;
                break;
            case 2 | 4:
                result = cornerTopLeftSprite;
                break;
            case 4 | 8:
                result = cornerTopRightSprite;
                break;
            case 1 | 2:
                result = cornerBottomLeftSprite;
                break;
            case 1 | 8:
                result = cornerBottomRightSprite;
                break;
            case 1 | 2 | 4: // T-Right (U + R + D)
                result = endRightSprite;
                junctionOverlay = verticalSprite;
                break;
            case 1 | 4 | 8: // T-Left (U + D + L)
                result = endLeftSprite;
                junctionOverlay = verticalSprite;
                break;
            case 1 | 2 | 8: // T-Up (U + R + L)
                result = endUpSprite;
                junctionOverlay = horizontalSprite;
                break;
            case 2 | 4 | 8: // T-Down (R + D + L)
                result = endDownSprite;
                junctionOverlay = horizontalSprite;
                break;
            case 1 | 2 | 4 | 8: // 4-way (+)
                result = junctionHorizontalSprite != null ? junctionHorizontalSprite : horizontalSprite;
                junctionOverlay = verticalSprite;
                break;
            default:
                result = isolatedSprite;
                break;
        }

        return result != null ? result : isolatedSprite;
    }

    private void RegisterCell(Vector3Int cell)
    {
        if (isRegistered && registeredCell != cell)
        {
            UnregisterCell();
        }

        registeredCell = cell;
        FencesByCell[cell] = this;
        isRegistered = true;
    }

    private void UnregisterCell()
    {
        if (isRegistered && FencesByCell.TryGetValue(registeredCell, out PlacedFence current) && current == this)
        {
            FencesByCell.Remove(registeredCell);
        }
        isRegistered = false;
    }

    private static void RefreshNeighborsOf(Vector3Int centerCell)
    {
        for (int i = 0; i < NeighborOffsets8.Length; i++)
        {
            Vector3Int neighborCell = centerCell + NeighborOffsets8[i];
            if (FencesByCell.TryGetValue(neighborCell, out PlacedFence neighbor) && neighbor != null)
            {
                neighbor.RefreshConnections();
            }
        }
    }

    private SpriteRenderer GetOrCreateExtraLayer(int index)
    {
        while (extraLayerRenderers.Count <= index)
        {
            string layerName = $"Diag-Layer-{extraLayerRenderers.Count}";
            Transform existing = transform.Find(layerName);
            GameObject go = existing != null ? existing.gameObject : new GameObject(layerName);
            if (existing == null) go.transform.SetParent(transform, false);

            SpriteRenderer sr = go.GetComponent<SpriteRenderer>();
            if (sr == null) sr = go.AddComponent<SpriteRenderer>();
            go.SetActive(false);
            extraLayerRenderers.Add(sr);
        }

        return extraLayerRenderers[index];
    }

    private void EnsureComponents()
    {
        if (mainRenderer == null)
        {
            mainRenderer = GetComponent<SpriteRenderer>();
        }

        if (footCollider == null)
        {
            footCollider = GetComponent<BoxCollider2D>();
        }

        if (sidePartRenderer == null)
        {
            sidePartRenderer = GetOrCreateNamedChildRenderer("Side-Part");
        }

        if (junctionPartRenderer == null)
        {
            junctionPartRenderer = GetOrCreateNamedChildRenderer("Junction-Part");
        }
    }

    private SpriteRenderer GetOrCreateNamedChildRenderer(string childName)
    {
        Transform child = transform.Find(childName);
        if (child == null)
        {
            GameObject obj = new GameObject(childName);
            obj.transform.SetParent(transform, false);
            child = obj.transform;
        }

        SpriteRenderer sr = child.GetComponent<SpriteRenderer>();
        if (sr == null)
        {
            sr = child.gameObject.AddComponent<SpriteRenderer>();
        }

        return sr;
    }
}

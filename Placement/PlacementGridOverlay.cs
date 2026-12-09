using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Renders a lightweight, single-draw-call procedural corner '+' grid overlay over valid placement cells.
/// Deduplicates shared cell corners so adjacent cells never overdraw or brighten overlapping '+' marks.
/// </summary>
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class PlacementGridOverlay : MonoBehaviour
{
    public static PlacementGridOverlay Instance { get; private set; }

    [Header("Grid Visual Settings")]
    [Range(0.04f, 0.30f)] public float crossArmLength = 0.12f;
    [Range(0.01f, 0.08f)] public float lineWidth = 0.03f;
    public Color gridColor = new Color(1f, 1f, 1f, 0.35f);
    public string sortingLayerName = "Default";
    public int sortingOrder = 5;

    private MeshFilter meshFilter;
    private MeshRenderer meshRenderer;
    private Mesh gridMesh;

    private readonly HashSet<Vector2Int> uniqueCornerKeys = new HashSet<Vector2Int>();
    private readonly List<Vector3> cachedCorners = new List<Vector3>();
    private readonly List<Vector3> vertices = new List<Vector3>();
    private readonly List<int> indices = new List<int>();

    public static PlacementGridOverlay GetOrCreateInstance()
    {
        if (Instance != null) return Instance;

        PlacementGridOverlay existing = FindAnyObjectByType<PlacementGridOverlay>(FindObjectsInactive.Include);
        if (existing != null)
        {
            Instance = existing;
            return existing;
        }

        GameObject go = new GameObject("PlacementGridOverlay");
        return go.AddComponent<PlacementGridOverlay>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        InitializeComponents();
        Hide();
    }

    private void OnDestroy()
    {
        if (gridMesh != null)
        {
            Destroy(gridMesh);
            gridMesh = null;
        }
        if (Instance == this) Instance = null;
    }

    private void OnValidate()
    {
        if (meshRenderer != null && meshRenderer.enabled && cachedCorners.Count > 0)
        {
            RebuildMeshFromCorners();
        }
    }

    private void InitializeComponents()
    {
        meshFilter = GetComponent<MeshFilter>();
        meshRenderer = GetComponent<MeshRenderer>();

        if (gridMesh == null)
        {
            gridMesh = new Mesh { name = "PlacementGridMesh" };
            gridMesh.MarkDynamic();
        }
        meshFilter.sharedMesh = gridMesh;

        Shader spriteShader = Shader.Find("Sprites/Default");
        if (spriteShader != null && meshRenderer.sharedMaterial == null)
        {
            meshRenderer.sharedMaterial = new Material(spriteShader) { color = gridColor };
        }

        meshRenderer.sortingLayerName = sortingLayerName;
        meshRenderer.sortingOrder = sortingOrder;
    }

    /// <summary>
    /// Draws deduplicated '+' corner markers around every 1x1 cell center in the provided list.
    /// </summary>
    public void SetCells(IReadOnlyList<Vector3> cellCenters, Vector2 cellSize)
    {
        if (meshRenderer == null || gridMesh == null) InitializeComponents();

        if (cellCenters == null || cellCenters.Count == 0)
        {
            Hide();
            return;
        }

        uniqueCornerKeys.Clear();
        cachedCorners.Clear();

        float halfW = cellSize.x * 0.5f;
        float halfH = cellSize.y * 0.5f;

        for (int i = 0; i < cellCenters.Count; i++)
        {
            Vector3 c = cellCenters[i];
            AddUniqueCorner(c.x - halfW, c.y - halfH);
            AddUniqueCorner(c.x + halfW, c.y - halfH);
            AddUniqueCorner(c.x - halfW, c.y + halfH);
            AddUniqueCorner(c.x + halfW, c.y + halfH);
        }

        RebuildMeshFromCorners();
    }

    /// <summary>
    /// Draws '+' corner markers for 1x2 vertical wallpaper columns (corners only at bottomMin and topMax, skipping the middle row).
    /// </summary>
    public void SetVerticalStrips(IReadOnlyList<(Vector3 bottomCenter, Vector3 topCenter)> strips, Vector2 cellSize)
    {
        if (meshRenderer == null || gridMesh == null) InitializeComponents();

        if (strips == null || strips.Count == 0)
        {
            Hide();
            return;
        }

        uniqueCornerKeys.Clear();
        cachedCorners.Clear();

        float halfW = cellSize.x * 0.5f;
        float halfH = cellSize.y * 0.5f;

        for (int i = 0; i < strips.Count; i++)
        {
            Vector3 bot = strips[i].bottomCenter;
            Vector3 top = strips[i].topCenter;

            AddUniqueCorner(bot.x - halfW, bot.y - halfH);
            AddUniqueCorner(bot.x + halfW, bot.y - halfH);
            AddUniqueCorner(top.x - halfW, top.y + halfH);
            AddUniqueCorner(top.x + halfW, top.y + halfH);
        }

        RebuildMeshFromCorners();
    }

    /// <summary>
    /// Hides the grid overlay without destroying the mesh buffer.
    /// </summary>
    public void Hide()
    {
        if (meshRenderer != null)
        {
            meshRenderer.enabled = false;
        }
    }

    private void AddUniqueCorner(float x, float y)
    {
        Vector2Int key = new Vector2Int(Mathf.RoundToInt(x * 1000f), Mathf.RoundToInt(y * 1000f));
        if (uniqueCornerKeys.Add(key))
        {
            cachedCorners.Add(new Vector3(x, y, 0f));
        }
    }

    private void RebuildMeshFromCorners()
    {
        if (meshRenderer == null || gridMesh == null) return;

        if (meshRenderer.sharedMaterial != null)
        {
            meshRenderer.sharedMaterial.color = gridColor;
        }
        meshRenderer.sortingLayerName = sortingLayerName;
        meshRenderer.sortingOrder = sortingOrder;

        vertices.Clear();
        indices.Clear();

        float halfArm = crossArmLength;
        float halfThick = lineWidth * 0.5f;

        for (int i = 0; i < cachedCorners.Count; i++)
        {
            Vector3 p = cachedCorners[i];
            // Horizontal bar of '+'
            AddQuad(p.x - halfArm, p.y - halfThick, p.x + halfArm, p.y + halfThick);
            // Vertical bar of '+'
            AddQuad(p.x - halfThick, p.y - halfArm, p.x + halfThick, p.y + halfArm);
        }

        gridMesh.Clear();
        gridMesh.SetVertices(vertices);
        gridMesh.SetTriangles(indices, 0);
        gridMesh.RecalculateBounds();
        meshRenderer.enabled = cachedCorners.Count > 0;
    }

    private void AddQuad(float xMin, float yMin, float xMax, float yMax)
    {
        int start = vertices.Count;
        vertices.Add(new Vector3(xMin, yMin, 0f));
        vertices.Add(new Vector3(xMax, yMin, 0f));
        vertices.Add(new Vector3(xMax, yMax, 0f));
        vertices.Add(new Vector3(xMin, yMax, 0f));

        indices.Add(start);
        indices.Add(start + 2);
        indices.Add(start + 1);
        indices.Add(start);
        indices.Add(start + 3);
        indices.Add(start + 2);
    }
}

using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Defines a rectangular protected region (such as the Village) where tool actions
/// (mining, chopping, tilling, harvesting) and the tool highlight are disabled.
/// </summary>
[RequireComponent(typeof(BoxCollider2D))]
public class ProtectedZone : MonoBehaviour
{
    private static readonly List<ProtectedZone> ActiveZones = new List<ProtectedZone>();

    [SerializeField] private Color gizmoFillColor = new Color(0.2f, 0.85f, 0.55f, 0.14f);
    [SerializeField] private Color gizmoBorderColor = new Color(0.2f, 0.95f, 0.65f, 0.85f);

    private BoxCollider2D boxCollider;

    private void Awake()
    {
        boxCollider = GetComponent<BoxCollider2D>();
        if (boxCollider != null) boxCollider.isTrigger = true;
    }

    private void OnValidate()
    {
        if (boxCollider == null) boxCollider = GetComponent<BoxCollider2D>();
        if (boxCollider != null) boxCollider.isTrigger = true;
    }

    private void OnEnable()
    {
        if (boxCollider == null) boxCollider = GetComponent<BoxCollider2D>();
        if (!ActiveZones.Contains(this)) ActiveZones.Add(this);
    }

    private void OnDisable()
    {
        ActiveZones.Remove(this);
    }

    /// <summary>
    /// Returns true if the given 2D world position falls inside any active ProtectedZone.
    /// </summary>
    public static bool IsPositionProtected(Vector2 worldPos)
    {
        for (int i = 0; i < ActiveZones.Count; i++)
        {
            ProtectedZone zone = ActiveZones[i];
            if (zone != null && zone.isActiveAndEnabled && zone.ContainsWorldPoint(worldPos))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Returns true if the given GameObject's world position falls inside any active ProtectedZone.
    /// </summary>
    public static bool IsObjectProtected(GameObject target)
    {
        return target != null && IsPositionProtected(target.transform.position);
    }

    private bool ContainsWorldPoint(Vector2 worldPos)
    {
        if (boxCollider == null) boxCollider = GetComponent<BoxCollider2D>();
        if (boxCollider == null) return false;

        Bounds b = boxCollider.bounds;
        return worldPos.x >= b.min.x && worldPos.x <= b.max.x &&
               worldPos.y >= b.min.y && worldPos.y <= b.max.y;
    }

    private void OnDrawGizmos()
    {
        BoxCollider2D col = boxCollider != null ? boxCollider : GetComponent<BoxCollider2D>();
        if (col == null) return;

        Bounds b = col.bounds;
        Gizmos.color = gizmoFillColor;
        Gizmos.DrawCube(b.center, b.size);
        Gizmos.color = gizmoBorderColor;
        Gizmos.DrawWireCube(b.center, b.size);
    }
}

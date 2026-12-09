using System.Collections.Generic;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// Central lookup table resolving saved item IDs and legacy names back to ItemData assets.
/// Loaded from Resources in builds, with an AssetDatabase fallback in the editor.
/// </summary>
[CreateAssetMenu(fileName = "ItemDatabase", menuName = "Game/Item Database")]
public class ItemDatabase : ScriptableObject
{
    private static ItemDatabase _instance;

    public static ItemDatabase Instance
    {
        get
        {
            if (_instance == null)
            {
                // 1. Preferred path: the asset placed under Assets/Resources,
                //    because only Resources assets survive into a build.
                _instance = Resources.Load<ItemDatabase>("ItemDatabase");

                #if UNITY_EDITOR
                // 2. Editor-only convenience: find the asset anywhere in the
                //    project so a misplaced database still resolves in the editor.
                if (_instance == null)
                {
                    string[] guids = AssetDatabase.FindAssets("t:ItemDatabase");
                    if (guids.Length > 0)
                    {
                        string path = AssetDatabase.GUIDToAssetPath(guids[0]);
                        _instance = AssetDatabase.LoadAssetAtPath<ItemDatabase>(path);
                    }
                }
                #endif
            }
            return _instance;
        }
        set => _instance = value;
    }

    [SerializeField] private List<ItemData> allItems = new List<ItemData>();
    public IReadOnlyList<ItemData> AllItems => allItems;
    private Dictionary<string, ItemData> _itemDictionary;

    /// <summary>Number of items currently registered in this database.</summary>
    public int ItemCount => allItems.Count;

    /// <summary>
    /// Rebuilds the lookup dictionary. Called lazily on the first lookup, and
    /// again whenever the dictionary is missing/empty. Keys are compared
    /// case-insensitively: while item ids are lower-case GUIDs, legacy file and
    /// display names were authored by hand and casing must not matter.
    /// </summary>
    public void Initialize()
    {
        _itemDictionary = new Dictionary<string, ItemData>(System.StringComparer.OrdinalIgnoreCase);

        foreach (var item in allItems)
        {
            if (item == null) continue;

            // 1. Stable save id - the key new save files use.
            if (!string.IsNullOrEmpty(item.ItemId) && !_itemDictionary.ContainsKey(item.ItemId))
            {
                _itemDictionary.Add(item.ItemId, item);
            }

            // 2. Asset file name (e.g. "TurnipSeed") - keeps legacy saves working.
            if (!_itemDictionary.ContainsKey(item.name))
            {
                _itemDictionary.Add(item.name, item);
            }

            // 3. Display name shown in the inspector (e.g. "Turnip Seed") -
            //    last-resort key for hand-authored / localised data.
            if (!string.IsNullOrEmpty(item.itemName) && !_itemDictionary.ContainsKey(item.itemName))
            {
                _itemDictionary.Add(item.itemName, item);
            }
        }
    }

    /// <summary>
    /// Non-logging lookup. Tries an id, an asset name or a display name, and
    /// returns false when nothing matches. Prefer this over GetItem when the
    /// caller wants to try several keys before reporting a problem.
    /// </summary>
    public bool TryGetItem(string key, out ItemData item)
    {
        item = null;
        if (string.IsNullOrEmpty(key)) return false;

        if (_itemDictionary == null || _itemDictionary.Count == 0)
        {
            Initialize();
        }

        return _itemDictionary.TryGetValue(key, out item) && item != null;
    }

    /// <summary>
    /// Resolves an item from save data: the stable id first, then the legacy
    /// name that older save files stored. Logs a warning only when both miss,
    /// so a normal legacy load stays quiet.
    /// </summary>
    public ItemData Resolve(string itemId, string legacyName)
    {
        if (TryGetItem(itemId, out ItemData byId)) return byId;
        if (TryGetItem(legacyName, out ItemData byName)) return byName;

        Debug.LogWarning($"[ItemDatabase] Could not resolve item (id='{itemId}', name='{legacyName}').");
        return null;
    }

    /// <summary>
    /// Logging lookup kept for existing callers. Returns null and warns when the
    /// key (id, asset name or display name) is not registered.
    /// </summary>
    public ItemData GetItem(string itemName)
    {
        if (TryGetItem(itemName, out ItemData item))
        {
            return item;
        }

        Debug.LogWarning($"[ItemDatabase] '{itemName}' isimli eşya veritabanında bulunamadı!");
        return null;
    }

#if UNITY_EDITOR
    /// <summary>
    /// Rebuilds the item list from every ItemData asset in the project. Also
    /// reports duplicate ids/names, because a duplicated id would make two items
    /// resolve to the same save entry (R3). Run from the context menu of the
    /// database asset, on entering play mode when the list is empty, and before
    /// every build (see BuildDatabaseValidator).
    /// </summary>
    [ContextMenu("Tüm Eşyaları Otomatik Topla")]
    public void PopulateDatabase()
    {
        allItems.Clear();
        string[] guids = AssetDatabase.FindAssets("t:ItemData");

        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            ItemData item = AssetDatabase.LoadAssetAtPath<ItemData>(path);
            if (item != null)
            {
                allItems.Add(item);
            }
        }

        EditorUtility.SetDirty(this);
        AssetDatabase.SaveAssets();
        Debug.Log($"[ItemDatabase] Başarılı! Toplam {allItems.Count} adet eşya veritabanına eklendi.");

        WarnAboutDuplicateKeys();
    }

    // Duplicate ids or display names silently shadow each other in the lookup
    // dictionary, which would make a save load the wrong item. Report them here
    // so the problem surfaces in the console instead of in a saved game.
    private void WarnAboutDuplicateKeys()
    {
        Dictionary<string, ItemData> seen = new Dictionary<string, ItemData>(System.StringComparer.OrdinalIgnoreCase);

        foreach (ItemData item in allItems)
        {
            if (item == null) continue;

            CheckDuplicateKey(seen, item.ItemId, item);
            CheckDuplicateKey(seen, item.name, item);

            if (!string.IsNullOrEmpty(item.itemName))
            {
                CheckDuplicateKey(seen, item.itemName, item);
            }
        }
    }

    private static void CheckDuplicateKey(Dictionary<string, ItemData> seen, string key, ItemData owner)
    {
        if (string.IsNullOrEmpty(key)) return;

        if (seen.TryGetValue(key, out ItemData other) && other != owner)
        {
            Debug.LogWarning($"[ItemDatabase] Key '{key}' is shared by '{other.name}' and '{owner.name}'. " +
                             "Duplicated item ids break save loading - run " +
                             "'Tools/Inventory/Assign Missing Item IDs'.");
            return;
        }

        seen[key] = owner;
    }
#endif

    /// <summary>
    /// Returns all items configured for purchase in the specified shop.
    /// </summary>
    public List<ItemData> GetItemsForShop(ShopType shopType)
    {
        List<ItemData> shopItems = new List<ItemData>();

        if (_itemDictionary == null || _itemDictionary.Count == 0)
        {
            Initialize();
        }

        foreach (var item in allItems)
        {
            if (item == null) continue;

            if (item.CanBuyInShop(shopType))
            {
                // Guard against duplicate references in allItems.
                if (!shopItems.Contains(item))
                {
                    shopItems.Add(item);
                }
            }
        }

        return shopItems;
    }
}
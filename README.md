# Unity 2D Farming & Life-Sim — C# Systems Showcase

A clean **C# architecture showcase** extracted from a 2D Farming & Life-Sim prototype developed in **Unity 6**. This repository focuses strictly on modular gameplay, persistence, placement, UI coordination, and runtime localization systems.

> **Playable Live WebGL Demo:** [https://codexiii.itch.io/prototype](https://codexiii.itch.io/prototype)

---

## Repository Structure

```text
├── Core/
│   ├── AudioManager.cs
│   ├── GameplaySettings.cs
│   ├── ItemData.cs
│   ├── ItemDatabase.cs
│   └── SceneLoader.cs
├── Localization/
│   ├── LocalizationManager.cs
│   ├── LocalizedText.cs
│   ├── en.json
│   └── tr.json
├── Placement/
│   ├── EditableInteriorRoom.cs
│   ├── InteriorBuildController.cs
│   ├── InteriorBuildController.Input.cs
│   ├── InteriorBuildController.Placement.cs
│   ├── InteriorBuildController.Session.cs
│   ├── OutdoorPlacementController.cs
│   ├── PlacedFence.cs
│   ├── PlacedInteriorObject.cs
│   ├── PlacedOutdoorObject.cs
│   ├── PlacementGridOverlay.cs
│   └── ProtectedZone.cs
├── Save/
│   ├── SaveData.cs
│   └── SaveManager.cs
├── UI/
│   ├── ControlsManager.cs
│   ├── EscapeInputBlocker.cs
│   ├── InventoryManager.cs
│   ├── JournalManager.cs
│   ├── SettingsMenuManager.cs
│   └── UIWindowStack.cs
└── World/
    ├── CropManager.cs
    ├── IBreakGuard.cs
    ├── IInteractable.cs
    ├── IStorageContainer.cs
    ├── TimeManager.cs
    ├── WeatherManager.cs
    └── WorldStorageChest.cs
```

---

## Architectural Highlights

### 1. Persistence & Cross-Platform Save/Load (`Save/`)
- **Atomic Desktop Writes & Backup Recovery (`SaveManager.cs`):** Desktop builds write JSON payloads to a temporary file and swap atomically with `.bak` fallback recovery if a primary save is missing or corrupted.
- **WebGL Compatibility:** Conditional `#if UNITY_WEBGL` storage routes save slots through `PlayerPrefs` so browser builds persist seamlessly without filesystem access.
- **GUID-Based Item Identity & Schema Safety (`SaveData.cs`):** Serialized entries store both a stable asset-GUID (`itemId`) and a legacy name fallback, while `RepairAfterLoad()` normalizes null collections and default values omitted by `UnityEngine.JsonUtility`.

### 2. 8-Neighbor Auto-Tiling Fence System (`Placement/PlacedFence.cs`)
- Maintains a static spatial cell registry (`Dictionary<Vector3Int, PlacedFence>`) for $O(1)$ neighbor lookups.
- Evaluates cardinal and diagonal neighbors on placement/removal to dynamically compose main sprites, junction overlays, and layered Side-Part extensions, paired with a consistent foot-level `BoxCollider2D`.

### 3. Grid & Transactional Interior Placement (`Placement/`)
- **Outdoor Grid Placement (`OutdoorPlacementController.cs`):** Grid-snapped placement with configurable range modes, `ProtectedZone` / overlap validation, `PlacementGridOverlay` rendering, and valid/invalid ghost preview tinting.
- **Transactional Interior Build Mode (`InteriorBuildController.*.cs`):** Split across focused partial classes (`Session`, `Placement`, `Input`) supporting room-scoped floor/wall painting, 4-way furniture rotation (`0°` / `90°` / `180°` / `270°`), tile variations, Cinemachine free-pan camera control, and full session snapshot/revert with net-delta inventory reconciliation on confirm or cancel.

### 4. UI Window Stack & Input Coordination (`UI/`)
- **LIFO Window Stack (`UIWindowStack.cs` & `EscapeInputBlocker.cs`):** Centralizes `IUIWindow` modals so pressing `Escape` closes only the topmost window, consumes Escape for the current frame to prevent conflicting `Update()` handlers, and restores `Time.timeScale` when the stack empties.
- **Modular UI & Input Systems:** Multi-tab `JournalManager`, staged Apply/Default `SettingsMenuManager` (V-Sync, FPS cap, confirmation modal), event-driven `InventoryManager` (hotbar + backpack), and runtime key-rebinding via `ControlsManager`.

### 5. Runtime TR/EN Localization (`Localization/`)
- **`LocalizationManager.cs` & `LocalizedText.cs`:** Auto-bootstrapped singleton loading `tr.json` and `en.json` dictionaries with English fallback, static-to-key mapping for scene/prefab labels, and reactive `OnLanguageChanged` updates at runtime.

### 6. World Simulation & Interaction Contracts (`World/`)
- Decoupled simulation managers (`TimeManager`, `WeatherManager`, `CropManager`, `WorldStorageChest`) backed by clean interfaces (`IInteractable`, `IStorageContainer`, `IBreakGuard`).

---

## Note on Excluded Assets

This repository is a **C# source-code showcase only**. Art sprites, audio clips, fonts, `.unity` scenes, prefabs, and third-party packages used during prototyping are intentionally excluded due to licensing and repository scope. You can experience the full playable build in the browser at **[https://codexiii.itch.io/prototype](https://codexiii.itch.io/prototype)**.

using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Tilemaps;

public partial class InteriorBuildController
{
    private float lastToolbarScrollTime = -10f;
    private int lastToolbarScrollFrame = -1;
    private const float TOOLBAR_SCROLL_COOLDOWN = 0.06f;
    private float lastCycleVariationTime = -10f;
    private int lastCycleVariationFrame = -1;
    private const float CYCLE_VARIATION_COOLDOWN = 0.12f;
    private Vector3Int? lastPaintedCell = null;
    private int lastPlaceFrame = -1;

    private void OnBuildModeAction(InputAction.CallbackContext context)
    {
        if (!IsBuildModeActive)
        {
            if (isPlayerInsideRoom && (currentRoom != null || ActiveFloorsTilemap != null))
            {
                EnterBuildMode();
            }
        }
        else
        {
            RequestExitBuildMode();
        }
    }

    private void EnsureBuildCameraTarget()
    {
        if (buildCameraTarget == null)
        {
            GameObject targetObj = GameObject.Find("[BuildCameraTarget]");
            if (targetObj == null)
            {
                targetObj = new GameObject("[BuildCameraTarget]");
            }
            buildCameraTarget = targetObj.transform;
        }
    }

    private void SetupBuildCamera()
    {
        EnsureBuildCameraTarget();
        if (buildCameraTarget == null) return;

        Collider2D boundsCol = ActiveRoomBounds;
        Vector3 roomCenter;
        if (boundsCol != null)
        {
            roomCenter = boundsCol.bounds.center;
        }
        else if (playerTransform != null)
        {
            roomCenter = playerTransform.position;
        }
        else
        {
            roomCenter = Vector3.zero;
        }
        roomCenter.z = 0f;
        buildCameraTarget.position = roomCenter;

        activeVirtualCamera = ResolveActiveVirtualCamera();
        if (activeVirtualCamera != null)
        {
            originalCameraFollow = activeVirtualCamera.Follow;
            originalCameraLookAt = activeVirtualCamera.LookAt;

            activeVirtualCamera.Follow = buildCameraTarget;
            activeVirtualCamera.LookAt = buildCameraTarget;
        }
    }

    private void RestoreCamera()
    {
        if (activeVirtualCamera != null)
        {
            Transform returnTarget = originalCameraFollow != null ? originalCameraFollow : playerTransform;
            activeVirtualCamera.Follow = returnTarget;
            activeVirtualCamera.LookAt = originalCameraLookAt != null ? originalCameraLookAt : returnTarget;
        }

        activeVirtualCamera = null;
        originalCameraFollow = null;
        originalCameraLookAt = null;
    }

    private CinemachineCamera ResolveActiveVirtualCamera()
    {
        if (currentRoom != null)
        {
            var roomCam = currentRoom.GetComponentInChildren<CinemachineCamera>(false);
            if (roomCam != null && roomCam.isActiveAndEnabled)
                return roomCam;
        }

        CinemachineBrain brain = CinemachineBrain.GetActiveBrain(0);
        if (brain == null) brain = FindAnyObjectByType<CinemachineBrain>();
        if (brain != null && brain.ActiveVirtualCamera is CinemachineCamera liveCam)
        {
            return liveCam;
        }

        CinemachineCamera[] allCams = FindObjectsByType<CinemachineCamera>(FindObjectsInactive.Exclude);
        CinemachineCamera highestCam = null;
        int highestPriority = int.MinValue;

        foreach (var cam in allCams)
        {
            if (cam == null || !cam.isActiveAndEnabled) continue;
            int p = cam.Priority.Value;
            if (highestCam == null || p > highestPriority)
            {
                highestCam = cam;
                highestPriority = p;
            }
        }

        return highestCam;
    }

    private void HandleCameraPanInput()
    {
        if (buildCameraTarget == null) return;

        Vector3 targetPos = buildCameraTarget.position;
        float dt = Time.unscaledDeltaTime;

        Vector2 moveInput = Vector2.zero;
        if (inputActions != null && inputActions.Player.Move.enabled)
        {
            moveInput = inputActions.Player.Move.ReadValue<Vector2>();
        }
        if (moveInput.sqrMagnitude < 0.001f && Keyboard.current != null)
        {
            if (Keyboard.current.wKey.isPressed || Keyboard.current.upArrowKey.isPressed) moveInput.y += 1f;
            if (Keyboard.current.sKey.isPressed || Keyboard.current.downArrowKey.isPressed) moveInput.y -= 1f;
            if (Keyboard.current.aKey.isPressed || Keyboard.current.leftArrowKey.isPressed) moveInput.x -= 1f;
            if (Keyboard.current.dKey.isPressed || Keyboard.current.rightArrowKey.isPressed) moveInput.x += 1f;
        }

        if (moveInput.sqrMagnitude > 0.001f)
        {
            targetPos += new Vector3(moveInput.x, moveInput.y, 0f).normalized * (cameraPanSpeed * dt);
        }

        if (Mouse.current != null && Mouse.current.middleButton.isPressed)
        {
            Vector2 mouseDelta = Mouse.current.delta.ReadValue();
            if (mouseDelta.sqrMagnitude > 0.001f)
            {
                float unitsPerPixel = 0.015f;
                if (mainCamera != null && mainCamera.orthographic)
                {
                    unitsPerPixel = (mainCamera.orthographicSize * 2f) / Mathf.Max(1, Screen.height);
                }
                targetPos += new Vector3(-mouseDelta.x * unitsPerPixel, -mouseDelta.y * unitsPerPixel, 0f);
            }
        }

        Collider2D boundsCol = ActiveRoomBounds;
        if (boundsCol != null)
        {
            Bounds b = boundsCol.bounds;
            targetPos.x = Mathf.Clamp(targetPos.x, b.min.x, b.max.x);
            targetPos.y = Mathf.Clamp(targetPos.y, b.min.y, b.max.y);
        }

        targetPos.z = 0f;
        buildCameraTarget.position = targetPos;
    }

    /// <summary>
    /// Places or paints the dragged toolbar item at the given screen position.
    /// </summary>
    public void PlaceOrPaintAtScreenPosition(ItemData item, Vector2 screenPos)
    {
        if (!IsBuildModeActive || item == null) return;
        if (GetRemainingItemCount(item) <= 0) return;
        if (mainCamera == null) mainCamera = Camera.main;
        if (mainCamera == null) return;

        SetActiveItem(item);
        miniToolbarUI?.SelectItem(item);

        Vector3 mouseWorldPos = GetMouseWorldPosition(screenPos);

        if (item.itemType == ItemType.Flooring || item.itemType == ItemType.Wallpaper)
        {
            Tilemap targetTilemap = GetCurrentTargetTilemap();
            if (targetTilemap == null) return;

            Vector3Int cellPos = targetTilemap.WorldToCell(mouseWorldPos);
            PaintTileAt(targetTilemap, cellPos);
        }
        else if (item.itemType == ItemType.Decoration || item.itemType == ItemType.Functional)
        {
            Tilemap floorsMap = ActiveFloorsTilemap;
            if (floorsMap == null) return;

            Vector3Int baseCell = floorsMap.WorldToCell(mouseWorldPos);
            TryPlaceObject(baseCell);
        }
    }

    private Vector3Int? lastErasedCell;

    private void HandleBuildModeInput()
    {
        // Close only the confirmation modal on ESC before allowing build mode exit.
        if (ConfirmationModal.Instance != null && ConfirmationModal.Instance.IsOpen)
        {
            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                EscapeInputBlocker.ConsumeEscapeThisFrame();
                ConfirmationModal.Instance.Close();
            }
            return;
        }

        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            EscapeInputBlocker.ConsumeEscapeThisFrame();
            RequestExitBuildMode();
            return;
        }

        // Guard R-key rotation/variation cycling with a 0.12s debounce to prevent double triggers.
        if (Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame)
        {
            if (Time.frameCount != lastCycleVariationFrame &&
                (Time.unscaledTime - lastCycleVariationTime) >= CYCLE_VARIATION_COOLDOWN)
            {
                lastCycleVariationFrame = Time.frameCount;
                lastCycleVariationTime = Time.unscaledTime;
                CycleVariation();
            }
        }

        HandleToolbarNavigationInput();

        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
        {
            lastErasedCell = null;
            lastPaintedCell = null;
            return;
        }

        if (Mouse.current == null) return;
        if (mainCamera == null) mainCamera = Camera.main;
        if (mainCamera == null) return;

        Vector2 mouseScreenPos = Mouse.current.position.ReadValue();
        Vector3 mouseWorldPos = GetMouseWorldPosition(mouseScreenPos);

        // Right-click hold reverts furniture first, then floor/wall tiles.
        if (!Mouse.current.rightButton.isPressed)
        {
            lastErasedCell = null;
        }
        else
        {
            Tilemap floorsMap = ActiveFloorsTilemap;
            Tilemap wallsMap = ActiveWallsTilemap;
            Tilemap targetMap = (activeSelectedItem != null && activeSelectedItem.itemType == ItemType.Wallpaper) ? wallsMap : floorsMap;
            if (targetMap == null) targetMap = floorsMap != null ? floorsMap : wallsMap;

            if (targetMap != null)
            {
                Vector3Int cellPos = targetMap.WorldToCell(mouseWorldPos);
                if (!lastErasedCell.HasValue || lastErasedCell.Value != cellPos)
                {
                    lastErasedCell = cellPos;
                    bool revertedObject = TryRevertPlacedObject(cellPos);
                    if (!revertedObject)
                    {
                        TryRevertTileAt(cellPos);
                    }
                }
            }
        }

        if (!Mouse.current.leftButton.isPressed)
        {
            lastPaintedCell = null;
        }

        if (activeSelectedItem == null) return;

        if (activeSelectedItem.itemType == ItemType.Flooring || activeSelectedItem.itemType == ItemType.Wallpaper)
        {
            Tilemap targetTilemap = GetCurrentTargetTilemap();
            if (targetTilemap == null) return;

            Vector3Int cellPos = targetTilemap.WorldToCell(mouseWorldPos);

            if (Mouse.current.leftButton.isPressed &&
                (!lastPaintedCell.HasValue || lastPaintedCell.Value != cellPos))
            {
                lastPaintedCell = cellPos;
                PaintTileAt(targetTilemap, cellPos);
            }
        }
        else if (activeSelectedItem.itemType == ItemType.Decoration || activeSelectedItem.itemType == ItemType.Functional)
        {
            Tilemap targetMap = (activeSelectedItem.PlacementSurface == PlacementSurface.WallOnly && ActiveWallsTilemap != null)
                ? ActiveWallsTilemap
                : ActiveFloorsTilemap;
            if (targetMap == null) return;

            Vector3Int baseCell = targetMap.WorldToCell(mouseWorldPos);

            if (Mouse.current.leftButton.wasPressedThisFrame && lastPlaceFrame != Time.frameCount)
            {
                lastPlaceFrame = Time.frameCount;
                TryPlaceObject(baseCell);
            }
        }
    }

    private void CycleVariation()
    {
        if (activeSelectedItem == null) return;

        if (activeSelectedItem.itemType == ItemType.Flooring || activeSelectedItem.itemType == ItemType.Wallpaper)
        {
            if (activeSelectedItem.VariationCount <= 1) return;
            currentVariationIndex = (currentVariationIndex + 1) % activeSelectedItem.VariationCount;
        }
        else if (activeSelectedItem.itemType == ItemType.Decoration || activeSelectedItem.itemType == ItemType.Functional)
        {
            currentRotationIndex = (currentRotationIndex + 1) % 4;
        }
        else
        {
            return;
        }

        if (AudioManager.Instance != null && revertTileSFX != null)
        {
            AudioManager.Instance.PlaySFX(revertTileSFX, 0.5f, 0.1f);
        }

        UpdatePromptHUD();
        UpdateCursorHighlight();
    }

    private void HandleToolbarNavigationInput()
    {
        if (miniToolbarUI == null) return;

        // Single-step scroll guard: advance at most one slot per cooldown regardless of scroll delta magnitude.
        if (Mouse.current != null)
        {
            float scrollY = Mouse.current.scroll.ReadValue().y;
            if (Mathf.Abs(scrollY) > 0.01f &&
                Time.frameCount != lastToolbarScrollFrame &&
                (Time.unscaledTime - lastToolbarScrollTime) >= TOOLBAR_SCROLL_COOLDOWN)
            {
                lastToolbarScrollFrame = Time.frameCount;
                lastToolbarScrollTime = Time.unscaledTime;
                if (scrollY > 0f)
                {
                    miniToolbarUI.SelectPreviousSlot();
                }
                else
                {
                    miniToolbarUI.SelectNextSlot();
                }
            }
        }

        if (Keyboard.current != null)
        {
            if (Keyboard.current.digit1Key.wasPressedThisFrame || Keyboard.current.numpad1Key.wasPressedThisFrame)
            {
                miniToolbarUI.SelectSlot(0);
            }
            else if (Keyboard.current.digit2Key.wasPressedThisFrame || Keyboard.current.numpad2Key.wasPressedThisFrame)
            {
                miniToolbarUI.SelectSlot(1);
            }
            else if (Keyboard.current.digit3Key.wasPressedThisFrame || Keyboard.current.numpad3Key.wasPressedThisFrame)
            {
                miniToolbarUI.SelectSlot(2);
            }
            else if (Keyboard.current.digit4Key.wasPressedThisFrame || Keyboard.current.numpad4Key.wasPressedThisFrame)
            {
                miniToolbarUI.SelectSlot(3);
            }
            else if (Keyboard.current.digit5Key.wasPressedThisFrame || Keyboard.current.numpad5Key.wasPressedThisFrame)
            {
                miniToolbarUI.SelectSlot(4);
            }
            else if (Keyboard.current.qKey.wasPressedThisFrame)
            {
                miniToolbarUI.SelectPreviousSlot();
            }
            else if (Keyboard.current.eKey.wasPressedThisFrame)
            {
                miniToolbarUI.SelectNextSlot();
            }
        }
    }
}

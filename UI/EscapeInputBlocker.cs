using UnityEngine;

/// <summary>
/// Centralizes Escape/Pause input priority and per-frame consumption so closing a modal or menu does not immediately open Pause.
/// </summary>
public static class EscapeInputBlocker
{
    private static int lastEscapeConsumedFrame = -100;

    /// <summary>
    /// Marks Escape as consumed for the current and next frame to prevent double-handling.
    /// </summary>
    public static void ConsumeEscapeThisFrame()
    {
        lastEscapeConsumedFrame = Time.frameCount;
    }

    /// <summary>
    /// Returns true if Escape was consumed in the current or previous frame.
    /// </summary>
    public static bool WasEscapeConsumedThisFrame()
    {
        return Time.frameCount <= lastEscapeConsumedFrame + 1;
    }

    /// <summary>
    /// Returns true if no modal, menu, or Build Mode is blocking the Pause menu.
    /// </summary>
    public static bool CanOpenPauseMenu()
    {
        if (WasEscapeConsumedThisFrame())
            return false;

        if (InteriorBuildController.Instance != null && InteriorBuildController.Instance.IsBuildModeActive)
            return false;

        if (UIWindowStack.HasAnyOpenWindow())
            return false;

        if (ConfirmationModal.Instance != null && ConfirmationModal.Instance.IsOpen)
            return false;

        if (ShopUI.Instance != null && ShopUI.Instance.IsOpen)
            return false;

        if (JournalManager.Instance != null && JournalManager.Instance.IsOpen)
            return false;

        if (InventoryUI.Instance != null && InventoryUI.Instance.IsMenuOpen)
            return false;

        return true;
    }
}

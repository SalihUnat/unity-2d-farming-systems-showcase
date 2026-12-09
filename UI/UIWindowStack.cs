using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Common contract for all stackable UI windows and modals.
/// </summary>
public interface IUIWindow
{
    bool IsOpen { get; }
    void Close();
}

/// <summary>
/// Centralizes open UI windows in a LIFO stack so pressing Escape closes only the topmost window without conflicting Update handlers.
/// </summary>
public static class UIWindowStack
{
    private static readonly List<IUIWindow> windowStack = new List<IUIWindow>();

    /// <summary>
    /// Registers an opened window at the top of the stack.
    /// </summary>
    public static void Push(IUIWindow window)
    {
        if (window == null) return;
        // Move to top if already present to preserve LIFO ordering
        windowStack.Remove(window);
        windowStack.Add(window);
    }

    /// <summary>
    /// Removes a closed window from the stack.
    /// </summary>
    public static void Pop(IUIWindow window)
    {
        if (window == null) return;
        windowStack.Remove(window);
    }

    /// <summary>
    /// Returns true if at least one tracked window is currently open.
    /// </summary>
    public static bool HasAnyOpenWindow()
    {
        CleanStack();
        return windowStack.Count > 0;
    }

    /// <summary>
    /// Closes the topmost open window and consumes the Escape key for this frame if one was closed.
    /// </summary>
    public static bool TryCloseTopWindow()
    {
        CleanStack();

        for (int i = windowStack.Count - 1; i >= 0; i--)
        {
            IUIWindow top = windowStack[i];
            windowStack.RemoveAt(i);

            if (top != null && top.IsOpen)
            {
                EscapeInputBlocker.ConsumeEscapeThisFrame();
                top.Close();
                CleanStack();
                if (windowStack.Count == 0 && Time.timeScale <= 0.001f)
                {
                    Time.timeScale = 1f;
                }
                return true;
            }
        }

        return false;
    }

    private static void CleanStack()
    {
        for (int i = windowStack.Count - 1; i >= 0; i--)
        {
            if (windowStack[i] == null || !windowStack[i].IsOpen)
            {
                windowStack.RemoveAt(i);
            }
        }
    }
}

/// <summary>
/// Contract for world objects that the player can interact with via the Interact key.
/// </summary>
public interface IInteractable
{
    /// <summary>
    /// Whether interaction is currently permitted (e.g., returns false while Build Mode is active).
    /// </summary>
    bool CanInteract { get; }

    /// <summary>
    /// Localized prompt text displayed to the player when in range.
    /// </summary>
    string GetInteractionPrompt();

    /// <summary>
    /// Invoked when the player presses the Interact key while in range.
    /// </summary>
    void OnInteract();
}

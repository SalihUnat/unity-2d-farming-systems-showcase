/// <summary>
/// Implemented by placed objects (such as chests or processing machines) that prevent breaking while containing items.
/// </summary>
public interface IBreakGuard
{
    bool CanBeBroken(out string warningLocalizationKey);
}

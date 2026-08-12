using Avalonia;
using Avalonia.Themes.Fluent;

namespace Notifier;

/// <summary>
/// Minimal Avalonia <see cref="Application"/> backing the notification UI.
/// </summary>
/// <remarks>
/// Notifier is a library, not an app: the host process (the macOS LaunchAgent that replaces
/// NotifyTray) owns its own lifetime. So this deliberately has no
/// <c>IClassicDesktopStyleApplicationLifetime</c> and no main window -- it exists only to give
/// Avalonia a styling root. Without a theme, stock controls render with no default brushes.
/// </remarks>
internal sealed class NotifierApp : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
    }
}

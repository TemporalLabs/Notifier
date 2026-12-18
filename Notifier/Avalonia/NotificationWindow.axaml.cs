using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Notifier;

/// <summary>
/// Avalonia notification toast. Visual twin of the WPF <c>NotificationWindow</c>.
/// </summary>
public partial class NotificationWindow : Window
{
    private readonly int _timeOut;
    private bool _isClosing;

    // Resolved explicitly from the XAML name scope rather than relying on generated x:Name
    // fields. Avalonia's name generator does not emit them for this project, and a
    // hand-written InitializeComponent silently shadows the generated one -- which produced a
    // NullReferenceException in the constructor. FindControl is deterministic.
    private readonly TextBlock _titleText;
    private readonly TextBlock _messageText;
    private readonly Border _leftSection;
    private readonly DockPanel _footer;
    private readonly Image _iconImage;

    /// <summary>Slide-in duration, matching the WPF implementation.</summary>
    private static readonly TimeSpan SlideDuration = TimeSpan.FromMilliseconds(400);

    /// <summary>Fade duration, matching the WPF implementation.</summary>
    private static readonly TimeSpan FadeDuration = TimeSpan.FromMilliseconds(300);

    private const int FrameIntervalMs = 15;

    /// <summary>Gap from the working-area edges, in device-independent pixels.</summary>
    private const double EdgeMargin = 12;

    /// <summary>Parameterless constructor required by the Avalonia XAML compiler.</summary>
    public NotificationWindow() : this(NotificationType.Info, string.Empty, string.Empty, 0)
    {
    }

    /// <summary>
    /// Builds the notification. Does <b>not</b> display it -- call <see cref="Present"/>.
    /// </summary>
    /// <param name="timeOut">Milliseconds before auto-dismiss. <b>0 means never.</b></param>
    public NotificationWindow(NotificationType type, string title, string message, int timeOut = 0)
    {
        AvaloniaXamlLoader.Load(this);

        _titleText = Require<TextBlock>("TitleText");
        _messageText = Require<TextBlock>("MessageText");
        _leftSection = Require<Border>("LeftSection");
        _footer = Require<DockPanel>("Footer");
        _iconImage = Require<Image>("IconImage");

        _timeOut = timeOut;

        _titleText.Text = title;
        _messageText.Text = message;

        // Colour + icon per type, same mapping as the WPF implementation.
        (Color accent, string icon) = type switch
        {
            NotificationType.MessageSent => (Color.FromRgb(66, 133, 244), "sent.png"),   // blue
            NotificationType.Approved => (Color.FromRgb(52, 168, 83), "accept.png"),     // green
            NotificationType.Rejected => (Color.FromRgb(234, 67, 53), "reject.png"),     // red
            NotificationType.Info => (Color.FromRgb(251, 188, 4), "info.png"),           // yellow
            NotificationType.Revoked => (Color.FromRgb(245, 124, 0), "reject.png"),      // orange (distinct from red Rejected)
            _ => (Color.FromRgb(66, 133, 244), "info.png"),
        };

        _leftSection.Background = new SolidColorBrush(accent);
        _footer.Background = new SolidColorBrush(Darken(accent));

        Bitmap? bitmap = LoadIcon(icon);
        if (bitmap != null)
        {
            _iconImage.Source = bitmap;
        }
    }

    /// <summary>Resolves a named control, failing loudly if the XAML and code-behind disagree.</summary>
    private T Require<T>(string name) where T : Control =>
        this.FindControl<T>(name)
        ?? throw new InvalidOperationException(
            $"NotificationWindow.axaml has no {typeof(T).Name} named '{name}'.");

    /// <summary>
    /// Shows the toast bottom-right of the working area and animates it in.
    /// </summary>
    /// <remarks>
    /// Separate from the constructor on purpose: with a single shared UI thread, a window that
    /// shows itself while still being constructed is a race waiting to happen.
    /// </remarks>
    public void Present()
    {
        // Start invisible so repositioning after Show() does not flash in the wrong place.
        // The window must be shown before Screens is populated, hence this order.
        Opacity = 0;
        Show();

        try
        {
            PixelRect work = GetWorkingArea();
            double scale = RenderScaling <= 0 ? 1.0 : RenderScaling;

            // Position is in physical pixels; Width/Height are device-independent.
            int w = (int)(Width * scale);
            int h = (int)(Height * scale);
            int margin = (int)(EdgeMargin * scale);

            int x = work.X + work.Width - w - margin;
            int restY = work.Y + work.Height - h - margin;
            int startY = work.Y + work.Height;   // just off the bottom edge

            Position = new PixelPoint(x, startY);
            _ = AnimateInAsync(startY, restY);
        }
        catch (Exception ex)
        {
            // Never let a positioning problem swallow the notification: show it wherever it is.
            Console.Error.WriteLine($"[Notifier] Positioning failed, showing unpositioned: {ex.Message}");
            Opacity = 1;
        }

        if (_timeOut > 0)
        {
            _ = AutoCloseAsync(_timeOut);
        }
    }

    /// <summary>
    /// Working area of the screen the toast should appear on.
    /// </summary>
    /// <remarks>
    /// Rule chosen deliberately rather than inherited: use the primary screen, because a
    /// notification from a background service has no owning window to be "near". Falls back to
    /// the first enumerated screen, then to a nominal desktop if the backend reports none.
    /// </remarks>
    private PixelRect GetWorkingArea()
    {
        Screen? screen = Screens?.Primary ?? Screens?.All?.FirstOrDefault();
        return screen?.WorkingArea ?? new PixelRect(0, 0, 1920, 1080);
    }

    /// <summary>
    /// Slides up from the bottom edge while fading in.
    /// </summary>
    /// <remarks>
    /// Hand-rolled rather than declarative: Avalonia has no direct equivalent of WPF's
    /// <c>BeginAnimation(TopProperty, ...)</c> for a window's screen position, and driving it
    /// here keeps the easing identical to the WPF version.
    /// </remarks>
    private async Task AnimateInAsync(int startY, int restY)
    {
        int frames = Math.Max(1, (int)(SlideDuration.TotalMilliseconds / FrameIntervalMs));

        for (int i = 1; i <= frames; i++)
        {
            if (_isClosing)
            {
                return;
            }

            double t = (double)i / frames;

            // Quartic ease-out, matching WPF's QuarticEase { EaseOut }.
            double eased = 1 - Math.Pow(1 - t, 4);

            Position = new PixelPoint(Position.X, (int)(startY + ((restY - startY) * eased)));
            Opacity = Math.Min(1.0, t * (SlideDuration.TotalMilliseconds / FadeDuration.TotalMilliseconds));

            await Task.Delay(FrameIntervalMs).ConfigureAwait(true);
        }

        Position = new PixelPoint(Position.X, restY);
        Opacity = 1;
    }

    private async Task AutoCloseAsync(int delayMs)
    {
        await Task.Delay(delayMs).ConfigureAwait(true);
        await CloseWithAnimationAsync().ConfigureAwait(true);
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => _ = CloseWithAnimationAsync();

    /// <summary>Fades out, then closes. Safe to call more than once.</summary>
    private async Task CloseWithAnimationAsync()
    {
        if (_isClosing)
        {
            return;
        }

        _isClosing = true;

        try
        {
            int frames = Math.Max(1, (int)(FadeDuration.TotalMilliseconds / FrameIntervalMs));
            for (int i = frames - 1; i >= 0; i--)
            {
                Opacity = (double)i / frames;
                await Task.Delay(FrameIntervalMs).ConfigureAwait(true);
            }
        }
        catch
        {
            // Fall through to Close() regardless -- a stuck fade must not leave a ghost window.
        }

        Close();
    }

    /// <summary>Loads a bundled PNG through Avalonia's resource scheme.</summary>
    /// <remarks><c>avares://</c> replaces WPF's <c>pack://application:,,,/</c>.</remarks>
    private static Bitmap? LoadIcon(string fileName)
    {
        try
        {
            var uri = new Uri($"avares://Notifier/Assets/{fileName}");
            return new Bitmap(AssetLoader.Open(uri));
        }
        catch (Exception ex)
        {
            // A missing icon should degrade to a blank panel, not kill the notification.
            Console.Error.WriteLine($"[Notifier] Icon '{fileName}' failed to load: {ex.Message}");
            return null;
        }
    }

    private static Color Darken(Color color, double factor = 0.8) =>
        Color.FromRgb((byte)(color.R * factor), (byte)(color.G * factor), (byte)(color.B * factor));
}

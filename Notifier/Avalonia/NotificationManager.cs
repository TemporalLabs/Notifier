using Avalonia;
using Avalonia.Threading;

namespace Notifier;

/// <summary>
/// Avalonia implementation of the notification entry point, for macOS and Linux.
/// </summary>
/// <remarks>
/// <para>
/// The public shape is identical to the WPF implementation on <c>net8.0-windows</c>:
/// <c>Show(NotificationType, string, string, int)</c>. Callers cannot tell them apart.
/// </para>
/// <para>
/// <b>One UI thread, not one per notification.</b> The WPF version starts a dedicated STA
/// thread with its own dispatcher for every notification, and marks it
/// <c>IsBackground = false</c> so the thread keeps the process alive. Since the common case is
/// <c>timeOut: 0</c> ("stay until dismissed"), a burst of notifications means a burst of
/// non-background threads that never exit. Here a single background UI thread is started
/// lazily and every notification is queued onto it.
/// </para>
/// <para>
/// <b>Consequence worth knowing:</b> because that thread is a background thread, it will not by
/// itself keep the host process alive. That is correct for the intended host -- a long-lived
/// menu-bar agent -- but a short-lived process must stay alive on its own while a notification
/// is on screen.
/// </para>
/// </remarks>
public static class NotificationManager
{
    private static readonly object Gate = new();
    private static bool _uiThreadStarted;

    /// <summary>Displays a notification. Returns immediately; rendering happens on the UI thread.</summary>
    /// <param name="timeOut">Milliseconds before auto-dismiss. <b>0 means never</b> -- wait for the user.</param>
    public static void Show(NotificationType notificationType, string title, string message, int timeOut)
    {
        EnsureUiThread();

        // Post rather than invoke: callers must not block on the UI thread.
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                var window = new NotificationWindow(notificationType, title, message, timeOut);

                // Construction and presentation are separate on purpose. The WPF version calls
                // Show() from the constructor AND again from the caller; harmless there, but on
                // a shared, queued UI thread a window that shows itself mid-construction is not.
                window.Present();
            }
            catch (Exception ex)
            {
                // A failed notification must never take down the host.
                Console.Error.WriteLine($"[Notifier] Failed to show notification: {ex.Message}");
            }
        });
    }

    /// <summary>
    /// Makes sure there is a live Avalonia dispatcher to post to.
    /// </summary>
    /// <remarks>
    /// <para>
    /// If the host has already initialised Avalonia, its dispatcher is used and no thread is
    /// started. That is the arrangement macOS <b>requires</b>.
    /// </para>
    /// <para>
    /// <b>Why macOS is different.</b> Avalonia's macOS backend is AppKit, and AppKit requires
    /// NSApplication and every NSWindow to live on the process <i>main</i> thread. A library
    /// cannot conjure that: by the time Notifier is called, the main thread belongs to the host.
    /// So on macOS the host must initialise Avalonia on its main thread and run the loop there,
    /// and Notifier simply posts onto it. Windows has no such rule -- Win32 is happy with a UI
    /// thread that owns its own message pump -- which is why the self-bootstrap path below works
    /// there and is kept.
    /// </para>
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// Thrown on macOS when the host has not initialised Avalonia first. Failing loudly here is
    /// far better than a hang or an AppKit crash deep inside the first window.
    /// </exception>
    private static void EnsureUiThread()
    {
        lock (Gate)
        {
            if (_uiThreadStarted)
            {
                return;
            }

            // Host already runs Avalonia: adopt its dispatcher.
            if (Application.Current != null)
            {
                _uiThreadStarted = true;
                return;
            }

            if (OperatingSystem.IsMacOS())
            {
                throw new InvalidOperationException(
                    "On macOS the UI must run on the process main thread (AppKit requirement), so " +
                    "Notifier cannot start one itself. Initialise Avalonia in the host on the main " +
                    "thread before calling Show() -- e.g. AppBuilder.Configure<YourApp>()" +
                    ".UsePlatformDetect().SetupWithoutStarting(), then Dispatcher.UIThread.MainLoop(token) " +
                    "on the main thread. The host is also responsible for supplying a theme " +
                    "(e.g. FluentTheme), since Notifier renders into the host's styling root.");
            }

            using var ready = new ManualResetEventSlim(false);
            Exception? startupFailure = null;

            var thread = new Thread(() =>
            {
                try
                {
                    // SetupWithoutStarting must run on the thread that becomes the UI thread,
                    // and we drive the loop ourselves because this is a library with no
                    // application lifetime of its own.
                    AppBuilder.Configure<NotifierApp>()
                        .UsePlatformDetect()
                        .SetupWithoutStarting();
                }
                catch (Exception ex)
                {
                    startupFailure = ex;
                    return;
                }
                finally
                {
                    ready.Set();
                }

                // Runs until the process exits. CancellationToken.None is deliberate: the
                // notification surface should outlive any individual notification.
                Dispatcher.UIThread.MainLoop(CancellationToken.None);
            })
            {
                IsBackground = true,
                Name = "Notifier UI",
            };

            thread.Start();

            if (!ready.Wait(TimeSpan.FromSeconds(15)))
            {
                throw new TimeoutException("Avalonia UI thread did not start within 15 seconds.");
            }

            if (startupFailure != null)
            {
                throw new InvalidOperationException(
                    $"Avalonia failed to initialise: {startupFailure.Message}", startupFailure);
            }

            _uiThreadStarted = true;
        }
    }
}

using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Notifier;

namespace Notifier.Probe;

/// <summary>
/// Console harness for the Avalonia build of Notifier. Shows real toasts so a human can look at
/// them, and asserts the parts that can be checked without eyes.
/// </summary>
/// <remarks>
/// Visual fidelity is the one thing automation cannot confirm, so this is designed to be watched,
/// not just exit-coded. Run it on Windows and on macOS and compare.
/// </remarks>
internal static class Program
{
    private static int _failures;

    private static int Main(string[] args)
    {
        if (args.Any(a => a is "--help" or "-h" or "/?"))
        {
            Usage();
            return 0;
        }

        Header();

        // --self-bootstrap lets Notifier start its own UI thread. That works on Windows and is
        // rejected outright on macOS, so it exists to demonstrate the platform difference.
        bool selfBootstrap = args.Contains("--self-bootstrap");

        if (selfBootstrap)
        {
            Console.WriteLine("Mode: --self-bootstrap (Notifier starts its own UI thread)");
            Console.WriteLine(OperatingSystem.IsMacOS()
                ? "  Expect this to FAIL on macOS - that is the point of the mode.\n"
                : "  Supported on Windows.\n");

            RunScenarios(args).GetAwaiter().GetResult();
            return Finish();
        }

        // Default: the HOST owns the main thread and the theme. This is the only arrangement
        // that works on macOS, and it works on Windows too, so it is the documented pattern.
        Console.WriteLine("Mode: host-owned main thread (the macOS-correct pattern)\n");

        AppBuilder.Configure<ProbeApp>().UsePlatformDetect().SetupWithoutStarting();

        using var stop = new CancellationTokenSource();

        // Scenarios run off the main thread and post UI work onto it; the main thread pumps.
        _ = Task.Run(async () =>
        {
            try
            {
                await RunScenarios(args).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Fail("Scenario run", ex.ToString());
            }
            finally
            {
                stop.Cancel();
            }
        });

        Dispatcher.UIThread.MainLoop(stop.Token);
        return Finish();
    }

    private static async Task RunScenarios(string[] args)
    {
        if (args.Contains("--persist"))
        {
            await Persist().ConfigureAwait(false);
            return;
        }

        if (args.Contains("--all"))
        {
            await AllAtOnce().ConfigureAwait(false);
            return;
        }

        await EachType().ConfigureAwait(false);
        await Lifecycle().ConfigureAwait(false);
    }

    /// <summary>Shows every notification type in turn, through the real public API.</summary>
    private static async Task EachType()
    {
        Section("Each notification type (via NotificationManager.Show)");
        Console.WriteLine("  Watch the bottom-right of your screen. Each should slide up, fade in,");
        Console.WriteLine("  show its colour and icon, then fade out after ~2.5s.\n");

        foreach ((NotificationType type, string title, string body) in new[]
        {
            (NotificationType.MessageSent, "Message Sent", "Blue panel, sent.png"),
            (NotificationType.Approved, "Approved", "Green panel, accept.png"),
            (NotificationType.Rejected, "Rejected", "Red panel, reject.png"),
            (NotificationType.Info, "Info", "Yellow panel, info.png"),
        })
        {
            try
            {
                Console.WriteLine($"  -> {type}");
                NotificationManager.Show(type, title, body, 2500);
            }
            catch (Exception ex)
            {
                Fail($"Show({type})", ex.Message);
                return;   // a failure here fails all of them; no point continuing
            }

            await Task.Delay(3000).ConfigureAwait(false);
        }

        Pass("All four types shown without throwing");
    }

    /// <summary>
    /// Constructs a window directly so its <see cref="Window.Closed"/> event can be observed.
    /// This is the only fully automatic check: it proves the XAML loads and the auto-close path
    /// actually fires, rather than merely that no exception escaped.
    /// </summary>
    private static async Task Lifecycle()
    {
        Section("Lifecycle assertion");

        var closed = new TaskCompletionSource<bool>();
        Exception? failure = null;

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            try
            {
                var window = new NotificationWindow(
                    NotificationType.Approved, "Lifecycle", "Closes itself after 1200ms", 1200);
                window.Closed += (_, _) => closed.TrySetResult(true);
                window.Present();
            }
            catch (Exception ex)
            {
                failure = ex;
                closed.TrySetResult(false);
            }
        });

        if (failure != null)
        {
            Fail("Window constructed and XAML loaded", failure.Message);
            return;
        }

        Pass("Window constructed and XAML loaded");

        bool finished = await Task.WhenAny(closed.Task, Task.Delay(15000)).ConfigureAwait(false) == closed.Task;
        Check("Window auto-closed on timeout", finished && closed.Task.Result,
            "the timeOut path did not close the window within 15s");
    }

    /// <summary>
    /// The case that matters most: <c>timeOut: 0</c> means "stay until the user clicks the X".
    /// 13 of NotifyTray's 14 call sites use it, and it is why macOS Notification Center was
    /// rejected as a substitute -- it cannot guarantee a banner stays put.
    /// </summary>
    private static async Task Persist()
    {
        Section("Persistent notification (timeOut: 0) - REQUIRES YOU");
        Console.WriteLine("  This toast must stay on screen until you click the X.");
        Console.WriteLine("  While it is up, please also check:");
        Console.WriteLine("    - does it stay ABOVE other windows?");
        Console.WriteLine("    - on macOS, is it visible over a full-screen app / another Space?");
        Console.WriteLine("    - is it on the screen you expected (multi-monitor)?\n");

        var closed = new TaskCompletionSource<bool>();
        Exception? failure = null;

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            try
            {
                var window = new NotificationWindow(
                    NotificationType.Info, "Click the X", "This should NOT disappear on its own.", 0);
                window.Closed += (_, _) => closed.TrySetResult(true);
                window.Present();
            }
            catch (Exception ex)
            {
                failure = ex;
                closed.TrySetResult(false);
            }
        });

        if (failure != null)
        {
            Fail("Persistent window shown", failure.Message);
            return;
        }

        // If it vanishes on its own, persist-until-dismissed is broken.
        Task survived = Task.Delay(TimeSpan.FromSeconds(8));
        if (await Task.WhenAny(closed.Task, survived).ConfigureAwait(false) == closed.Task)
        {
            Fail("Stayed up without user action", "it closed by itself within 8s");
            return;
        }

        Pass("Still on screen after 8s without user action");
        Console.WriteLine("\n  Waiting for you to click the X (2 minute limit)...");

        bool dismissed = await Task.WhenAny(closed.Task, Task.Delay(TimeSpan.FromMinutes(2)))
            .ConfigureAwait(false) == closed.Task;

        Check("Closed when the X was clicked", dismissed, "no dismissal seen within 2 minutes");
    }

    /// <summary>
    /// Fires all four at once. Every toast is positioned at the same bottom-right spot, so this
    /// shows what happens when several are live together -- which is the normal case given
    /// timeOut: 0. Reported, not asserted: stacking behaviour is a product decision.
    /// </summary>
    private static async Task AllAtOnce()
    {
        Section("Four simultaneous notifications");
        Console.WriteLine("  All four are placed at the same bottom-right position, so expect them");
        Console.WriteLine("  to OVERLAP. Note whether that is acceptable - this implementation has");
        Console.WriteLine("  no stacking/offset logic, and neither does the WPF original.\n");

        foreach (NotificationType type in Enum.GetValues<NotificationType>())
        {
            NotificationManager.Show(type, type.ToString(), "simultaneous", 6000);
        }

        Pass("Four notifications dispatched");
        await Task.Delay(8000).ConfigureAwait(false);
    }

    // ---- reporting --------------------------------------------------------

    private static void Header()
    {
        Console.WriteLine("Notifier Probe (Avalonia build)");
        Console.WriteLine(new string('=', 62));

        string platform =
            OperatingSystem.IsWindows() ? "Windows" :
            OperatingSystem.IsMacOS() ? "macOS" :
            OperatingSystem.IsLinux() ? "Linux" : "Other";

        Row(".NET runtime", RuntimeInformation.FrameworkDescription);
        Row("OS", $"{RuntimeInformation.OSDescription} / {RuntimeInformation.OSArchitecture}");
        Row("Platform", platform);

        // Proves which build is loaded - the whole reason this uses a ProjectReference.
        Row("Notifier assembly", typeof(NotificationManager).Assembly.Location);
        Console.WriteLine();
    }

    private static int Finish()
    {
        Console.WriteLine();
        Console.WriteLine(_failures == 0
            ? "RESULT: all automated checks passed. Visual fidelity still needs your eyes."
            : $"RESULT: {_failures} check(s) failed.");
        return _failures == 0 ? 0 : 1;
    }

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine($"--- {title} " + new string('-', Math.Max(0, 58 - title.Length)));
    }

    private static void Row(string label, object value) => Console.WriteLine($"  {label,-20} : {value}");
    private static void Pass(string label) => Check(label, true, string.Empty);
    private static void Fail(string label, string detail) => Check(label, false, detail);

    private static void Check(string label, bool ok, string whenFalse)
    {
        Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {label}");
        if (!ok)
        {
            _failures++;
            if (!string.IsNullOrWhiteSpace(whenFalse))
            {
                Console.WriteLine($"         -> {whenFalse}");
            }
        }
    }

    private static void Usage() => Console.WriteLine("""
        Notifier Probe - exercises the Avalonia (net8.0) build of Notifier.

        Usage:
          dotnet run --project Notifier.Probe [-- <mode>]

        Modes:
          (default)         Show each of the four types, then assert the window lifecycle.
          --persist         Show one with timeOut:0 and require YOU to dismiss it. This is the
                            case 13 of NotifyTray's 14 call sites use.
          --all             Show all four at once, to see how they overlap.
          --self-bootstrap  Let Notifier start its own UI thread instead of the host owning the
                            main thread. Works on Windows; expected to FAIL on macOS, where
                            AppKit requires the UI on the process main thread.
          --help            This text.

        Exit codes:
          0  automated checks passed     1  one or more failed

        On macOS, run the project directly (NOT the solution) so the WPF target framework is
        never built:
          dotnet run --project Notifier.Probe
        """);
}

/// <summary>
/// Stands in for the real host application. On macOS the host owns the main thread and must
/// supply a theme, because Notifier renders into the host's styling root.
/// </summary>
internal sealed class ProbeApp : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());
}

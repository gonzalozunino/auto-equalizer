using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using AutoEqualizer.Core.Themes;
using AutoEqualizer.SoundDna;
using AutoEqualizer.Themes;
using Wpf.Ui.Appearance;
using Wpf.Ui.Markup;

namespace AutoEqualizer.SoundDna.Tests;

/// <summary>All window tests share one collection: WPF allows one Application per process, so they run one at a time.</summary>
[CollectionDefinition(Name)]
public sealed class WpfCollection : ICollectionFixture<WpfThread>
{
    public const string Name = "WPF";
}

/// <summary>
/// One STA thread with a running Dispatcher and a plain <see cref="Application"/> that has the app's theme. The app's
/// own App class is never created, so nothing it starts (Equalizer APO, Spotify, tray icon) runs here.
/// </summary>
public sealed class WpfThread : IDisposable
{
    private static readonly TimeSpan TestLimit = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan CleanupLimit = TimeSpan.FromSeconds(5);

    private readonly Thread _thread;
    private readonly Dispatcher _dispatcher;
    private readonly List<Exception> _unhandled = []; // UI thread only.
    private bool _stuck;

    public WpfThread()
    {
        var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        _thread = new Thread(() =>
        {
            try
            {
                // The window loads its icon from the entry assembly, which would be the test runner.
                Assembly.SetEntryAssembly(typeof(SoundDnaWindow).Assembly);
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = ApplicationTheme.Dark });
                app.Resources.MergedDictionaries.Add(new ControlsDictionary());
                ThemeManager.SystemIsDark = () => true;
                ThemeManager.Apply(VisualTheme.Graphite, AppearanceMode.Dark, albumTint: false, MotionMode.Full);
                app.DispatcherUnhandledException += (_, e) =>
                {
                    _unhandled.Add(e.Exception);
                    e.Handled = true;
                };
            }
            catch (Exception e)
            {
                ready.SetException(e);
                return;
            }
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true, Name = "WPF tests" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _dispatcher = ready.Task.WaitAsync(TestLimit).GetAwaiter().GetResult();
    }

    /// <summary>Runs a test on the UI thread. Fails on its exceptions, on unhandled ones, and when it takes too long.</summary>
    public async Task Run(Func<Task> test)
    {
        Assert.False(_stuck, "An earlier test left the UI thread blocked.");
        var running = _dispatcher.InvokeAsync(async () =>
        {
            _unhandled.Clear();
            ThemeManager.ResetForTesting();
            ThemeManager.SystemIsDark = () => true;
            ThemeManager.Apply(VisualTheme.Graphite, AppearanceMode.Dark, albumTint: false, MotionMode.Full);
            Exception? failure = null;
            try { await test(); }
            catch (Exception e) { failure = e; }
            Exception[] all = failure is null ? [.. _unhandled] : [failure, .. _unhandled];
            if (all.Length == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(all[0]);
            if (all.Length > 1) throw new AggregateException(all);
        }).Task.Unwrap();

        if (await Task.WhenAny(running, Task.Delay(TestLimit)) != running)
        {
            // Closing the windows ends their ShowDialog, so the next test starts clean.
            _ = _dispatcher.BeginInvoke(DispatcherPriority.Send, () =>
            {
                foreach (var window in Application.Current.Windows.Cast<Window>().ToArray()) window.Close();
            });
            _stuck = await Task.WhenAny(running, Task.Delay(CleanupLimit)) != running;
            throw new TimeoutException($"The test didn't finish in {TestLimit.TotalSeconds} s. UI thread blocked: {_stuck}.",
                running.Exception);
        }
        await running;
    }

    public void Dispose()
    {
        _dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
        Assert.True(_thread.Join(CleanupLimit), "The UI thread didn't stop.");
    }
}

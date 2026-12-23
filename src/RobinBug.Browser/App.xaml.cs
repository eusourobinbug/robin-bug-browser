using System.Windows;
using RobinBug.Browser.Services;
using RobinBug.Core;

namespace RobinBug.Browser;

public partial class App : Application
{
    private AppServices? _svc;
    private TrayService? _tray;
    private MainWindow? _window;
    private Mutex? _single;
    private bool _trayHintShown;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, ex) => { AppServices.Log("UI: " + ex.Exception); ex.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) => AppServices.Log("Fatal: " + ex.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, ex) => { AppServices.Log("Task: " + ex.Exception); ex.SetObserved(); };

        var args = e.Args;
        if (args.Contains("--uninstall"))
        {
            Shutdown(Services.UninstallFlow.Run(args.Contains("--quiet"), ArgValue(args, "--test-root")));
            return;
        }
        var benchIdx = Array.IndexOf(args, "--bench");
        if (benchIdx >= 0)
        {
            var output = benchIdx + 1 < args.Length ? args[benchIdx + 1] : Path.Combine(Environment.CurrentDirectory, "bench-results.md");
            var code = await Bench.BenchRunner.RunAsync(output);
            Shutdown(code);
            return;
        }

        var ytIdx = Array.IndexOf(args, "--yttest");
        if (ytIdx >= 0)
        {
            var dir = ytIdx + 1 < args.Length ? args[ytIdx + 1] : Path.Combine(Environment.CurrentDirectory, "yttest");
            int rc;
            try { rc = await Bench.YouTubeTest.RunAsync(dir); }
            catch (Exception ex) { Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(dir, "yttest-erro.txt"), ex.ToString()); rc = 2; }
            Shutdown(rc);
            return;
        }

        var selfIdx = Array.IndexOf(args, "--selftest");
        if (selfIdx >= 0)
        {
            var dir = selfIdx + 1 < args.Length ? args[selfIdx + 1] : Path.Combine(Environment.CurrentDirectory, "selftest");
            int rc;
            try { rc = await Bench.SelfTest.RunAsync(dir); }
            catch (Exception ex) { File.WriteAllText(Path.Combine(dir, "selftest-erro.txt"), ex.ToString()); rc = 2; }
            Shutdown(rc);
            return;
        }

        _single = new Mutex(true, "RobinBugBrowser.SingleInstance." + Environment.UserName, out var first);
        if (!first)
        {
            MessageBox.Show($"O {BrandInfo.AppName} já está aberto (veja o ícone na bandeja).", BrandInfo.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        _svc = new AppServices(new AppPaths());
        _tray = new TrayService();
        _window = new MainWindow(_svc);

        _tray.OpenRequested += () => Dispatcher.Invoke(ShowWindow);
        _tray.RadarRequested += () => Dispatcher.Invoke(() => { ShowWindow(); _window.ShowRadar(); });
        _tray.RefreshRadarRequested += () => _ = _svc.Radar.RefreshAsync();
        _tray.ExitRequested += () => Dispatcher.Invoke(ExitApp);
        _window.Closed += (_, _) => ExitApp();
        _window.HiddenToTray += () =>
        {
            if (_trayHintShown) return;
            _trayHintShown = true;
            _tray.Notify(BrandInfo.AppName, "Continuo na bandeja com o Radar Gamer ativo. Clique duas vezes no ícone para abrir.");
        };

        _svc.Radar.NewFreeToKeepOffers += offers =>
        {
            if (!_svc.Settings.Current.NotificationsEnabled) return;
            var title = offers.Count == 1 ? "Jogo grátis para ficar!" : $"{offers.Count} jogos grátis para ficar!";
            var first3 = offers.Take(3).Select(o => $"{o.Title} ({o.StoreDisplayName})");
            var text = string.Join(" · ", first3) + (offers.Count > 3 ? $" e mais {offers.Count - 3}" : "") + " — resgate na loja.";
            Dispatcher.BeginInvoke(() => _tray.Notify(title, text, () => { ShowWindow(); _window.ShowRadar(); }));
        };

        _svc.Downloads.Start();
        _svc.Radar.Start(TimeSpan.FromMinutes(_svc.Settings.Current.RadarIntervalMinutes)); // consulta ao abrir + a cada intervalo

        if (args.Contains("--tray"))
        {
            // Começa só na bandeja: Radar ativo, nenhum WebView2/bloqueador iniciado.
            _trayHintShown = true;
        }
        else
        {
            _window.Show();
        }
    }

    private void ShowWindow() => _window?.RestoreFromTray();

    private bool _exiting;
    private async void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        if (_window is not null)
        {
            _window.ExitRequested = true;
            if (_window.IsVisible) _window.Close();
        }
        if (_svc is not null)
        {
            await _svc.Downloads.ShutdownAsync();
            _svc.Dispose();
        }
        _tray?.Dispose();
        _single?.ReleaseMutex();
        Shutdown();
    }

    private static string? ArgValue(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}

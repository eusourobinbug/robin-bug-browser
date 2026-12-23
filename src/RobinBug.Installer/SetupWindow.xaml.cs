using System.Diagnostics;
using System.Windows;
using RobinBug.Browser.Views;
using RobinBug.Core;
using RobinBug.Core.Downloads;
using RobinBug.Core.Setup;

namespace RobinBug.Installer;

public partial class SetupWindow : Window
{
    private bool _installing, _done;
    private string? _exe;

    public SetupWindow()
    {
        InitializeComponent();
        var existing = InstallLayout.InstalledDir();
        DirBox.Text = existing ?? InstallLayout.DefaultInstallDir;
        if (existing is not null)
        {
            InstallBtnText.Text = "Atualizar";
            Subtitle.Text = "Já instalado — atualizar mantém seus ajustes, downloads e logins.";
        }
        WebViewWarn.Visibility = InstallLayout.WebView2Installed() ? Visibility.Collapsed : Visibility.Visible;
        if (YtDlp.FindFfmpeg() is not null)
        {
            FfmpegChk.IsChecked = false;
            FfmpegChk.IsEnabled = false;
            FfmpegChk.Content = "FFmpeg já encontrado neste computador";
        }
        else if (!HasWinget())
        {
            FfmpegChk.IsChecked = false;
            FfmpegChk.IsEnabled = false;
            FfmpegChk.Content = "FFmpeg: winget não encontrado (instale depois para 1080p+ e MP3)";
        }
        CanaisBlock.LinkRequested += OpenUrl;
        if (Payload.Open() is not { } s)
        {
            InstallBtn.IsEnabled = false;
            ShowError("Este instalador foi compilado sem o pacote do navegador. Gere-o com installer\\build-installer.ps1.");
        }
        else s.Dispose();
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Onde instalar o " + BrandInfo.AppName };
        if (dlg.ShowDialog(this) == true)
            DirBox.Text = Path.Combine(dlg.FolderName, BrandInfo.AppName);
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (_done)
        {
            if (LaunchChk.IsChecked == true && _exe is not null) Process.Start(new ProcessStartInfo(_exe) { UseShellExecute = true });
            Close();
            return;
        }
        if (_installing) return;
        ErrorText.Visibility = Visibility.Collapsed;

        var dir = DirBox.Text.Trim();
        try { dir = Path.GetFullPath(dir); }
        catch { ShowError("Pasta inválida."); return; }

        var running = InstallLayout.RunningFrom(dir);
        if (running.Count > 0)
        {
            var r = MessageBox.Show(this, $"O {BrandInfo.AppName} está aberto (talvez só na bandeja, perto do relógio).\n\nFechar o navegador e continuar?",
                Title, MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return;
            foreach (var p in running)
                try { p.Kill(entireProcessTree: true); p.WaitForExit(5000); } catch { }
        }

        var o = new InstallOptions
        {
            InstallDir = dir,
            DesktopShortcut = DesktopChk.IsChecked == true,
            StartMenuShortcut = StartChk.IsChecked == true,
        };
        var ffmpeg = FfmpegChk.IsChecked == true && FfmpegChk.IsEnabled;

        _installing = true;
        OptionsPage.Visibility = Visibility.Collapsed;
        ProgressPage.Visibility = Visibility.Visible;
        InstallBtn.IsEnabled = false;
        CancelBtn.IsEnabled = false;
        var progress = new Progress<(double f, string t)>(p => { Bar.Value = p.f; StatusText.Text = p.t; });

        try
        {
            await Task.Run(() =>
            {
                using var payload = Payload.Open()!;
                InstallLayout.Install(payload, o, progress);
            });
            _exe = Path.Combine(dir, InstallLayout.ExeName);

            string ffmpegNote = "";
            if (ffmpeg)
            {
                StatusTitle.Text = "Instalando o FFmpeg…";
                StatusText.Text = "winget install Gyan.FFmpeg (pode levar alguns minutos)";
                Bar.IsIndeterminate = true;
                var ok = await Task.Run(InstallFfmpeg);
                Bar.IsIndeterminate = false;
                Bar.Value = 1;
                ffmpegNote = ok ? "\n• FFmpeg instalado (vídeos em alta qualidade e MP3)." : "\n• Não deu para instalar o FFmpeg agora — os downloads funcionam, mas limitados a vídeos com áudio junto. Depois: winget install Gyan.FFmpeg";
            }

            _done = true;
            StatusTitle.Text = "Pronto! " + BrandInfo.AppName + " instalado.";
            StatusText.Text = dir;
            DoneText.Text = "• Pasta: " + dir +
                            (o.DesktopShortcut ? "\n• Atalho criado na Área de Trabalho." : "") +
                            (o.StartMenuShortcut ? "\n• Atalho criado no menu Iniciar." : "") +
                            "\n• Para desinstalar: Configurações → Aplicativos → Aplicativos instalados → " + BrandInfo.AppName + "." + ffmpegNote;
            DoneText.Visibility = Visibility.Visible;
            InstallBtnText.Text = LaunchChk.IsChecked == true ? "Abrir o navegador" : "Concluir";
            InstallBtn.IsEnabled = true;
        }
        catch (Exception ex)
        {
            OptionsPage.Visibility = Visibility.Visible;
            ProgressPage.Visibility = Visibility.Collapsed;
            InstallBtn.IsEnabled = true;
            CancelBtn.IsEnabled = true;
            ShowError("Não foi possível instalar: " + ex.Message);
        }
        finally { _installing = false; }
    }

    private static bool HasWinget()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return File.Exists(Path.Combine(local, "Microsoft", "WindowsApps", "winget.exe"));
    }

    private static bool InstallFfmpeg()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("winget",
                "install -e --id Gyan.FFmpeg --silent --accept-package-agreements --accept-source-agreements --disable-interactivity")
            { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
            p.StandardOutput.ReadToEnd();
            p.WaitForExit(15 * 60 * 1000);
            return YtDlp.FindFfmpeg() is not null;
        }
        catch { return false; }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
    private void WebView2_Click(object sender, RoutedEventArgs e) => OpenUrl("https://developer.microsoft.com/microsoft-edge/webview2/");
    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    private void ShowError(string text)
    {
        ErrorText.Text = text;
        ErrorText.Visibility = Visibility.Visible;
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_installing) e.Cancel = true;
        else CanaisBlock.LinkRequested -= OpenUrl;
        base.OnClosing(e);
    }
}

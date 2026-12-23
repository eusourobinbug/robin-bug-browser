using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using RobinBug.Browser.Services;
using RobinBug.Core.Downloads;

namespace RobinBug.Browser.Views;

public partial class DownloadsPanel : System.Windows.Controls.UserControl
{
    private AppServices? _svc;
    public ObservableCollection<DownloadItem> Items { get; } = new();
    public event Action? CloseRequested;
    public event Action<string>? Toast;

    public DownloadsPanel()
    {
        InitializeComponent();
        List.ItemsSource = Items;
        Items.CollectionChanged += (_, _) => EmptyText.Visibility = Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public void Init(AppServices svc)
    {
        _svc = svc;
        foreach (var i in svc.Downloads.Items.OrderByDescending(i => i.CreatedUtc)) Items.Add(i);
        svc.Downloads.ItemAdded += i => Dispatcher.BeginInvoke(() => Items.Insert(0, i));
        svc.Downloads.ItemRemoved += i => Dispatcher.BeginInvoke(() => Items.Remove(i));
        svc.Settings.Changed += () => Dispatcher.BeginInvoke(RenderLimits);
        RenderLimits();
    }

    private void RenderLimits()
    {
        if (_svc is null) return;
        var s = _svc.Settings.Current;
        GameModeBtn.IsChecked = s.GameMode;
        GameModeText.Text = s.GameMode ? $"Modo jogo: {s.GameModeLimitKBps} KB/s" : "Modo jogo";
        var eff = s.EffectiveSpeedLimitBytes();
        LimitText.Text = (eff == 0 ? "Sem limite de velocidade" : $"Limite atual: {eff / 1024} KB/s") + $" · {s.MaxConcurrentDownloads} ao mesmo tempo";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    private void Add_Click(object sender, RoutedEventArgs e) => AddFromBox();

    private void UrlBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) AddFromBox();
    }

    private void AddFromBox()
    {
        if (_svc is null) return;
        var url = UrlBox.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https"))
        {
            Toast?.Invoke("Cole um link http:// ou https:// válido");
            return;
        }
        _svc.Downloads.Add(url, _svc.Settings.Current.DownloadFolder);
        UrlBox.Clear();
    }

    private void GameMode_Click(object sender, RoutedEventArgs e)
    {
        if (_svc is null) return;
        _svc.Settings.Current.GameMode = GameModeBtn.IsChecked == true;
        _svc.Settings.Save();
        Toast?.Invoke(_svc.Settings.Current.GameMode ? "Modo jogo ligado" : "Modo jogo desligado");
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_svc is null) return;
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_svc.Settings.Current.DownloadFolder}\"") { UseShellExecute = true }); } catch { }
    }

    private void Clear_Click(object sender, RoutedEventArgs e) => _svc?.Downloads.ClearFinished();

    private static DownloadItem? Item(object sender) => (sender as FrameworkElement)?.Tag as DownloadItem;

    private void Pause_Click(object sender, RoutedEventArgs e) { if (Item(sender) is { } i) _svc?.Downloads.Pause(i); }
    private void Resume_Click(object sender, RoutedEventArgs e) { if (Item(sender) is { } i) _svc?.Downloads.Resume(i); }
    private void Cancel_Click(object sender, RoutedEventArgs e) { if (Item(sender) is { } i) _svc?.Downloads.Cancel(i); }
    private void Remove_Click(object sender, RoutedEventArgs e) { if (Item(sender) is { } i) _svc?.Downloads.Remove(i); }

    private void PrioUp_Click(object sender, RoutedEventArgs e)
    {
        if (Item(sender) is { Kind: not DownloadKind.Native } i && i.Priority < DownloadPriority.Alta) _svc?.Downloads.SetPriority(i, i.Priority + 1);
    }

    private void PrioDown_Click(object sender, RoutedEventArgs e)
    {
        if (Item(sender) is { Kind: not DownloadKind.Native } i && i.Priority > DownloadPriority.Baixa) _svc?.Downloads.SetPriority(i, i.Priority - 1);
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (Item(sender) is not { } i) return;
        try
        {
            if (i.State == DownloadState.Completed && File.Exists(i.FullPath))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{i.FullPath}\"") { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{i.Folder}\"") { UseShellExecute = true });
        }
        catch { }
    }
}

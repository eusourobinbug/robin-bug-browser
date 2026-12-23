using System.Windows;
using RobinBug.Core;
using Forms = System.Windows.Forms;

namespace RobinBug.Browser.Services;

/// <summary>Ícone na bandeja + notificações do Windows (balão = notificação nativa no Windows 10/11).</summary>
public sealed class TrayService : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private Action? _balloonClick;

    public event Action? OpenRequested;
    public event Action? RadarRequested;
    public event Action? RefreshRadarRequested;
    public event Action? ExitRequested;

    public TrayService()
    {
        System.Drawing.Icon icon;
        try
        {
            var res = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            icon = res is null ? System.Drawing.SystemIcons.Application : new System.Drawing.Icon(res.Stream);
        }
        catch { icon = System.Drawing.SystemIcons.Application; }

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Abrir " + BrandInfo.AppName, null, (_, _) => OpenRequested?.Invoke());
        menu.Items.Add("Radar Gamer", null, (_, _) => RadarRequested?.Invoke());
        menu.Items.Add("Atualizar Radar agora", null, (_, _) => RefreshRadarRequested?.Invoke());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Sair", null, (_, _) => ExitRequested?.Invoke());

        _icon = new Forms.NotifyIcon
        {
            Icon = icon,
            Text = BrandInfo.AppName,
            Visible = true,
            ContextMenuStrip = menu,
        };
        _icon.DoubleClick += (_, _) => OpenRequested?.Invoke();
        _icon.BalloonTipClicked += (_, _) => _balloonClick?.Invoke();
    }

    public void Notify(string title, string text, Action? onClick = null)
    {
        _balloonClick = onClick;
        _icon.BalloonTipTitle = title.Length > 63 ? title[..63] : title;
        _icon.BalloonTipText = text.Length > 255 ? text[..252] + "…" : text;
        _icon.BalloonTipIcon = Forms.ToolTipIcon.Info;
        _icon.ShowBalloonTip(8000);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}

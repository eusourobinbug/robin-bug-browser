using System.Windows;
using System.Windows.Media;
using RobinBug.Core;

namespace RobinBug.Browser.Views;

public sealed record SocialLink(string Name, string Abbr, Brush Color, string Url)
{
    public string Tooltip => $"{Name} @eusourobinbug";
}

public partial class CanaisBlock : System.Windows.Controls.UserControl
{
    private const string U = "eusourobinbug";

    /// <summary>Links oficiais do Robin Bug (mesmos do guia Estilo Bug).</summary>
    public static readonly SocialLink[] Main =
    {
        new("YouTube", "YT", Hex("#ff0033"), "https://www.youtube.com/@" + U),
        new("Instagram", "IG", Hex("#d62976"), "https://www.instagram.com/" + U),
        new("TikTok", "TT", Hex("#111111"), "https://www.tiktok.com/@" + U),
        new("Facebook", "FB", Hex("#1877f2"), "https://www.facebook.com/profile.php?id=61597163637330"),
        new("Kwai", "KW", Hex("#ff7a00"), "https://www.kwai.com/@" + U),
        new("X", "X", Hex("#000000"), "https://x.com/" + U),
    };

    public static readonly SocialLink[] Forums =
    {
        new("Reddit", "RD", Hex("#ff4500"), "https://www.reddit.com/user/" + U),
        new("GitHub", "GH", Hex("#24292f"), "https://github.com/" + U),
        new("TabNews", "TN", Hex("#0e7a4a"), "https://www.tabnews.com.br/" + U),
    };

    /// <summary>A janela principal assina isto para abrir os links numa aba do navegador.</summary>
    public static event Action<string>? LinkRequested;

    public CanaisBlock()
    {
        InitializeComponent();
        MainList.ItemsSource = Main;
        ForumList.ItemsSource = Forums;
        Signature.Text = BrandInfo.Signature;
        BannerGrid.SizeChanged += (_, e) => BannerGrid.Clip = new RectangleGeometry(new Rect(e.NewSize), 15, 15);
    }

    private void Social_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string url }) LinkRequested?.Invoke(url);
    }

    private static Brush Hex(string hex)
    {
        var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        b.Freeze();
        return b;
    }
}

using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using RobinBug.Browser.Services;
using RobinBug.Core.Radar;

namespace RobinBug.Browser.Views;

public sealed class OfferVm
{
    public required GameOffer Offer { get; init; }
    public string Title => Offer.Title;
    public string Store => Offer.StoreDisplayName;
    public string? CoverUrl => Offer.CoverUrl;
    public string Url => Offer.StoreUrl;
    public bool IsDemo => Offer.IsDemoData;
    public bool CanOpen => !Offer.IsDemoData;
    public string? Note => Offer.Note;
    public string KindText => OfferClassifier.KindLabel(Offer.Kind);
    public string PriceText => Offer.Kind == OfferKind.FreeForever ? "" : DateDisplay.FormatPrice(Offer.OriginalPrice, Offer.Currency);
    public string EndText => Offer.Kind switch
    {
        OfferKind.FreeForever => "Grátis sempre",
        OfferKind.Upcoming => DateDisplay.FormatStart(Offer.StartsAt) + " · " + DateDisplay.FormatEnd(Offer.EndsAt).Replace("Termina em", "até"),
        _ => DateDisplay.FormatEnd(Offer.EndsAt),
    };
    public Brush EndBrush => Offer.EndsAt is { } end && end - DateTimeOffset.UtcNow < TimeSpan.FromHours(24)
        ? (Brush)Application.Current.FindResource("Warn") : (Brush)Application.Current.FindResource("Fg");
    public Brush KindBrush => (Brush)Application.Current.FindResource(Offer.Kind switch
    {
        OfferKind.FreeToKeep => "Ok",
        OfferKind.FreeToPlayLimited => "Warn",
        OfferKind.Upcoming => "Blue",
        _ => "Muted",
    });
    public Brush KindSoft => (Brush)Application.Current.FindResource(Offer.Kind switch
    {
        OfferKind.FreeToKeep => "OkSoft",
        OfferKind.FreeToPlayLimited => "WarnSoft",
        OfferKind.Upcoming => "BlueSoft",
        _ => "Surface2",
    });
    public Brush CardBorder => (Brush)Application.Current.FindResource(Offer.Kind == OfferKind.FreeToKeep && !IsDemo ? "Red" : "Line");
    public Thickness CardBorderThickness => Offer.Kind == OfferKind.FreeToKeep && !IsDemo ? new Thickness(1.5) : new Thickness(1);
}

public sealed class StoreVm
{
    public required string Name { get; init; }
    public required string StatusText { get; init; }
    public required Brush StatusBrush { get; init; }
    public required Brush StatusSoft { get; init; }
    public required string LastSuccess { get; init; }
    public string? ErrorText { get; init; }
    public string? Limitations { get; init; }
}

public partial class RadarView : System.Windows.Controls.UserControl
{
    private AppServices? _svc;
    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    public event Action<string>? OpenUrlRequested;

    public RadarView()
    {
        InitializeComponent();
        _clockTimer.Tick += (_, _) => Render();
    }

    public void Init(AppServices svc)
    {
        _svc = svc;
        svc.Radar.Updated += () => Dispatcher.BeginInvoke(Render);
        svc.Settings.Changed += () => Dispatcher.BeginInvoke(Render);
        _clockTimer.Start();
        Render();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => _ = _svc?.Radar.RefreshAsync();

    private void Filter_Changed(object sender, RoutedEventArgs e) { if (IsLoaded) Render(); }

    private void OpenStore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string url } && url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            OpenUrlRequested?.Invoke(url);
    }

    public void Render()
    {
        if (_svc is null) return;
        var radar = _svc.Radar;
        var settings = _svc.Settings.Current;

        RefreshBtn.IsEnabled = !radar.IsRefreshing;
        RefreshText.Text = radar.IsRefreshing ? "Consultando…" : "Atualizar agora";
        NextText.Text = $"a cada {settings.RadarIntervalMinutes} min";

        // ---- lojas
        var ok = (Brush)FindResource("Ok"); var okSoft = (Brush)FindResource("OkSoft");
        var warn = (Brush)FindResource("Warn"); var warnSoft = (Brush)FindResource("WarnSoft");
        var muted = (Brush)FindResource("Muted"); var s2 = (Brush)FindResource("Surface2");
        var now = DateTimeOffset.UtcNow;
        StoreList.ItemsSource = radar.GetStatuses().Select(s =>
        {
            var st = s.State;
            var never = st.LastSuccessUtc is null;
            var unsupported = s.Provider.Capabilities.Where(c => !c.Supported).ToList();
            var lim = unsupported.Count == 0 ? null :
                "Sem fonte confiável para: " + string.Join("; ", unsupported.Select(c => $"{OfferClassifier.KindLabel(c.Kind).ToLowerInvariant()} ({c.Detail})"));
            var giveawayCaveat = s.Provider.Capabilities.FirstOrDefault(c => c.Supported && c.Kind == OfferKind.FreeToKeep && c.Detail.Contains("não publica"));
            if (giveawayCaveat is not null) lim = (lim is null ? "" : lim + "\n") + "Observação: " + giveawayCaveat.Detail;
            return new StoreVm
            {
                Name = s.Provider.DisplayName,
                StatusText = radar.IsRefreshing ? "consultando" : st.Stale ? "desatualizado" : never ? "aguardando" : "ok",
                StatusBrush = st.Stale ? warn : never ? muted : ok,
                StatusSoft = st.Stale ? warnSoft : never ? s2 : okSoft,
                LastSuccess = DateDisplay.FormatAgo(st.LastSuccessUtc, now),
                ErrorText = st.Stale ? $"Falha na última consulta ({st.LastError}). Mostrando os resultados anteriores." : null,
                Limitations = lim,
            };
        }).ToList();

        // ---- ofertas
        var offers = radar.GetActiveOffers().ToList();
        if (settings.ShowDemoData) offers.AddRange(DemoOffers.Create(now));

        IEnumerable<GameOffer> view;
        string hint;
        if (FKeep.IsChecked == true) { view = offers.Where(o => o.Kind == OfferKind.FreeToKeep); hint = "Jogos pagos grátis por tempo limitado que ficam na conta depois do resgate."; }
        else if (FLimited.IsChecked == true) { view = offers.Where(o => o.Kind == OfferKind.FreeToPlayLimited); hint = "Acesso grátis que expira (ex.: fim de semana gratuito). O jogo não fica na conta."; }
        else if (FUpcoming.IsChecked == true) { view = offers.Where(o => o.Kind == OfferKind.Upcoming); hint = "Brindes já anunciados que ainda não começaram."; }
        else if (FForever.IsChecked == true) { view = offers.Where(o => o.Kind == OfferKind.FreeForever); hint = "Free-to-play permanentes (sempre grátis). Ocultos nos Destaques."; }
        else
        {
            view = offers.Where(o => o.Kind is OfferKind.FreeToKeep or OfferKind.FreeToPlayLimited || (o.Kind == OfferKind.Upcoming && settings.ShowUpcoming));
            hint = "Grátis para ficar e grátis por tempo limitado. Free-to-play fica no filtro separado.";
        }

        var list = view
            .OrderBy(o => o.IsDemoData)
            .ThenBy(o => o.Kind)
            .ThenBy(o => o.EndsAt ?? DateTimeOffset.MaxValue)
            .ThenBy(o => o.Title)
            .Select(o => new OfferVm { Offer = o })
            .ToList();
        OfferList.ItemsSource = list;

        var counts = offers.GroupBy(o => o.Kind).ToDictionary(g => g.Key, g => g.Count());
        FKeep.Content = $"Grátis para ficar ({counts.GetValueOrDefault(OfferKind.FreeToKeep)})";
        FLimited.Content = $"Tempo limitado ({counts.GetValueOrDefault(OfferKind.FreeToPlayLimited)})";
        FUpcoming.Content = $"Em breve ({counts.GetValueOrDefault(OfferKind.Upcoming)})";
        FForever.Content = $"Free-to-play ({counts.GetValueOrDefault(OfferKind.FreeForever)})";
        FilterHint.Text = hint;

        EmptyBox.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var anySuccess = radar.GetStatuses().Any(s => s.State.LastSuccessUtc is not null);
        EmptyTitle.Text = radar.IsRefreshing && !anySuccess ? "Consultando as lojas…" : "Nenhuma oferta nesta categoria agora";
        EmptyText.Text = anySuccess
            ? $"O Radar consulta de novo a cada {settings.RadarIntervalMinutes} minutos e avisa quando aparecer um jogo grátis para ficar."
            : "Ainda não houve consulta bem-sucedida. Verifique a conexão e clique em “Atualizar agora”.";
    }
}

using System.Windows;
using RobinBug.Core.Setup;

namespace RobinBug.Installer;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;
        // Modo silencioso (testes/automação): RobinBugBrowser-Setup.exe --silent [--dir pasta] [--test-root pasta] [--no-shortcuts]
        if (args.Contains("--silent"))
        {
            var code = 0;
            try
            {
                var o = new InstallOptions { TestRoot = Arg(args, "--test-root") };
                if (Arg(args, "--dir") is { } d) o.InstallDir = d;
                if (args.Contains("--no-shortcuts")) o.DesktopShortcut = o.StartMenuShortcut = false;
                using var payload = Payload.Open() ?? throw new InvalidOperationException("Instalador sem pacote.");
                InstallLayout.Install(payload, o);
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "RobinBugBrowser-Setup-erro.txt"), ex.ToString());
                code = 1;
            }
            Shutdown(code);
            return;
        }
        var w = new SetupWindow();
        w.Show();
        // Captura de tela para a documentação: --snap arquivo.png
        if (Arg(args, "--snap") is { } snap)
            w.Dispatcher.BeginInvoke(async () =>
            {
                await Task.Delay(1200);
                var el = (FrameworkElement)w.Content;
                var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(el);
                double ww = w.ActualWidth - 16, hh = w.ActualHeight - 39; // área cliente aproximada
                var dv = new System.Windows.Media.DrawingVisual();
                using (var dc = dv.RenderOpen())
                {
                    dc.DrawRectangle(w.Background, null, new Rect(0, 0, ww, hh));
                    var root = (System.Windows.Media.Visual)System.Windows.Media.VisualTreeHelper.GetChild(w, 0);
                    dc.DrawRectangle(new System.Windows.Media.VisualBrush(root) { Stretch = System.Windows.Media.Stretch.None, AlignmentX = System.Windows.Media.AlignmentX.Left, AlignmentY = System.Windows.Media.AlignmentY.Top }, null, new Rect(0, 0, ww, hh));
                }
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(ww * dpi.DpiScaleX), (int)(hh * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, System.Windows.Media.PixelFormats.Pbgra32);
                rtb.Render(dv);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                using (var fs = File.Create(snap)) enc.Save(fs);
                w.Close();
            });
    }

    private static string? Arg(string[] a, string n)
    {
        var i = Array.IndexOf(a, n);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }
}

public static class Payload
{
    public static Stream? Open() => typeof(Payload).Assembly.GetManifestResourceStream("payload.zip");
}

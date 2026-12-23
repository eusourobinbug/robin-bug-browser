using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace RobinBug.Core.Setup;

/// <summary>Opções de uma instalação. TestRoot redireciona atalhos e registro (usado nos testes).</summary>
public sealed class InstallOptions
{
    public string InstallDir { get; set; } = InstallLayout.DefaultInstallDir;
    public bool DesktopShortcut { get; set; } = true;
    public bool StartMenuShortcut { get; set; } = true;
    public string? TestRoot { get; set; }
}

/// <summary>
/// Instalação "por usuário" (sem pedir administrador): arquivos em %LOCALAPPDATA%\Programs\Robin Bug Browser,
/// atalhos na Área de Trabalho e no menu Iniciar, e entrada em "Aplicativos instalados" (HKCU) para desinstalar.
/// Os dados do usuário (%LOCALAPPDATA%\RobinBugBrowser) ficam separados e só são apagados se ele pedir.
/// </summary>
[SupportedOSPlatform("windows")]
public static class InstallLayout
{
    public const string ExeName = "RobinBugBrowser.exe";
    public const string UninstallKeyName = "RobinBugBrowser";
    public const string Publisher = "Robin Bug";

    public static string DefaultInstallDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", BrandInfo.AppName);

    public static string DesktopDir(string? testRoot) => testRoot is null
        ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) : Path.Combine(testRoot, "Desktop");
    public static string StartMenuDir(string? testRoot) => testRoot is null
        ? Environment.GetFolderPath(Environment.SpecialFolder.Programs) : Path.Combine(testRoot, "StartMenu");
    public static string ShortcutName => BrandInfo.AppName + ".lnk";
    private static string KeyPath(string? testRoot) =>
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + UninstallKeyName + (testRoot is null ? "" : "-Teste");

    // ------------------------------------------------------------------ instalar

    /// <summary>Extrai o pacote (zip) na pasta, cria atalhos e registra a desinstalação.</summary>
    public static void Install(Stream payloadZip, InstallOptions o, IProgress<(double fraction, string text)>? progress = null)
    {
        Directory.CreateDirectory(o.InstallDir);
        using (var zip = new ZipArchive(payloadZip, ZipArchiveMode.Read))
        {
            var total = Math.Max(1, zip.Entries.Sum(e => e.Length));
            long done = 0;
            var root = Path.GetFullPath(o.InstallDir) + Path.DirectorySeparatorChar;
            foreach (var e in zip.Entries)
            {
                var dest = Path.GetFullPath(Path.Combine(o.InstallDir, e.FullName));
                if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue; // proteção contra "zip slip"
                if (e.FullName.EndsWith('/') || e.FullName.EndsWith('\\')) { Directory.CreateDirectory(dest); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                e.ExtractToFile(dest, overwrite: true);
                done += e.Length;
                progress?.Report((0.92 * done / total, "Copiando " + e.Name));
            }
        }
        var exe = Path.Combine(o.InstallDir, ExeName);
        if (!File.Exists(exe)) throw new InvalidOperationException("Pacote de instalação incompleto: " + ExeName + " não encontrado.");

        progress?.Report((0.94, "Criando atalhos"));
        if (o.DesktopShortcut) CreateShortcut(Path.Combine(DesktopDir(o.TestRoot), ShortcutName), exe, o.InstallDir);
        if (o.StartMenuShortcut) CreateShortcut(Path.Combine(StartMenuDir(o.TestRoot), ShortcutName), exe, o.InstallDir);

        progress?.Report((0.97, "Registrando em Aplicativos instalados"));
        using (var k = Registry.CurrentUser.CreateSubKey(KeyPath(o.TestRoot)))
        {
            k.SetValue("DisplayName", BrandInfo.AppName);
            k.SetValue("DisplayIcon", exe + ",0");
            k.SetValue("DisplayVersion", FileVersionInfo.GetVersionInfo(exe).ProductVersion?.Split('+')[0] ?? "1.0.0");
            k.SetValue("Publisher", Publisher);
            k.SetValue("InstallLocation", o.InstallDir);
            k.SetValue("UninstallString", $"\"{exe}\" --uninstall");
            k.SetValue("QuietUninstallString", $"\"{exe}\" --uninstall --quiet");
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            k.SetValue("EstimatedSize", (int)(DirSize(o.InstallDir) / 1024), RegistryValueKind.DWord);
        }
        progress?.Report((1, "Pronto"));
    }

    public static void CreateShortcut(string lnkPath, string target, string workDir)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(lnkPath)!);
        var t = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell indisponível");
        dynamic shell = Activator.CreateInstance(t)!;
        try
        {
            dynamic lnk = shell.CreateShortcut(lnkPath);
            lnk.TargetPath = target;
            lnk.WorkingDirectory = workDir;
            lnk.IconLocation = target + ",0";
            lnk.Description = BrandInfo.AppName + " — navegador gamer do Robin Bug";
            lnk.Save();
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(lnk);
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
    }

    // ------------------------------------------------------------------ desinstalar

    public static string? InstalledDir(string? testRoot = null)
    {
        using var k = Registry.CurrentUser.OpenSubKey(KeyPath(testRoot));
        return k?.GetValue("InstallLocation") as string;
    }

    /// <summary>Tira atalhos e registro. A pasta do programa é apagada depois que o processo sair (ScheduleDelete).</summary>
    public static void RemoveShortcutsAndRegistration(string? testRoot = null)
    {
        foreach (var f in new[] { Path.Combine(DesktopDir(testRoot), ShortcutName), Path.Combine(StartMenuDir(testRoot), ShortcutName) })
            try { if (File.Exists(f)) File.Delete(f); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(KeyPath(testRoot), throwOnMissingSubKey: false); } catch { }
    }

    /// <summary>Apaga a pasta do programa alguns segundos depois (o .exe em uso não pode se apagar sozinho).</summary>
    public static void ScheduleDelete(string dir, string? alsoDelete = null)
    {
        var extra = alsoDelete is null ? "" : $" & rmdir /s /q \"{alsoDelete}\"";
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping 127.0.0.1 -n 4 > nul & rmdir /s /q \"{dir}\"{extra}")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            WorkingDirectory = Path.GetTempPath(),
        });
    }

    /// <summary>Processos do navegador rodando a partir desta pasta (precisam ser fechados para atualizar).</summary>
    public static List<Process> RunningFrom(string dir)
    {
        var list = new List<Process>();
        var full = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExeName)))
        {
            try
            {
                var path = p.MainModule?.FileName;
                if (path is not null && path.StartsWith(full, StringComparison.OrdinalIgnoreCase)) list.Add(p);
            }
            catch { }
        }
        return list;
    }

    /// <summary>O WebView2 Runtime (motor das páginas) está instalado?</summary>
    public static bool WebView2Installed()
    {
        const string id = @"{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
        foreach (var (hive, path) in new[]
        {
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\" + id),
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\EdgeUpdate\Clients\" + id),
            (Registry.CurrentUser, @"Software\Microsoft\EdgeUpdate\Clients\" + id),
        })
        {
            using var k = hive.OpenSubKey(path);
            if (k?.GetValue("pv") is string v && v.Length > 0 && v != "0.0.0.0") return true;
        }
        return false;
    }

    private static long DirSize(string dir)
    {
        try { return new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); }
        catch { return 0; }
    }
}

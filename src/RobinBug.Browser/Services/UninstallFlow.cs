using System.Diagnostics;
using System.Windows;
using RobinBug.Core;
using RobinBug.Core.Setup;

namespace RobinBug.Browser.Services;

/// <summary>Desinstalação chamada por "Aplicativos instalados" do Windows: RobinBugBrowser.exe --uninstall</summary>
public static class UninstallFlow
{
    public static int Run(bool quiet, string? testRoot)
    {
        var dir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        var installed = InstallLayout.InstalledDir(testRoot);
        if (installed is null || !string.Equals(Path.GetFullPath(installed).TrimEnd(Path.DirectorySeparatorChar), dir, StringComparison.OrdinalIgnoreCase))
        {
            if (!quiet) MessageBox.Show($"Esta cópia do {BrandInfo.AppName} não foi instalada pelo instalador ({dir}).", BrandInfo.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return 1;
        }

        var deleteData = false;
        if (!quiet)
        {
            if (MessageBox.Show($"Desinstalar o {BrandInfo.AppName}?\n\nO navegador será fechado e os atalhos removidos.", BrandInfo.AppName,
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return 2;
            deleteData = MessageBox.Show("Apagar também seus dados do navegador (ajustes, histórico de downloads, logins e cookies dos sites)?\n\n" +
                    "Escolha \"Não\" para mantê-los caso instale de novo.", BrandInfo.AppName,
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        }

        var me = Environment.ProcessId;
        foreach (var p in InstallLayout.RunningFrom(dir).Where(p => p.Id != me))
            try { p.Kill(entireProcessTree: true); p.WaitForExit(5000); } catch { }

        InstallLayout.RemoveShortcutsAndRegistration(testRoot);
        var data = testRoot is null ? new AppPaths().Root : null;
        InstallLayout.ScheduleDelete(dir, deleteData ? data : null);
        if (!quiet) MessageBox.Show($"{BrandInfo.AppName} foi desinstalado.", BrandInfo.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
        return 0;
    }
}

using System.Diagnostics;
using System.IO;
using AppSpot.Models;

namespace AppSpot.Services;

public static class AppLauncherService
{
    public static bool Launch(AppEntry app, AppSettings settings, bool runAsAdmin = false)
    {
        try
        {
            ProcessStartInfo psi;
            if (app.LaunchKind == LaunchKind.AppsFolderAumid)
            {
                psi = new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{app.LaunchTarget}")
                {
                    UseShellExecute = true
                };
            }
            else
            {
                psi = new ProcessStartInfo(app.LaunchTarget)
                {
                    UseShellExecute = true
                };

                if (!string.IsNullOrWhiteSpace(app.Arguments))
                    psi.Arguments = app.Arguments;

                if (!string.IsNullOrWhiteSpace(app.WorkingDirectory) && Directory.Exists(app.WorkingDirectory))
                    psi.WorkingDirectory = app.WorkingDirectory;
                else if (File.Exists(app.LaunchTarget))
                    psi.WorkingDirectory = Path.GetDirectoryName(app.LaunchTarget) ?? string.Empty;

                if (runAsAdmin)
                    psi.Verb = "runas";
            }

            Process.Start(psi);

            app.LaunchCount++;
            app.LastLaunchedUtc = DateTime.UtcNow;
            settings.UsageStats[app.Id] = new UsageRecord
            {
                Count = app.LaunchCount,
                LastUsedUtc = app.LastLaunchedUtc.Value
            };
            settings.Save();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void OpenFileLocation(AppEntry app)
    {
        try
        {
            string? filePath = null;
            if (app.LaunchKind != LaunchKind.AppsFolderAumid)
            {
                if (File.Exists(app.LaunchTarget))
                    filePath = app.LaunchTarget;
            }
            else if (!string.IsNullOrWhiteSpace(app.IconSourcePath) && File.Exists(app.IconSourcePath))
            {
                filePath = app.IconSourcePath;
            }

            if (!string.IsNullOrEmpty(filePath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{filePath}\"")
                {
                    UseShellExecute = true
                });
            }
        }
        catch
        {
            // Ignore explorer launch failures.
        }
    }
}

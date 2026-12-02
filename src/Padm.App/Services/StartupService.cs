using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace Padm.App.Services;

public sealed class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "PADM";

    public void SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key is null)
            {
                return;
            }

            if (enabled)
            {
                key.SetValue(ValueName, BuildCommand(), RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Startup registration is best effort.
        }
    }

    public bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(ValueName) is string value && value.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    private static string BuildCommand()
    {
        var process = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(process))
        {
            process = Process.GetCurrentProcess().MainModule?.FileName;
        }

        if (string.IsNullOrWhiteSpace(process))
        {
            return "\"PADM.exe\" --minimized";
        }

        if (Path.GetFileNameWithoutExtension(process).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            // Assembly.Location is empty in a single-file app, so build the
            // development path from the application directory instead.
            var assembly = Path.Combine(AppContext.BaseDirectory, "PADM.dll");
            return $"\"{process}\" \"{assembly}\" --minimized";
        }

        return $"\"{process}\" --minimized";
    }
}

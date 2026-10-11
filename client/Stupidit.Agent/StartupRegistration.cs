using Microsoft.Win32;

namespace Stupidit.Agent;

public static class StartupRegistration
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "StupiditAgent";

    public static void Apply(bool enabled)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true)
            ?? Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        if (enabled)
        {
            var path = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(path)) return;
            key.SetValue(ValueName, $"\"{path}\"");
            return;
        }
        key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}

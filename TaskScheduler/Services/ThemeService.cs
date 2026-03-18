using Microsoft.Win32;

namespace TaskSchedulerApp.Services;

public class ThemeService : IDisposable
{
    private readonly System.Threading.Timer _timer;
    private bool _isDarkMode;

    public event Action<bool>? ThemeChanged;
    public bool IsDarkMode => _isDarkMode;

    public ThemeService()
    {
        _isDarkMode = DetectDarkMode();
        _timer = new System.Threading.Timer(_ => CheckTheme(), null, TimeSpan.Zero, TimeSpan.FromSeconds(2));
    }

    private void CheckTheme()
    {
        var dark = DetectDarkMode();
        if (dark != _isDarkMode)
        {
            _isDarkMode = dark;
            ThemeChanged?.Invoke(dark);
        }
    }

    private static bool DetectDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var value = key?.GetValue("AppsUseLightTheme");
            return value is int i && i == 0;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        _timer.Dispose();
        GC.SuppressFinalize(this);
    }
}

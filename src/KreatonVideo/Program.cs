using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Velopack;

namespace KreatonVideo;

public sealed class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme { DensityStyle = DensityStyle.Compact });
        RequestedThemeVariant = ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow([.. desktop.Args?.Where(File.Exists) ?? []]);
        base.OnFrameworkInitializationCompleted();
    }

    public static Stream Asset(string name) => AssetLoader.Open(new Uri("avares://KreatonVideo/Assets/" + name));
    public static WindowIcon Icon => new(Asset("app.ico"));
}

static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Must be the first thing to run: handles Velopack's install/update/uninstall hooks and may exit the process.
        // It installs an update that was downloaded earlier, but not while another copy is open: that would close it.
        VelopackApp.Build()
            .SetAutoApplyOnStartup(!Updater.IsAnotherCopyRunning())
            .Run();
        Updater.Start(BuildInfo.RepoUrl);

        if (Updater.IsAvailable)
        {
            // The Start menu shortcut starts the app in its install folder, and staying there would block updates, which rename it
            args = [.. args.Select(a => File.Exists(a) ? Path.GetFullPath(a) : a)];
            Environment.CurrentDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }
        int result = AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace().StartWithClassicDesktopLifetime(args);
        Updater.InstallOnExit();      // a downloaded update is installed after the app has closed
        return result;
    }
}

static class Look
{
    public static readonly IBrush Back = Brush.Parse("#1E1F22"), Panel = Brush.Parse("#2B2D31"), Line = Brush.Parse("#3C3F45"),
        Text = Brush.Parse("#E6E6E6"), Dim = Brush.Parse("#9DA1A8"), Accent = Brush.Parse("#4DA3FF"), Record = Brush.Parse("#E5484D"),
        Key = Brush.Parse("#FFD54A");
}

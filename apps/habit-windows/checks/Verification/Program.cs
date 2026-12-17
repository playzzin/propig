using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using ProPig.Habits;

namespace Geuttun.Verify;

// Standalone verification host. It never constructs HabitApp, restores a
// sign-in, listens on the installed app's activation channel or adds shortcuts.
internal static class Program
{
    private const string Revision = "13";
    private const string Edition = "20261217-r" + Revision;
    internal const string Badge = "검증용 " + Revision;
    private const string Channel = "geuttun-verification-" + Edition;
    internal const string Title = "그뚠뎃 · " + Badge;

    [STAThread]
    private static int Main(string[] args)
    {
        var displays = args is ["--self-check-displays"];
        var test = displays || args is ["--self-check"];
        bool launcherFirst = args is ["--launcher"] || string.Equals(Path.GetFileName(Environment.ProcessPath),
            "Geuttun.Launcher.Verify.exe", StringComparison.OrdinalIgnoreCase);
        if (!test && args.Length != 0 && args is not ["--launcher"]) return 2;
        DirectoryInfo? temporary = null;
        try
        {
            using var activation = test ? null : new PcWidgetWindows.Activation(Channel);
            if (activation is { Primary: false })
            {
                activation.Forward(launcherFirst ? WidgetEntry.QuickLauncher.Id : PcWidgetWindows.StartScreen);
                return 0;
            }
            HabitApp.EnablePerMonitorDpi();
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/ProPig.Habits;component/HabitTheme.xaml")
            });
            _ = new WidgetThemeResources(app);
            var root = test
                ? (temporary = Directory.CreateTempSubdirectory("geuttun-self-check-"))
                : Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "GeuttunVerification", Edition));
            if ((root.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Unexpected storage link.");
            var session = new Preview(root.FullName, test);
            app.MainWindow = session.Window;
            activation?.Listen(app.Dispatcher, id => session.Open(id == WidgetEntry.QuickLauncher.Id), session.WindowRequests);
            if (test)
            {
                session.Check(launcherFirst, displays);
                return 0;
            }
            app.Startup += (_, _) => session.Open(launcherFirst);
            return app.Run();
        }
        catch (Exception error)
        {
            if (test)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
            MessageBox.Show(error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException
                ? "검증용 설정을 열지 못했어요. 검증 폴더의 쓰기 권한과 남은 공간을 확인해 주세요."
                : "검증용 창을 열지 못했어요. 압축을 모두 풀고 다시 실행해 주세요.",
                Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return 1;
        }
        finally
        {
            // Never remove an interactive profile. Only the temporary self-check owns this folder.
            if (temporary != null)
            {
                try { temporary.Delete(true); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}

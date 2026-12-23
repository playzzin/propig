using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Windows.Media.SpeechRecognition;
using static ProPig.Habits.LauncherTools;

namespace ProPig.Habits;

// A user-initiated snapshot. No HID handle, microphone, network request or persistent device identifier.
internal sealed record LauncherDeviceCheck(WindowsLaunchMonitor.Display[] Screens, string[]? Usb,
    bool? Korean, bool? RoomModule)
{
    [DllImport("cfgmgr32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_ID_List_SizeW(out uint length, string filter, uint flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, uint length, uint flags);

    internal static string[] Families(IEnumerable<string> nodes)
    {
        var ids = nodes.Where(s => s.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase))
            .Select(s => s.Split('\\', 3)).Where(parts => parts.Length == 3)
            .Select(parts => parts[1]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string[] models = ["XL", "N4", "N4 E", "N4 Pro", "N4 Pro E"];
        return models.Where(name => PcMiraBoxModel.Identify(name) is {} model && ids.Contains(model.UsbId)).ToArray();
    }

    private static string[]? ConnectedUsb()
    {
        const uint flags = 0x1 | 0x100; // CM_GETIDLIST_FILTER_ENUMERATOR | CM_GETIDLIST_FILTER_PRESENT
        for (int attempt = 0; attempt < 2; ++attempt)
        {
            if (CM_Get_Device_ID_List_SizeW(out var length, "USB", flags) != 0 || length is < 1 or > 1048576) break;
            var buffer = new char[length];
            uint result = CM_Get_Device_ID_ListW("USB", buffer, length, flags);
            if (result == 0) return Families(new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries));
            if (result != 0x1a) break; // CR_BUFFER_SMALL when the topology changes between calls.
        }
        return null;
    }

    internal static bool? SupportsKorean()
    {
        try
        {
            return SpeechRecognizer.SupportedGrammarLanguages.Any(language =>
                string.Equals(language.LanguageTag, "ko-KR", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception e) when (WorkspaceRestore.Recoverable(e) || e is TypeInitializationException) { return null; }
    }

    internal static LauncherDeviceCheck Read()
    {
        string[]? devices = null;
        bool? module = null;
        try { devices = ConnectedUsb(); }
        catch (Exception e) when (WorkspaceRestore.Recoverable(e) || e is DllNotFoundException or EntryPointNotFoundException) { }
        try { module = File.Exists(AigitClient.Module) && AigitClient.Node() != null; }
        catch (Exception e) when (WorkspaceRestore.Recoverable(e)) { }
        return new(WindowsLaunchMonitor.ReadDisplays(), devices, SupportsKorean(), module);
    }

    internal static ProPigWindow Dialog(Window? owner, Func<string> shortcuts)
    {
        var dialog = LauncherTools.Dialog("화면 · 장치 점검", 460, 588, owner);
        var again = Action("새로 고침", () => { });
        var test = Action("노브 입력 확인", () => dialog.DialogResult = true, true);
        var body = Body(dialog, Row(test, again, Action("닫기", dialog.Close)));
        var status = Text("", true, 12);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        AutomationProperties.SetAutomationId(status, "LauncherDeviceStatus");
        var content = new StackPanel();
        body.Children.Add(status);
        body.Children.Add(content);
        void Section(string title, IEnumerable<string> rows)
        {
            var panel = new StackPanel();
            var heading = Heading(title);
            heading.Margin = new(3, 1, 3, 4);
            panel.Children.Add(heading);
            foreach (var row in rows)
            {
                var line = Text(row);
                line.Margin = new(3, 2, 3, 2);
                panel.Children.Add(line);
            }
            content.Children.Add(Card(panel));
        }

        async void Refresh(object? sender, RoutedEventArgs e)
        {
            if (!again.IsEnabled) return;
            again.IsEnabled = false;
            status.Text = "이 PC에서 연결 상태를 확인하고 있어요.";
            try
            {
                var check = await Task.Run(Read);
                if (!dialog.IsVisible) return;
                content.Children.Clear();
                string usb = check.Usb switch
                {
                    null => "상태 확인 불가", [] => "감지되지 않음", _ => string.Join(" · ", check.Usb)
                };
                Section("Stream Dock", [$"USB   ·   {usb}", "노브 단축키   ·   " + shortcuts()]);
                content.Children.Add(Text("실제 회전과 누름은 ‘노브 입력 확인’에서 시험하세요.", true, 12));
                Section($"배치 가능한 화면   {check.Screens.Length}대",
                    check.Screens.Select(d => $"{d.Label}     {d.Bounds.Width} × {d.Bounds.Height}")
                        .DefaultIfEmpty("화면 연결이나 복제 모드를 확인해 주세요."));
                Section("자비스 · AI 단톡방", [
                    check.Korean switch { true => "한국어 음성 인식 지원", false => "한국어 음성 미지원 · 글로 입력 가능",
                        null => "한국어 음성 지원 확인 불가 · 글로 입력 가능" },
                    check.RoomModule switch { true => "에이지트 모듈 설치됨 · 인증은 별도 확인",
                        false => "에이지트 모듈 또는 Node.js 없음", null => "에이지트 설치 확인 불가" }]);
                status.Text = $"{DateTime.Now:HH:mm:ss} 확인   ·   로컬 점검 완료";
            }
            catch (Exception error) when (WorkspaceRestore.Recoverable(error))
            {
                content.Children.Clear();
                status.Text = "장치 정보를 읽지 못했어요. 다시 확인해 주세요.";
            }
            finally { again.IsEnabled = true; }
        }

        dialog.Loaded += Refresh;
        again.Click += Refresh;
        return dialog;
    }
}

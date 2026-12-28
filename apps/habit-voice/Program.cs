static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        string root = Directory.GetParent(AppContext.BaseDirectory.TrimEnd('\\'))!.FullName;
        if (args is ["--verify-panel"])
        {
            ApplicationConfiguration.Initialize();
            VoicePanel.CheckLayout();
            return 0;
        }
        if (args is ["--verify"]) return Check.Verify(root);
        if (args is ["--verify-logic"])
        {
            Check.Logic().GetAwaiter().GetResult();
            return 0;
        }
        if (args is ["--check-jarvis"]) return Check.VerifyLocal(root);
        if (args is ["--check-link"]) return VoiceActions.Probe(root).GetAwaiter().GetResult();
        var settings = Settings.Load(root);
        if (args is ["--check-input"])
            return settings.Device != null && InputSource.Pick(InputSource.List(), settings.Device) != null ? 0 : 5;
        bool login = args is ["--login"];
        if (login && !settings.Auto) return 0;
        bool fromDeck = args is ["--deck-mic"];
        if (fromDeck && (!settings.FollowMic || !settings.CanListen(InputSource.Check(settings.Device)))) return 5;
        if (!login && !fromDeck && args.Length != 0) return 4;

        using var activation = new EventWaitHandle(false, EventResetMode.AutoReset,
            @"Local\Geuttun.Voice.Wake", out bool first);
        using var micOn = new EventWaitHandle(false, EventResetMode.AutoReset, ProPig.Habits.GeuttunVoiceLink.EnableName);
        if (!first)
        {
            if (fromDeck) micOn.Set();
            else if (!login) activation.Set();
            return 0;
        }
        ApplicationConfiguration.Initialize();
        using var listening = new EventWaitHandle(false, EventResetMode.ManualReset, ProPig.Habits.GeuttunVoiceLink.ReadyName);
        Application.Run(new VoicePanel(root, activation, settings, login || fromDeck, micOn, listening));
        return 0;
    }
}

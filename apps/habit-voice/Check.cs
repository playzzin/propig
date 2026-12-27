using NAudio.Wave;

static class Check
{
    sealed class Silent : TextReader
    {
        public override Task<string?> ReadLineAsync() => new TaskCompletionSource<string?>().Task;
    }

    static async Task Logic()
    {
        static void Expect(bool ok) { if (!ok) throw new InvalidDataException(); }
        foreach (var legacy in new[] { false, true })
        foreach (var share in new[] { false, true })
        {
            var options = new Settings(LocalJarvis: legacy, DirectVoice: share);
            Expect(options.StartPhrase == (legacy ? "스카이다이브 시작" : "자비스"));
            Expect(options.Route(Command.Call) == (legacy ? 0 : share ? Command.Call : 1));
            Expect(options.Route(1) == (legacy && share ? Command.Call : 1));
            Expect(options.Route(2) == 2 && options.Route(0) == 0 && options.Route(42) == 0);
            Expect(options.Request(1) == (share ? Command.Call : 1) && options.Request(2) == 2 &&
                options.Request(Command.Call) == Command.Call);
        }
        Expect(JarvisConversation.ForPlayback("네.") == "네.");
        Expect(!JarvisConversation.ForPlayback("스카이 다이브 시작").Contains("시작"));
        Expect(!JarvisConversation.ForPlayback("자비스 그만").Contains("그만"));
        Expect(!JarvisConversation.ForPlayback("SkyDive 시작").Contains("시작"));
        using var silence = new JarvisTurn();
        for (int i = 0; i < 81; i++) Expect(silence.Add(new byte[3200]) == null);
        Expect(silence.Finished);
        Expect(SkydiveStatus.Describe(12) == SkydiveStatus.Describe(14));
        Expect(SkydiveStatus.Describe(14).Contains("작업 중"));
        Expect(new[] { 4, 10, 11, 12, 13 }.Select(SkydiveStatus.Describe).Distinct().Count() == 5);
        var directory = Directory.CreateTempSubdirectory("VoiceTests-");
        try
        {
            var inputs = new List<InputSource> { new("camera", "USB"), new("USB2", "USB") };
            var prefs = new Settings("usb2", true, FollowMic: true);
            Expect(!prefs.DirectVoice && !Settings.Load(directory.FullName).DirectVoice);
            (prefs with { DirectVoice = true }).Save(directory.FullName, false);
            Expect(Settings.Load(directory.FullName).DirectVoice);
            Expect(prefs.CanListen(InputSource.Status.Live));
            Expect(!prefs.CanListen(InputSource.Status.Muted) && !prefs.CanListen(InputSource.Status.Different));
            Expect(!prefs.CanListen(InputSource.Status.Missing) && !new Settings().CanListen(InputSource.Status.Live));
            prefs.Save(directory.FullName, false);
            Expect(!Settings.Load(directory.FullName).Auto);
            Expect(ProPig.Habits.GeuttunVoiceLink.Enabled(Settings.FileAt(directory.FullName)));
            Expect(InputSource.Pick(inputs, prefs.Device) == inputs[1]);
            inputs.RemoveAt(1);
            Expect(InputSource.Pick(inputs, prefs.Device) == null);
            (prefs with { Armed = true }).Save(directory.FullName, false);
            Expect(Settings.Load(directory.FullName).Auto);
            prefs.Save(directory.FullName, false);
            Expect(!Settings.Load(directory.FullName).Auto);
            (prefs with { FollowMic = false }).Save(directory.FullName, false);
            Expect(!ProPig.Habits.GeuttunVoiceLink.Enabled(Settings.FileAt(directory.FullName)));
            var original = new Settings("usb2", true, true, true, true, true);
            original.Save(directory.FullName, false);
            var saved = Settings.Load(directory.FullName);
            Expect(saved == original && saved.Route(Command.Call) == 0);
            (saved with { Resume = false }).Save(directory.FullName, false);
            Expect(Settings.Load(directory.FullName) == original with { Resume = false });
            File.WriteAllText(Settings.FileAt(directory.FullName), "{");
            Expect(!ProPig.Habits.GeuttunVoiceLink.Enabled(Settings.FileAt(directory.FullName)));
            Expect(!Settings.Load(directory.FullName).Auto);
        }
        finally { directory.Delete(true); }

        int desk = 0;
        var sent = new List<int>();
        var launch = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var actions = new VoiceActions(code =>
        {
            sent.Add(code);
            return code == 1 ? launch.Task : Task.FromResult(0);
        }, () => desk++, _ => { });
        var first = actions.Submit(1);
        await actions.Submit(1);
        await actions.Submit(2);
        await actions.Submit(2);
        await actions.Submit(42);
        launch.SetResult(0);
        await first;
        await actions.Submit(2);
        Expect(sent.SequenceEqual([1, 2]) && desk == 0);
        await actions.Submit(1);
        Expect(sent.SequenceEqual([1, 2, 1]) && desk == 1);
        sent.Clear();
        actions = new VoiceActions(code =>
        {
            sent.Add(code);
            return code == 1 ? Task.FromException<int>(new IOException()) : Task.FromResult(0);
        }, () => desk++, _ => { });
        await actions.Submit(1);
        await actions.Submit(2);
        Expect(sent.SequenceEqual([1, 2]) && desk == 1);
        int cues = 0;
        sent.Clear();
        var told = new HashSet<string>();
        foreach (int result in new[] { 0, 2, 3, 4, 11, 12, 15, 16, 17, 18, 19, 23, 24, 25 })
        {
            string last = "";
            actions = new VoiceActions(code => { sent.Add(code); return Task.FromResult(result); },
                () => desk++, text => last = text, () => cues++);
            await actions.Submit(Command.Call);
            await actions.Submit(1);
            Expect(told.Add(last)); // each result has a sentence of its own
        }
        Expect(cues == 1 && desk == 1 && sent.Count == 14 && sent.All(c => c == Command.Call));
        var pending = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        sent.Clear();
        actions = new VoiceActions(c =>
        {
            sent.Add(c);
            return c == Command.Call ? pending.Task : Task.FromResult(0);
        }, () => desk++, _ => { }, () => cues++);
        var call = actions.Submit(Command.Call);
        Expect(actions.CanContinue);
        await actions.Submit(2);
        Expect(!actions.CanContinue);
        pending.SetResult(0);
        await call;
        Expect(sent.SequenceEqual([Command.Call, 2]) && desk == 1 && cues == 1);
        // The long command also brings up the plan of the home once the app listens. The cue is for a new start only.
        foreach (int result in new[] { 0, 11, 16 })
        {
            actions = new VoiceActions(_ => Task.FromResult(result), () => desk++, _ => { }, () => cues++);
            await actions.Submit(1);
        }
        Expect(desk == 3 && cues == 2);
        // A helper that asks these questions and then ends, or one that does not say anything.
        static async Task<string> Answers(string? questions, Func<bool> current, bool probe = false, int patience = 4000)
        {
            using var said = new StringWriter();
            using TextReader helper = questions == null ? new Silent() : new StringReader(questions);
            await ProPig.Habits.GeuttunVoiceCall.Answer(helper, said, current, probe, patience).WaitAsync(TimeSpan.FromSeconds(3));
            return said.ToString().ReplaceLineEndings(" ").Trim();
        }
        Expect(await Answers("mic?\nmic?\n", () => true) == "yes yes" && await Answers("", () => true) == "");
        int asked = 0;
        Expect(await Answers("mic?\nmic?\nmic?\n", () => ++asked == 1) == "yes no");
        Expect(await Answers(null, () => false) == "no" && await Answers(null, () => true, patience: 300) == "no");
        Expect(await Answers("mic?\n", () => true, patience: -1) == "no" && await Answers("mic\n", () => true) == "no");
        Expect(await Answers("probe?\n", () => true) == "no" && await Answers("mic?\n", () => true, probe: true) == "no");
        Expect(await Answers("probe?\n", () => true, probe: true) == "present");
        using var cue = new WaveFileReader(ReadyCue.Build());
        Expect(cue.TotalTime.TotalMilliseconds == 170);
    }

    // Fixed synthetic question, no speaker playback, microphone, or screen actions.
    public static int VerifyLocal(string root)
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        dynamic output = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpMemoryStream")!)!;
        output.Format.Type = 18;
        dynamic voice = JarvisConversation.KoreanVoice();
        voice.AudioOutputStream = output;
        voice.Speak("네.", 16);
        if (((byte[])output.GetData()).Length < 2000) return 51;

        dynamic stream = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpMemoryStream")!)!;
        stream.Format.Type = 18;
        voice.AudioOutputStream = stream;
        voice.Speak("십육 더하기 이십오의 답을 숫자로만 말해 주세요.", 16);
        byte[] pcm = stream.GetData();
        using var turn = new JarvisTurn();
        byte[]? data = null;
        var padded = new byte[pcm.Length + 48000];
        pcm.CopyTo(padded, 0);
        for (int pos = 0; pos + 3200 <= padded.Length && !turn.Finished; pos += 3200)
            data = turn.Add(padded.AsSpan(pos, 3200));
        if (data == null) return 52;
        using var worker = new JarvisWorker(root);
        var reply = worker.Request(new { pcm = Convert.ToBase64String(data), reset = true }).GetAwaiter().GetResult();
        Console.WriteLine(reply.State + " | " + reply.Heard + " | " + reply.Answer);
        if (reply.State != "ok" || reply.Answer?.Contains("41") != true) return 53;
        var next = worker.Request(new { text = "그 값에 5를 더한 값을 숫자로만 말해 줘." }).GetAwaiter().GetResult();
        Console.WriteLine(next.State + " | " + next.Answer);
        return next.State == "ok" && next.Answer?.Contains("46") == true ? 0 : 54;
    }

    public static int Verify(string root)
    {
        Logic().GetAwaiter().GetResult();
        var names = Directory.GetFiles(Path.Combine(root, "samples"), "*.wav").Order().ToArray();
        if (names.Length != 156 || names.Select(Path.GetFileNameWithoutExtension).ToHashSet().Count != 156) return 5;
        static List<int> Hear(Command listener, AudioInput input, string path, bool usb)
        {
            using var w = new WaveFileReader(path);
            if (w.WaveFormat.SampleRate != 16000 || w.WaveFormat.Channels != 1 ||
                w.WaveFormat.BitsPerSample != 16) throw new InvalidDataException();
            var b = new byte[((w.Length + 3199) / 3200 + 20) * 3200];
            w.ReadExactly(b, 3200, (int)w.Length);
            var got = new List<int>();
            for (int i = 0; i < b.Length; i += 3200)
            {
                var chunk = b.AsSpan(i, 3200).ToArray();
                if (usb)
                {
                    var stereo = new float[9600];
                    for (int j = 0; j < 1600; j++)
                        Array.Fill(stereo, BitConverter.ToInt16(chunk, j * 2) / 65536f, j * 6, 6);
                    chunk = new byte[stereo.Length * 4];
                    Buffer.BlockCopy(stereo, 0, chunk, 0, chunk.Length);
                }
                input.Push(chunk, (pcm, count, _) =>
                {
                    var code = listener.Push(pcm, count);
                    if (code != 0) got.Add(code);
                });
            }
            return got;
        }
        static AudioInput Source(bool usb) => new(usb ? WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)
            : new WaveFormat(16000, 16, 1));
        // The model adds a little noise of its own, so one odd reading proves nothing.
        // A sample fails when most of five fresh readings are wrong.
        var added = new HashSet<string> { "6", "13" };
        int tried = 0, missed = 0;
        bool failed = false;
        var codes = new List<string>();
        foreach (bool usb in new[] { false, true })
        {
            using var listener = new Command(root);
            var input = Source(usb);
            foreach (var path in names)
            {
                string kind = Path.GetFileName(path).Split('-')[0];
                int expected = kind switch
                {
                    "32" => Command.Call, "2" or "26" => 1, "3" or "27" or "33" => 2,
                    "6" or "13" => 1, _ => 0
                };
                bool extra = added.Contains(kind);
                string wanted = expected.ToString();
                string Read(Command c, AudioInput a) => string.Join(",", Hear(c, a, path, usb).DefaultIfEmpty(0));
                string result = Read(listener, input);
                string note = "";
                if (extra) tried++;
                if (extra && result == "0") missed++;
                else if (result != wanted)
                {
                    using var again = new Command(root);
                    var fresh = Source(usb);
                    int wrong = Enumerable.Range(0, 5).Count(_ => Read(again, fresh) is var r && r != wanted && !(extra && r == "0"));
                    note = $" retry-wrong:{wrong}/5";
                    failed |= wrong >= 3;
                }
                codes.Add($"{(usb ? "usb" : "mono")}/{Path.GetFileNameWithoutExtension(path)} {expected} {result}{note}");
            }
        }
        File.WriteAllLines(Path.Combine(root, "verified.txt"), codes);
        return failed ? 3 : missed * 2 > tried ? 6 : 0;
    }
}

internal sealed partial class VoicePanel
{
    // No named events, microphone, user profile, window activation or login registration.
    internal static void CheckLayout()
    {
        var directory = Directory.CreateTempSubdirectory("Geuttun-voice-view-");
        try { CheckLayout(directory.FullName); }
        finally
        {
            File.Delete(Settings.FileAt(directory.FullName));
            directory.Delete();
        }
    }

    static void CheckLayout(string folder)
    {
        static void Expect(bool ok, string reason)
        {
            if (!ok) throw new InvalidDataException(reason);
        }
        using var trigger = new EventWaitHandle(false, EventResetMode.AutoReset);
        using var enable = new EventWaitHandle(false, EventResetMode.AutoReset);
        using var listening = new EventWaitHandle(false, EventResetMode.ManualReset);
        var output = Environment.GetEnvironmentVariable("GEUTTUN_VOICE_PREVIEW");
        foreach (float scale in new[] { 1f, 1.25f, 1.5f, 2f })
        foreach (bool legacy in new[] { true, false })
        {
            var profile = new Settings("usb", true, false, true, legacy, legacy);
            profile.Save(folder, updateLogin: false);
            using var panel = new VoicePanel(folder, trigger, Settings.Load(folder), false, enable, listening, scale);
            using var timer = panel.watch;
            using var status = panel.status;
            void Snapshot(string name)
            {
                if (!legacy || scale != 1.5f || string.IsNullOrEmpty(output)) return;
                static void Prepare(Control parent)
                {
                    _ = parent.Handle;
                    foreach (Control child in parent.Controls) Prepare(child);
                }
                Prepare(panel);
                using var bitmap = new Bitmap(panel.Width, panel.Height);
                panel.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                bitmap.Save(Path.Combine(output, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
            }

            panel.Populate([new("other", "다른 장치")]);
            Expect(!panel.run.Enabled && panel.selected == null && !panel.expanded,
                "Must not fall back to another device or expand advanced settings.");
            List<InputSource> choices = [new("usb", "마이크 (USB Audio Device)"), new("backup", "마이크 2")];
            panel.Populate(choices);
            panel.FillMenu(choices);
            panel.FillMenu(choices);
            Expect(panel.devicesMenu.Items.Count == 2 && panel.devicesMenu.Items[0] is ToolStripMenuItem { Checked: true }
                && panel.deviceName.Text == choices[0].Name, "A single selection survives repeated refreshes.");
            panel.observed = 13;
            panel.Display();
            Expect(panel.run.Enabled && panel.commands.Text.Contains(profile.StartPhrase) &&
                panel.commands.Text.Contains(profile.StopPhrase) && panel.privacy.Text.Contains("OpenAI") &&
                panel.direct.Checked == profile.DirectVoice && panel.micState.Text.Contains("입력 대기"),
                "The compact form separates standby and sharing and names both commands.");
            int height = panel.ClientSize.Height;
            Snapshot("voice");
            panel.ToggleOptions();
            Expect(panel.options.Bottom == panel.ClientSize.Height && panel.expanded && panel.follow.Checked &&
                panel.resume.Checked && panel.prefs == profile, "Expanding options never changes the settings.");
            panel.ready = panel.wanted = panel.busy = true;
            panel.observed = 14;
            panel.UpdateControls();
            panel.Display();
            panel.Hint(panel.ReadyHint());
            Expect(panel.micState.Text.Contains("작업 중") && panel.state.Text.Contains("켜짐") &&
                panel.direct.Enabled == profile.DirectVoice && !panel.follow.Enabled && panel.run.Enabled,
                "Revocation available while listening, opt-in requires standby off.");
            Snapshot("voice-options");
            foreach (Control parent in new Control[] { panel, panel.options })
            {
                foreach (Control c in parent.Controls)
                {
                    Expect(parent.ClientRectangle.Contains(c.Bounds), $"Clipped {c.GetType().Name} at {scale}");
                    if (c is Label label && label != panel.hint)
                    {
                        var size = TextRenderer.MeasureText(label.Text, label.Font);
                        Expect(size.Width <= label.Width && size.Height <= label.Height, $"Clipped {label.Text} at {scale}");
                    }
                }
            }
            panel.ToggleOptions();
            Expect(height == panel.ClientSize.Height && panel.prefs == profile && !timer.Enabled &&
                !panel.Visible && !listening.WaitOne(0), "Preview must remain inert.");
            panel.devicesMenu.Items[1].PerformClick();
            Expect(panel.selected == choices[0], "A delayed menu choice must not switch an armed microphone.");
            if (legacy)
            {
                panel.direct.Checked = false;
                Expect(!panel.direct.Enabled && Settings.Load(folder).Route(1) == 1,
                    "Revoking sharing leaves the explicit start in text-only mode.");
            }
            panel.ready = panel.wanted = panel.busy = false;
            panel.UpdateControls();
            panel.ToggleOptions();
            panel.resume.Checked = panel.follow.Checked = false;
            panel.devicesMenu.Items[1].PerformClick();
            panel.ToggleOptions();
            var saved = Settings.Load(folder);
            Expect(saved == new Settings("backup", false, false, false, false, legacy) &&
                panel.deviceName.Text == choices[1].Name && panel.summary.Text.Contains("자동 시작 꺼짐"),
                "Options and device persist without widening a legacy voice trigger.");
            using var reopened = new VoicePanel(folder, trigger, saved, false, enable, listening, scale);
            using var watchAgain = reopened.watch;
            using var statusAgain = reopened.status;
            reopened.Populate(choices);
            Expect(reopened.selected == choices[1] && !reopened.expanded && !reopened.resume.Checked &&
                !reopened.follow.Checked && !reopened.direct.Checked && reopened.commands.Text == panel.commands.Text,
                "Opening a new panel must show the saved selection and preserve the command scope.");
        }
    }
}

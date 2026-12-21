using NAudio.Wave;

static class Check
{
    static async Task Logic()
    {
        static void Expect(bool ok) { if (!ok) throw new InvalidDataException(); }
        Expect(SkydiveStatus.Describe(12) == SkydiveStatus.Describe(14));
        Expect(SkydiveStatus.Describe(14).Contains("작업 중"));
        Expect(new[] { 4, 10, 11, 12, 13 }.Select(SkydiveStatus.Describe).Distinct().Count() == 5);
        var directory = Directory.CreateTempSubdirectory("VoiceTests-");
        try
        {
            var inputs = new List<InputSource> { new("camera", "USB"), new("USB2", "USB") };
            var prefs = new Settings("usb2", true, FollowMic: true);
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
    }

    public static int Verify(string root)
    {
        Logic().GetAwaiter().GetResult();
        var names = Directory.GetFiles(Path.Combine(root, "samples"), "*.wav").Order().ToArray();
        if (names.Length != 156 || names.Select(Path.GetFileNameWithoutExtension).ToHashSet().Count != 156) return 5;
        var codes = new List<string>();
        foreach (bool usb in new[] { false, true })
        {
            using var listener = new Command(root);
            var input = new AudioInput(usb ? WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)
                : new WaveFormat(16000, 16, 1));
            foreach (var path in names)
            {
                using var w = new WaveFileReader(path);
                if (w.WaveFormat.SampleRate != 16000 || w.WaveFormat.Channels != 1 ||
                    w.WaveFormat.BitsPerSample != 16) throw new InvalidDataException();
                var b = new byte[((w.Length + 3199) / 3200 + 20) * 3200];
                w.ReadExactly(b, 3200, (int)w.Length);
                int expected = Path.GetFileName(path).Split('-')[0] switch
                {
                    "2" or "26" or "32" => 1, "3" or "27" or "33" => 2, _ => 0
                };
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
                var result = got.Count == 0 ? "0" : string.Join(",", got);
                codes.Add($"{(usb ? "usb" : "mono")}/{Path.GetFileNameWithoutExtension(path)} {expected} {result}");
            }
        }
        File.WriteAllLines(Path.Combine(root, "verified.txt"), codes);
        return codes.Any(s => s.Split(' ')[1] != s.Split(' ')[2]) ? 3 : 0;
    }
}

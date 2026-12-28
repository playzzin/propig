using System.Runtime.InteropServices;
using System.Threading.Channels;

internal sealed partial class VoicePanel : Form
{
    readonly string root;
    readonly bool preview;
    readonly EventWaitHandle signal;
    readonly VoiceActions actions;
    // The checks put their own in place of these: the way to the helper, the state of the microphone and the sounds.
    Func<int, Func<bool>?, Action?, Task<int>> send;
    Func<string?, InputSource.Status> microphone = InputSource.Check;
    Action<bool> play;
    readonly Label state = new(), hint = new(), micState = new();
    readonly SkydiveStatus status;
    readonly Label commands = new(), privacy = new(), summary = new(), deviceName = new();
    readonly Panel options = new();
    bool expanded;
    int observed = 4;
    InputSource? selected;
    readonly ContextMenuStrip devicesMenu = new();
    readonly Button choose = new(), run = new(), more = new();
    readonly CheckBox resume = new(), follow = new(), direct = new();
    readonly EventWaitHandle micOn;
    readonly EventWaitHandle listening;
    Task<InputSource.Status>? probe;
    InputSource.Status? input;
    long nextProbe;
    bool suspended;
    readonly Panel meter = new(), level = new();
    readonly System.Windows.Forms.Timer watch = new() { Interval = 125 };
    readonly Color mint = Color.FromArgb(102, 235, 197), muted = Color.FromArgb(175, 194, 212);
    Settings prefs;
    Capture? capture;
    bool wanted, ready, closing, busy, populating;
    bool allowed; // the last call was told that it may open the app
    long nextCheck, readySince, lastSound, lastHint, holdUntil;
    int failures;

    public VoicePanel(string root, EventWaitHandle signal, Settings initial, bool login, EventWaitHandle micOn, EventWaitHandle listening,
        float? previewScale = null)
    {
        this.root = root;
        preview = previewScale.HasValue;
        this.micOn = micOn;
        this.signal = signal;
        prefs = initial;
        status = new(root);
        this.listening = listening;
        send = (code, current, allowed) => VoiceActions.Send(root, code, current, allowed);
        play = preview ? _ => { } : ReadyCue.Play;
        actions = new(SendCommand,
            () => { if (wanted && !closing && !preview) VoiceActions.ShowDesk(); }, Tell, Sound);
        Text = "그뚠뎃 · PC 음성 대기";
        BackColor = Color.FromArgb(14, 21, 35);
        ForeColor = Color.White;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        const int compact = 392, full = 506;
        float scale = previewScale ?? Math.Clamp(DeviceDpi / 96f, 1f, 3f);
        if (previewScale == null && Screen.PrimaryScreen is { } screen)
            scale = Math.Min(scale, Math.Max(.8f, (screen.WorkingArea.Height - 80) / full));
        int S(int n) => (int)Math.Round(n * scale);
        ClientSize = new(S(488), S(compact));
        Font Face(int n, bool bold = false) => new("Malgun Gothic", S(n),
            bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        Font = Face(14);
        void Add(Control c, int x, int y, int w, int h, Control? parent = null)
        {
            c.SetBounds(S(x), S(y), S(w), S(h));
            (parent ?? this).Controls.Add(c);
        }
        void Line(Label l, string value, int y, int h, int size, Color color)
        {
            l.Text = value;
            l.ForeColor = color;
            l.Font = Face(size, size > 14);
            l.TextAlign = ContentAlignment.MiddleLeft;
            l.UseMnemonic = false;
            Add(l, 24, y, 440, h);
        }
        void ButtonStyle(Button b, string title, Color color)
        {
            b.Text = title;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = color;
            b.ForeColor = b == run ? BackColor : Color.White;
            b.Font = Face(b == run ? 17 : 14, true);
            b.Cursor = Cursors.Hand;
        }
        void Option(CheckBox box, string title, int y, Control? parent = null)
        {
            // Use a separate label so locked options are legible on the dark background.
            box.AccessibleName = title;
            Add(box, 24, y, 22, 30, parent);
            var label = new Label { Text = title, TextAlign = ContentAlignment.MiddleLeft };
            Add(label, 46, y, 418, 30, parent);
            void RefreshLabel()
            {
                label.ForeColor = box.Enabled ? Color.White : muted;
                label.Cursor = box.Enabled ? Cursors.Hand : Cursors.Default;
            }
            label.Click += (_, _) => { if (box.Enabled) box.Checked = !box.Checked; };
            box.EnabledChanged += (_, _) => RefreshLabel();
            RefreshLabel();
        }
        Line(state, "음성 대기 꺼짐", 14, 37, 21, Color.White);
        state.Width = S(247);
        micState.TextAlign = ContentAlignment.MiddleRight;
        micState.Font = Face(13);
        micState.ForeColor = muted;
        Add(micState, 272, 16, 192, 34);
        Line(commands, "", 54, 32, 16, mint);
        Line(new(), "입력 마이크", 98, 21, 13, muted);
        Line(deviceName, "", 123, 31, 15, Color.White);
        deviceName.AutoEllipsis = true;
        ButtonStyle(choose, "변경  ▾", Color.FromArgb(39, 60, 79));
        choose.AccessibleName = "마이크 다시 찾기 및 선택";
        Add(choose, 380, 123, 84, 31);
        Disposed += (_, _) => devicesMenu.Dispose();
        meter.BackColor = Color.FromArgb(48, 67, 85);
        Add(meter, 24, 164, 440, 4);
        level.BackColor = mint;
        level.Height = meter.Height;
        level.Width = 0;
        meter.Controls.Add(level);
        direct.Checked = prefs.DirectVoice;
        Option(direct, "시작 명령으로 화면과 음성 바로 공유", 180);
        Line(privacy, "공유하면 화면과 음성이 OpenAI에 전달되고 사용량이 차감돼요.", 210, 23, 13, muted);
        Line(hint, "", 238, 46, 14, mint);
        hint.AutoEllipsis = true;
        ButtonStyle(run, "음성 대기 켜기", mint);
        Add(run, 24, 290, 440, 48);
        ButtonStyle(more, "추가 설정  ＋", Color.FromArgb(33, 51, 71));
        Add(more, 24, 349, 116, 32);
        summary.TextAlign = ContentAlignment.MiddleRight;
        summary.ForeColor = muted;
        Add(summary, 146, 349, 318, 32);
        Add(options, 0, compact, 488, full - compact);
        options.Visible = false;
        options.BackColor = Color.FromArgb(24, 35, 53);
        follow.Checked = prefs.FollowMic;
        Option(follow, "그뚠뎃 마이크 키와 음성 대기 연동", 8, options);
        resume.Checked = prefs.Resume;
        Option(resume, "Windows 로그인 시 음성 대기 자동 시작", 40, options);
        Add(new Label { Text = "창을 닫으면 이번 대기만 멈춰요. ‘대기 끄기’는 자동 시작도 멈춰요.",
            ForeColor = muted, Font = Face(13), TextAlign = ContentAlignment.MiddleLeft }, 24, 73, 440, 31, options);
        more.Click += (_, _) => ToggleOptions();
        more.AccessibleName = "추가 설정 펼치기";
        UpdateControls();
        state.TextChanged += (_, _) => Retitle();
        Display();
        direct.CheckedChanged += (_, _) =>
        {
            if (populating) return;
            if (!direct.Checked) TakeBack();
            bool refreshHint = ready && hint.Text == ReadyHint();
            Save(prefs with { DirectVoice = direct.Checked });
            UpdateControls();
            if (refreshHint && ready && !prefs.DirectVoice) Hint(ReadyHint());
        };
        follow.CheckedChanged += (_, _) =>
        {
            if (!populating) Save(prefs with { FollowMic = follow.Checked });
        };
        resume.CheckedChanged += (_, _) =>
        {
            if (!populating) Save(prefs with { Resume = resume.Checked, Armed = ready || prefs.Armed });
        };
        // Layout checks use a temporary settings file, never the login key or live inputs.
        if (preview) return;
        choose.Click += (_, _) =>
        {
            if (wanted || busy) return;
            var choices = InputSource.List();
            Populate(choices);
            if (choices.Count == 0) return;
            FillMenu(choices);
            devicesMenu.Show(choose, new Point(choose.Width, choose.Height), ToolStripDropDownDirection.BelowLeft);
        };
        run.Click += (_, _) =>
        {
            if (wanted) SwitchOff();
            else if (selected is InputSource mic)
            {
                prefs = prefs with { Device = mic.Id };
                Arm();
            }
        };
        Shown += (_, _) =>
        {
            Reload();
            if (login)
            {
                WindowState = FormWindowState.Minimized;
                Arm();
            }
            watch.Start();
            _ = Task.Run(() => status.Observe(code =>
            {
                if (!IsHandleCreated) return;
                try
                {
                    BeginInvoke(() =>
                    {
                        if (closing) return;
                        bool refreshHint = ready && hint.Text == ReadyHint();
                        observed = code;
                        Display();
                        if (refreshHint) Hint(ReadyHint());
                    });
                }
                catch (InvalidOperationException) { }
            }));
        };
        watch.Tick += (_, _) => Tick();
        FormClosing += (_, _) => Quit();
        FormClosed += (_, _) => { watch.Dispose(); status.Dispose(); };
    }

    // Once standby is off, only a stop still has something to say.
    bool Concerned => !closing && (wanted || actions.Stopping);

    void Tell(string text)
    {
        if (!Concerned) return;
        holdUntil = Environment.TickCount64 + 60000;
        Hint(text, true);
    }

    void Sound(bool good)
    {
        if (Concerned && (!good || !suspended)) play(good);
    }

    // An app that a call has already asked to open cannot be called back. It is stopped once it listens. Before that the
    // call just ends. Whatever else works in Skydive then has nothing to do with it.
    void TakeBack()
    {
        if (actions.CanContinue && allowed) _ = actions.Submit(2);
    }

    void SwitchOff()
    {
        TakeBack();
        wanted = false;
        listening.Reset();
        suspended = false;
        capture?.Stop();
        Save(prefs with { Armed = false });
        if (!prefs.Armed) Hint(prefs.FollowMic ? "대기를 껐어요. 그뚠뎃에서 마이크를 다시 켜면 명령을 들어요." :
            "대기와 자동 실행이 꺼졌어요. 다시 켜려면 아래 버튼을 누르세요.");
        if (capture == null) Idle();
        UpdateControls();
    }

    // Nobody is left here to send that stop later. So it is sent now, and it waits for its turn behind the call.
    void Quit()
    {
        closing = true;
        wanted = false;
        listening.Reset();
        watch.Stop();
        capture?.Stop();
        if (actions.Starting && (allowed || !actions.CanContinue)) _ = send(VoiceActions.StopAfter, null, null);
    }

    void ToggleOptions()
    {
        expanded = !expanded;
        ClientSize = new(ClientSize.Width, expanded ? options.Bottom : options.Top);
        options.Visible = expanded;
        more.Text = expanded ? "추가 설정  －" : "추가 설정  ＋";
        more.AccessibleName = expanded ? "추가 설정 접기" : "추가 설정 펼치기";
        if (Visible && expanded && WindowState == FormWindowState.Normal)
        {
            var area = Screen.FromControl(this).WorkingArea;
            if (Bottom > area.Bottom) Top = Math.Max(area.Top, area.Bottom - Height);
        }
    }

    void Dispatch(int code)
    {
        int route = prefs.Route(code);
        if (route != 0) _ = actions.Submit(route);
    }

    Task<int> SendCommand(int code)
    {
        allowed = false;
        if (code == 2) return send(2, null, null);
        var session = capture;
        // Whatever takes the consent or the microphone away ends the call.
        return send(code, () => !closing && wanted && ready && !suspended && prefs.DirectVoice &&
            actions.CanContinue && session != null && capture == session &&
            microphone(prefs.Device) == InputSource.Status.Live, () => allowed = true);
    }

    void Reload() => Populate(InputSource.List());

    void Populate(List<InputSource> devices)
    {
        selected = InputSource.Pick(devices, prefs.Device);
        Hint(selected != null ? "버튼만 쓸 때는 음성 대기를 켜지 않아도 돼요." :
            "지정한 마이크를 연결한 뒤 ‘다시 찾기’를 누르세요.");
        UpdateControls();
    }

    void FillMenu(List<InputSource> devices)
    {
        while (devicesMenu.Items.Count != 0) devicesMenu.Items[0].Dispose();
        foreach (var device in devices)
        {
            var item = new ToolStripMenuItem(device.Name.Replace("&", "&&")) { Checked = selected == device };
            item.Click += (_, _) =>
            {
                if (wanted || busy || selected == device) return;
                Save(prefs with { Device = device.Id, Armed = false });
                selected = InputSource.Pick(devices, prefs.Device);
                UpdateControls();
                if (selected == device) Hint("선택한 마이크로 음성 대기를 켤 수 있어요.");
            };
            devicesMenu.Items.Add(item);
        }
    }

    void Save(Settings next)
    {
        try { next.Save(root, updateLogin: !preview); prefs = next; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            prefs = Settings.Load(root);
            populating = true;
            resume.Checked = prefs.Resume;
            follow.Checked = prefs.FollowMic;
            direct.Checked = prefs.DirectVoice;
            populating = false;
            UpdateControls();
            Hint("설정을 저장하지 못했어요. 자동 대기 등록을 확인하세요.", true);
        }
        UpdateSummary();
    }

    void Hint(string text, bool stamp = false)
    {
        hint.Text = stamp ? $"{DateTime.Now:HH:mm:ss}   {text}" : text;
        lastHint = Environment.TickCount64;
    }

    void UpdateSummary()
    {
        commands.Text = $"“{prefs.StartPhrase}”   ·   “{prefs.StopPhrase}”";
        string mic = prefs.FollowMic ? "마이크 키 연동" : "마이크 키 독립";
        string login = !prefs.Resume ? "자동 시작 꺼짐" : prefs.Armed ? "자동 시작 켜짐" : "다음 대기부터 자동 시작";
        summary.Text = $"{mic}   ·   {login}";
    }

    void UpdateControls()
    {
        bool canSelect = !wanted && !busy;
        follow.Enabled = choose.Visible = canSelect;
        choose.Text = selected == null ? "다시 찾기" : "변경  ▾";
        deviceName.Width = canSelect ? choose.Left - deviceName.Left - 8 : meter.Width;
        deviceName.Text = selected?.Name ?? "지정한 마이크 연결 대기";
        // Sharing can always be revoked, but never arm a new trigger mid-utterance.
        direct.Enabled = direct.Checked || (!wanted && !busy);
        privacy.Text = direct.Enabled
            ? "공유하면 화면과 음성이 OpenAI에 전달되고 사용량이 차감돼요."
            : "지금은 말로 시작할 수 없어요. 허용하려면 음성 대기를 먼저 꺼 주세요.";
        run.Enabled = wanted || (!busy && selected != null);
        run.Text = wanted ? "대기 끄기" : "음성 대기 켜기";
        run.BackColor = wanted ? Color.FromArgb(247, 198, 128) : mint;
        UpdateSummary();
    }

    void Display()
    {
        var caption = SkydiveStatus.Describe(observed);
        if (!suspended && (!wanted || ready))
        {
            state.Text = wanted && ready ? "음성 대기 켜짐" : "음성 대기 꺼짐";
            state.ForeColor = wanted && ready ? mint : Color.White;
        }
        micState.Text = observed == 14 ? "Skydive 작업 중 · 마이크 켜짐" : caption;
        micState.ForeColor = observed is 12 or 14 ? Color.FromArgb(255, 200, 107) :
            observed == 11 ? mint : observed == 13 ? Color.FromArgb(195, 166, 255) : muted;
        Retitle();
    }

    // Nobody sees more than this of a minimized window.
    void Retitle() => Text = $"그뚠뎃 · {state.Text} · {SkydiveStatus.Describe(observed)}";

    void Idle()
    {
        ready = false;
        level.Width = 0;
        Display();
    }

    void Arm()
    {
        wanted = true;
        failures = 0;
        input = null;
        probe = null;
        nextProbe = nextCheck = 0;
        UpdateControls();
        state.Text = "마이크 확인 중";
        if (prefs.FollowMic) CheckMic(Environment.TickCount64);
        else Start();
    }

    void CheckMic(long now)
    {
        if (probe is { IsCompleted: true } result)
        {
            probe = null;
            var next = result.IsCompletedSuccessfully ? result.Result : InputSource.Status.Missing;
            if (next != input)
            {
                input = next;
                suspended = !prefs.CanListen(next);
                if (suspended)
                {
                    listening.Reset();
                    capture?.Stop();
                    Idle();
                    state.Text = next == InputSource.Status.Muted ? "마이크 음소거" : "지정 마이크 연결 대기";
                    Hint(next == InputSource.Status.Muted ? "그뚠뎃 마이크를 켜면 다시 명령을 들어요." :
                        "선택한 마이크를 Windows 기본 입력으로 연결해 주세요.");
                }
                else nextCheck = 0;
            }
        }
        if (probe == null && now >= nextProbe)
        {
            var id = prefs.Device;
            probe = Task.Run(() => microphone(id));
            nextProbe = now + 500;
        }
    }

    async void Start()
    {
        if (closing || !wanted || busy || prefs.Device is not string id) return;
        if (selected == null) Reload();
        if (selected == null)
        {
            state.Text = "지정 마이크 연결 대기";
            Hint("같은 마이크를 연결하면 다시 시작해요.");
            nextCheck = Environment.TickCount64 + 5000;
            UpdateControls();
            return;
        }
        busy = true;
        state.Text = "음성 인식 준비 중";
        UpdateControls();
        Hint("지정 마이크와 한국어 인식기를 확인하고 있어요.");
        var session = capture = new Capture();
        void Post(Action action)
        {
            if (!IsHandleCreated) return;
            try { BeginInvoke(() => { if (!closing && wanted && !suspended && capture == session) action(); }); }
            catch (InvalidOperationException) { }
        }
        try
        {
            await Task.Run(() => session.Listen(root, id,
                () => Post(() =>
                {
                    ready = true;
                    listening.Set();
                    readySince = lastSound = Environment.TickCount64;
                    Display();
                    Hint(ReadyHint());
                    if (!prefs.Armed) Save(prefs with { Armed = true });
                }),
                code =>
                {
                    if (!prefs.FollowMic || microphone(id) == InputSource.Status.Live)
                    {
                        long at = Environment.TickCount64;
                        Post(() =>
                        {
                            if (code != 2 && Environment.TickCount64 - at > 850) return;
                            Dispatch(code);
                        });
                    }
                },
                () => Post(() =>
                {
                    if (Environment.TickCount64 >= holdUntil && Environment.TickCount64 - lastHint > 2200)
                        Hint(prefs.DirectVoice ? $"‘{prefs.StartPhrase}’ 또는 ‘{prefs.StopPhrase}’ 하고 말해 주세요." :
                            $"‘{prefs.StopPhrase}’ 하고 말해 주세요.", true);
                })));
        }
        // Only our own Stop() cancels. The microphone may be back by now, and then standby goes on.
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            if (wanted && !closing && !suspended)
            {
                Idle();
                Reload();
                bool missing = selected == null;
                if (!missing) failures++;
                var again = RetryIn(e, missing, failures);
                wanted = again != null;
                if (wanted) state.Text = "마이크 재연결 대기";
                Hint(missing ? "같은 마이크를 연결하면 다시 시작해요." :
                    !wanted ? "Windows 마이크 권한과 한국어 모델을 확인하세요." :
                    again == Often ? "입력이 끊겼어요. 같은 장치만 다시 확인해요." :
                    "입력이 계속 끊겨요. 같은 장치를 1분마다 다시 확인해요.", true);
                nextCheck = Environment.TickCount64 + (again ?? 0);
                if (!wanted) play(false);
            }
        }
        finally
        {
            busy = ready = false;
            capture = null;
            if (!closing)
            {
                listening.Reset();
                if (!wanted) Idle();
                UpdateControls();
            }
        }
    }

    const int Often = 5000, Seldom = 60_000, Steady = 15_000;

    // Standby that was switched on never ends because of an input that was cut off. Nobody would notice, and after a while
    // the input is back. Every attempt loads the whole speech model, so it soon becomes a rare one, unless standby has held
    // for a while. null: only the user can help, with the permission for the microphone or a model that is not there.
    internal static int? RetryIn(Exception lost, bool missing, int failures) =>
        missing ? Often :
        lost is not (COMException or IOException or TimeoutException or ChannelClosedException) ? null :
        failures <= 2 ? Often : Seldom;

    string ReadyHint() => observed switch
    {
        11 => "Skydive가 듣고 있어요. 원하는 작업을 말하세요.",
        12 or 14 => $"진행 중인 작업을 멈추려면 “{prefs.StopPhrase}” 하고 말하세요.",
        _ when prefs.DirectVoice => "준비음이 들리면 원하는 작업을 말하세요.",
        _ => $"공유를 허용하지 않아 “{prefs.StopPhrase}”만 들어요."
    };

    void Tick()
    {
        if (signal.WaitOne(0)) { WindowState = FormWindowState.Normal; Activate(); }
        long now = Environment.TickCount64;
        if (micOn.WaitOne(0) && !wanted && prefs.FollowMic && prefs.Device != null) Arm();
        if (wanted && prefs.FollowMic) CheckMic(now);
        if (wanted && !busy && now >= nextCheck &&
            (!prefs.FollowMic || input == InputSource.Status.Live)) Start();
        if (!ready || capture == null) return;
        var peak = Volatile.Read(ref capture.Level);
        level.Width = (int)(meter.Width * Math.Clamp(Math.Sqrt(peak / 32767d) * 1.45, 0, 1));
        if (peak > 120) lastSound = now;
        if (now - readySince > Steady) failures = 0;
        if (now >= holdUntil && observed is not (11 or 12 or 14) && now - lastSound > 12000 && now - lastHint > 12000)
            Hint("입력이 작거나 없어요. USB 연결과 음소거를 확인하세요.");
        else if (peak > 120 && hint.Text.StartsWith("입력이 작거나", StringComparison.Ordinal))
            Hint(ReadyHint());
    }
}

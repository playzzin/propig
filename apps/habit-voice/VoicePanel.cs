using System.Runtime.InteropServices;

internal sealed class VoicePanel : Form
{
    readonly string root;
    readonly EventWaitHandle signal;
    readonly VoiceActions actions;
    readonly Label state = new(), hint = new(), micState = new();
    readonly SkydiveStatus status;
    readonly JarvisConversation jarvis;
    readonly CheckBox local = new();
    readonly Label commands = new(), privacy = new();
    string? localCaption;
    int observed = 4;
    readonly ComboBox selector = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly Button refresh = new(), run = new();
    readonly CheckBox resume = new(), follow = new(), direct = new();
    readonly EventWaitHandle micOn;
    readonly EventWaitHandle listening = new(false, EventResetMode.ManualReset, ProPig.Habits.GeuttunVoiceLink.ReadyName);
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
    long nextCheck, lastSound, lastHint, holdUntil;
    int failures;

    public VoicePanel(string root, EventWaitHandle signal, Settings initial, bool login, EventWaitHandle micOn)
    {
        this.root = root;
        this.micOn = micOn;
        this.signal = signal;
        prefs = initial;
        status = new(root);
        jarvis = new(this, root,
            () => !closing && !suspended && wanted && ready && this.prefs.LocalJarvis && observed is 10 or 13,
            (caption, detail) =>
            {
                localCaption = caption;
                holdUntil = Environment.TickCount64 + 15000;
                Hint(detail);
                Display();
            });
        actions = new(SendCommand,
            () => { if (wanted && !closing) VoiceActions.ShowDesk(); },
            text =>
            {
                if (!wanted || closing) return;
                holdUntil = Environment.TickCount64 + 60000;
                Hint(text, true);
            },
            () => { if (ready && wanted && !closing) ReadyCue.Play(); });
        Text = "그뚠뎃 · PC 음성 대기";
        BackColor = Color.FromArgb(13, 25, 40);
        ForeColor = Color.White;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        float scale = Math.Clamp(DeviceDpi / 96f, 1f, 3f);
        if (Screen.PrimaryScreen is { } screen)
            scale = Math.Min(scale, Math.Max(.8f, (screen.WorkingArea.Height - 80) / 570f));
        int S(int n) => (int)Math.Round(n * scale);
        ClientSize = new(S(488), S(570));
        Font Face(int n, bool bold = false) => new("Malgun Gothic", S(n),
            bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        Font = Face(14);
        void Add(Control c, int x, int y, int w, int h)
        {
            c.SetBounds(S(x), S(y), S(w), S(h));
            Controls.Add(c);
        }
        void Line(string value, int y, int h, int size, Color color, Label? item = null)
        {
            var l = item ?? new Label();
            l.Text = value;
            l.ForeColor = color;
            l.Font = Face(size, size > 14);
            l.TextAlign = ContentAlignment.MiddleLeft;
            Add(l, 24, y, 440, h);
        }
        void ButtonStyle(Button b, string title, Color color)
        {
            b.Text = title;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = color;
            b.Font = Face(b == run ? 17 : 13, true);
        }
        void Option(CheckBox box, string title, int y)
        {
            // Keep the mode legible while the user is listening. WinForms
            // paints disabled check box text almost black on a dark form.
            box.AccessibleName = title;
            Add(box, 24, y, 22, 25);
            var label = new Label { Text = title, TextAlign = ContentAlignment.MiddleLeft };
            Add(label, 46, y, 418, 25);
            void RefreshLabel()
            {
                label.ForeColor = box.Enabled ? Color.White : muted;
                label.Cursor = box.Enabled ? Cursors.Hand : Cursors.Default;
            }
            label.Click += (_, _) => { if (box.Enabled) box.Checked = !box.Checked; };
            box.EnabledChanged += (_, _) => RefreshLabel();
            RefreshLabel();
        }
        Line("그뚠뎃   /   VOICE", 15, 24, 14, mint);
        micState.TextAlign = ContentAlignment.MiddleRight;
        micState.ForeColor = muted;
        micState.Text = "PC 음성 대기 꺼짐";
        Add(micState, 180, 15, 284, 24);
        micState.BringToFront();
        Line("PC 음성 대기 꺼짐", 42, 40, 24, Color.White, state);
        Line("입력 마이크", 91, 23, 13, muted);
        selector.AccessibleName = "입력 마이크";
        selector.BackColor = Color.FromArgb(33, 51, 71);
        selector.ForeColor = ForeColor;
        selector.FlatStyle = FlatStyle.Flat;
        selector.Font = Face(16);
        Add(selector, 24, 119, 346, 32);
        ButtonStyle(refresh, "새로고침", Color.FromArgb(39, 60, 79));
        Add(refresh, 380, 118, 84, 30);
        meter.BackColor = Color.FromArgb(48, 67, 85);
        Add(meter, 24, 161, 440, 5);
        level.BackColor = mint;
        level.Height = meter.Height;
        level.Width = 0;
        meter.Controls.Add(level);
        Line("", 178, 34, 17, Color.White, commands);
        local.Checked = prefs.LocalJarvis;
        Option(local, "“자비스”로 OpenJarvis 로컬 대화 시작", 218);
        local.CheckedChanged += (_, _) =>
        {
            if (populating) return;
            populating = true;
            direct.Checked = false;
            populating = false;
            Save(prefs with { LocalJarvis = local.Checked, DirectVoice = false });
            UpdateMode();
        };
        direct.Checked = prefs.DirectVoice;
        Add(direct, 24, 248, 440, 25);
        Line("", 276, 24, 13, muted, privacy);
        UpdateMode();
        direct.CheckedChanged += (_, _) =>
        {
            if (!populating) Save(prefs with { DirectVoice = direct.Checked });
        };
        Line("", 302, 72, 14, mint, hint);
        hint.AutoEllipsis = true;
        follow.Checked = prefs.FollowMic;
        Option(follow, "그뚠뎃 마이크 키로 음성 대기 켜고 끄기", 376);
        follow.CheckedChanged += (_, _) =>
        {
            if (!populating) Save(prefs with { FollowMic = follow.Checked });
        };
        resume.Text = "처음 켠 뒤 Windows 로그인 시 자동으로 대기";
        resume.Checked = prefs.Resume;
        Add(resume, 24, 404, 440, 25);
        ButtonStyle(run, "PC 마이크 켜기", mint);
        run.ForeColor = BackColor;
        Add(run, 24, 436, 440, 52);
        Line("최소화하면 계속 듣고, 창을 닫으면 지금 대기만 멈춰요.", 498, 24, 13, muted);
        Line("‘대기 끄기’를 누르면 다음 로그인 때도 켜지지 않아요.", 523, 24, 13, muted);
        refresh.Click += (_, _) => Reload();
        selector.SelectionChangeCommitted += (_, _) =>
        {
            if (populating || selector.SelectedItem is not InputSource device) return;
            Save(prefs with { Device = device.Id, Armed = false });
            UpdateControls();
        };
        resume.CheckedChanged += (_, _) =>
        {
            if (!populating) Save(prefs with { Resume = resume.Checked, Armed = ready || prefs.Armed });
        };
        run.Click += (_, _) =>
        {
            if (wanted)
            {
                wanted = false;
                jarvis.Stop();
                listening.Reset();
                suspended = false;
                capture?.Stop();
                Save(prefs with { Armed = false });
                if (!prefs.Armed) Hint(prefs.FollowMic ? "대기를 껐어요. 그뚠뎃에서 마이크를 다시 켜면 명령을 들어요." :
                    "대기와 자동 실행이 꺼졌어요. 다시 켜려면 아래 버튼을 누르세요.");
                if (capture == null) Idle();
                UpdateControls();
            }
            else if (selector.SelectedItem is InputSource mic)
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
                        observed = code;
                        if (code is not (10 or 13)) jarvis.Stop("Skydive 상태를 확인하세요.");
                        Display();
                    });
                }
                catch (InvalidOperationException) { }
            }));
        };
        watch.Tick += (_, _) => Tick();
        FormClosing += (_, _) =>
        {
            closing = true;
            jarvis.Dispose();
            wanted = false;
            listening.Reset();
            watch.Stop();
            capture?.Stop();
        };
        FormClosed += (_, _) => { watch.Dispose(); status.Dispose(); listening.Dispose(); };
    }

    void UpdateMode()
    {
        commands.Text = prefs.LocalJarvis ? "“자비스”로 대화    ·    “자비스 그만”으로 종료" :
            "“자비스”로 시작    ·    “자비스 그만”으로 종료";
        direct.Text = prefs.LocalJarvis ? "“스카이다이브 시작”으로 화면·음성 공유" :
            "“자비스”로 Skydive 음성·화면 공유 바로 시작";
        privacy.Text = "Skydive 공유 시 OpenAI에 화면과 음성이 전달되고 사용량이 차감돼요.";
    }

    void Dispatch(int code)
    {
        int route = JarvisRoute.Resolve(code, prefs, jarvis.Speaking);
        if (route == 0) return;
        if (route == JarvisRoute.Local)
        {
            if (!JarvisWorker.Installed(root))
            {
                Hint("이 PC에 OpenJarvis가 없어요. 대기를 끄고 로컬 대화 설정을 확인하세요.");
                return;
            }
            if (observed is not (10 or 13) || actions.CanContinue)
            {
                Hint("Skydive 상태를 확인한 뒤 다시 불러 주세요.");
                return;
            }
            jarvis.Wake();
            return;
        }
        bool localStop = route == 2 && jarvis.Active && observed is 10 or 13;
        jarvis.Stop();
        if (!localStop) _ = actions.Submit(route);
    }

    Task<int> SendCommand(int code)
    {
        var session = capture;
        bool Current() => !closing && wanted && ready && !suspended && prefs.DirectVoice &&
            actions.CanContinue && session != null && capture == session &&
            InputSource.Check(prefs.Device) == InputSource.Status.Live;
        return VoiceActions.Send(root, code, Current);
    }

    void Reload()
    {
        var devices = InputSource.List();
        populating = true;
        selector.Items.Clear();
        selector.Items.AddRange(devices.ToArray());
        selector.SelectedItem = InputSource.Pick(devices, prefs.Device);
        populating = false;
        Hint(selector.SelectedIndex >= 0 ? "마이크를 켠 뒤 말하면 위의 입력 막대가 움직여요." :
            "선택한 마이크가 없어요. 연결한 뒤 새로고침하세요.");
        UpdateControls();
    }

    void Save(Settings next)
    {
        try { next.Save(root); prefs = next; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            prefs = Settings.Load(root);
            populating = true;
            resume.Checked = prefs.Resume;
            follow.Checked = prefs.FollowMic;
            direct.Checked = prefs.DirectVoice;
            local.Checked = prefs.LocalJarvis;
            populating = false;
            UpdateMode();
            Hint("설정을 저장하지 못했어요. 자동 대기 등록을 확인하세요.", true);
        }
    }

    void Hint(string text, bool stamp = false)
    {
        hint.Text = stamp ? $"{DateTime.Now:HH:mm:ss}   {text}" : text;
        lastHint = Environment.TickCount64;
    }

    void UpdateControls()
    {
        follow.Enabled = refresh.Enabled = selector.Enabled = !wanted && !busy;
        local.Enabled = !wanted && !busy && (prefs.LocalJarvis || JarvisWorker.Installed(root));
        run.Enabled = wanted || (!busy && selector.SelectedIndex >= 0);
        run.Text = wanted ? "대기 끄기" : "음성 대기 켜기";
        run.BackColor = wanted ? Color.FromArgb(247, 198, 128) : mint;
    }

    void Display()
    {
        var caption = localCaption ?? (prefs.LocalJarvis && ready && observed is 10 or 13
            ? "자비스 대기" : SkydiveStatus.Describe(observed));
        if ((!busy || ready) && !suspended)
        {
            state.Text = localCaption ?? (ready && observed is 10 or 13 ? "“자비스”라고 불러 주세요" : caption);
            state.ForeColor = observed is 12 or 14 ? Color.FromArgb(255, 206, 124) :
                observed == 11 ? mint : Color.White;
        }
        micState.ForeColor = ready ? mint : muted;
        micState.Text = (ready ? "● PC 대기 켜짐" : "PC 대기 꺼짐") +
            (observed is 11 or 14 ? "    ·    Skydive 마이크 켜짐" : "");
        Text = "그뚠뎃 · " + caption + (ready ? " · PC 대기 켜짐" : " · PC 대기 꺼짐");
    }

    void Idle()
    {
        jarvis.Stop();
        ready = false;
        level.Width = 0;
        Display();
    }

    void Arm()
    {
        wanted = true;
        if (prefs.LocalJarvis) jarvis.Warm();
        failures = 0;
        input = null;
        probe = null;
        nextProbe = nextCheck = 0;
        UpdateControls();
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
            probe = Task.Run(() => InputSource.Check(id));
            nextProbe = now + 500;
        }
    }

    async void Start()
    {
        if (closing || !wanted || busy || prefs.Device is not string id) return;
        if (selector.SelectedIndex < 0) Reload();
        if (selector.SelectedIndex < 0)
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
                    lastSound = Environment.TickCount64;
                    Display();
                    Hint(prefs.LocalJarvis ? (prefs.DirectVoice
                        ? "“네”가 들리면 질문하세요. 화면 작업은 “스카이다이브 시작”으로 요청하세요."
                        : "“네”가 들리면 질문하세요. 질문과 답변은 이 PC에서 처리해요.") :
                        prefs.DirectVoice ? "짧은 준비음이 들리면 바로 원하는 일을 말하세요." :
                        "입력창이 열리면 Skydive 마이크를 눌러 말하세요.");
                    if (!prefs.Armed) Save(prefs with { Armed = true });
                }),
                code =>
                {
                    if (!prefs.FollowMic || InputSource.Check(id) == InputSource.Status.Live)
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
                    if (!jarvis.Active && Environment.TickCount64 >= holdUntil && Environment.TickCount64 - lastHint > 2200)
                        Hint("잘 못 들었어요. ‘자비스’ 또는 ‘자비스 그만’이라고 말하세요.", true);
                }), jarvis.Add));
        }
        catch (OperationCanceledException) when (!wanted || suspended) { }
        catch (Exception e)
        {
            if (wanted && !closing && !suspended)
            {
                Idle();
                Reload();
                bool missing = selector.SelectedIndex < 0;
                bool recoverable = e is COMException or IOException or TimeoutException or
                    System.Threading.Channels.ChannelClosedException;
                wanted = missing || (recoverable && ++failures <= 2);
                state.Text = wanted ? "마이크 재연결 대기" : "음성 대기를 시작할 수 없어요";
                Hint(missing ? "같은 마이크를 연결하면 다시 시작해요." :
                    wanted ? "입력이 끊겼어요. 같은 장치만 다시 확인해요." :
                    "Windows 마이크 권한과 한국어 모델을 확인하세요.", true);
                nextCheck = Environment.TickCount64 + 5000;
            }
        }
        finally
        {
            if (!closing) jarvis.Stop();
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
        if (peak > 120) { lastSound = now; failures = 0; }
        if (jarvis.Active) return;
        if (now >= holdUntil && observed is not (11 or 12 or 14) && now - lastSound > 12000 && now - lastHint > 12000)
            Hint(prefs.LocalJarvis ? "“자비스”를 부르고 “네”가 들리면 질문하세요." :
                "입력이 작거나 없어요. USB 연결과 음소거를 확인하세요.");
        else if (peak > 120 && hint.Text.StartsWith("입력이 작거나", StringComparison.Ordinal))
            Hint(prefs.LocalJarvis ? "“자비스”를 부르고 “네”가 들리면 질문하세요." :
                "부른 뒤 Skydive가 들을 때 원하는 작업을 말하세요.");
    }
}

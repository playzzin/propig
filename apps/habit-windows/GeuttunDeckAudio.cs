using System.Runtime.InteropServices;

namespace ProPig.Habits;

internal enum GeuttunDeckAudioState { Unavailable, On, Muted }

internal interface IGeuttunDeckAudioEndpoint : IDisposable
{
    bool GetMute();
    int? Level()=>null;
    void SetMute(bool muted);
}

// timeoutMs bounds reading the state before a toggle (nothing is changed when it runs out); once the write is
// committed the caller waits up to commitTimeoutMs and never reports a write that may have happened as failed.
internal sealed partial class GeuttunDeckAudio(Func<string, IGeuttunDeckAudioEndpoint?> open, int timeoutMs = 700, int commitTimeoutMs = 1000)
{
    private const string Changed = "! 계정, 페이지 또는 키가 바뀌어 실행을 취소했습니다.";
    // Only one operation per target may have a native call in flight, even after a timeout.
    private readonly SemaphoreSlim speaker = new(1, 1), mic = new(1, 1);

    internal Action? MicEnabled { get; init; }
    internal GeuttunDeckAudio() : this(CoreAudioEndpoint.Open) { }

    internal static string? Name(string target) => target switch
    {
        "speaker" => "스피커",
        "mic" => "마이크",
        _ => null
    };

    private SemaphoreSlim? Gate(string target) => target switch
    {
        "speaker" => speaker,
        "mic" => mic,
        _ => null
    };

    internal async Task<GeuttunDeckAudioState> ReadAsync(string target)
    {
        if (Gate(target) is not { } gate) return GeuttunDeckAudioState.Unavailable;
        var deadline = Environment.TickCount64 + timeoutMs;
        // Wait behind a toggle or another deck's read instead of reporting "없음": the next read sees the new state.
        if (!await gate.WaitAsync(timeoutMs).ConfigureAwait(false)) return GeuttunDeckAudioState.Unavailable;
        if (Environment.TickCount64 >= deadline)
        {
            gate.Release();
            return GeuttunDeckAudioState.Unavailable;
        }
        // Windows thread-pool threads run in the MTA. Resolve the current default on every read.
        var reading = Task.Run(() =>
        {
            try
            {
                using var endpoint = open(target);
                return endpoint?.GetMute() switch
                {
                    true => GeuttunDeckAudioState.Muted,
                    false => GeuttunDeckAudioState.On,
                    null => GeuttunDeckAudioState.Unavailable
                };
            }
            catch (Exception error) when (EndpointError(error)) { return GeuttunDeckAudioState.Unavailable; }
            finally { gate.Release(); }
        });
        try { return await reading.WaitAsync(TimeSpan.FromMilliseconds(Math.Max(0, deadline - Environment.TickCount64))).ConfigureAwait(false); }
        catch (TimeoutException) { return GeuttunDeckAudioState.Unavailable; }
    }

    internal async Task<GeuttunDeckLiveFace.Reading?> Volume()
    {
        if(!speaker.Wait(0)) return null;
        var reading=Task.Run<GeuttunDeckLiveFace.Reading?>(()=>
        {
            try
            {
                using var endpoint=open("speaker");
                if(endpoint?.Level() is not int level) return null;
                var label=endpoint.GetMute()?"음소거":"음량";
                return new GeuttunDeckLiveFace.Reading($"{level}%\n{label}",$"{label} {level}%");
            }
            catch(Exception e) when(EndpointError(e)) {return null;}
            finally {speaker.Release();}
        });
        try { return await reading.WaitAsync(TimeSpan.FromMilliseconds(timeoutMs)).ConfigureAwait(false); }
        catch(TimeoutException) { return null; }
    }

    internal string Toggle(string target, Func<bool> current)
    {
        if (Name(target) is not { } name || Gate(target) is not { } gate) return "! 오디오 장치를 찾을 수 없습니다.";
        if (!current()) return Changed;

        var timedOut = $"! {name} 응답 시간이 초과되었습니다.";
        var unconfirmed = $"! {name} 변경 결과를 확인하지 못했습니다. 키 표시를 확인해 주세요.";
        var deadline = Environment.TickCount64 + timeoutMs;
        int Remaining() => (int)Math.Max(0, deadline - Environment.TickCount64);
        var read = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var write = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = Task.Run(async () =>
        {
            if (!await gate.WaitAsync(Remaining()).ConfigureAwait(false)) return timedOut;
            var failure = $"! {name} 상태를 확인하지 못했습니다.";
            try
            {
                if (Remaining() == 0) return timedOut;
                using var endpoint = open(target);
                if (endpoint == null) return $"! {name}를 찾을 수 없습니다.";

                var muted = !endpoint.GetMute();
                read.SetResult();
                if (!await write.Task.ConfigureAwait(false)) return Changed;
                failure = $"! {name} 상태를 바꾸지 못했습니다.";
                endpoint.SetMute(muted);
                failure = $"! {name} 상태 변경을 확인하지 못했습니다.";
                if (endpoint.GetMute() != muted) return failure;
                if (target == "mic" && !muted) MicEnabled?.Invoke();
                return $"✓ {name}를 {(muted ? "껐습니다" : "켰습니다")}.";
            }
            catch (Exception error) when (EndpointError(error)) { return failure; }
            finally { gate.Release(); }
        });

        // The synchronous store hook has a short shared deadline. Its guard can read WPF state,
        // so check it on the caller's thread after the worker reads mute and before allowing a write.
        try
        {
            var first = Task.WhenAny(read.Task, operation).WaitAsync(TimeSpan.FromMilliseconds(Remaining())).GetAwaiter().GetResult();
            if (first == operation) return operation.GetAwaiter().GetResult();
            if (!current()) return Changed;
            // The guard can take time (it reads the deck file). A write is approved only inside the deadline.
            if (Remaining() == 0) return timedOut;
            write.SetResult(true);
            // The write is committed now. Report what happened, or that it is unknown, never a plain failure.
            return operation.Wait(commitTimeoutMs) ? operation.GetAwaiter().GetResult() : unconfirmed;
        }
        catch (TimeoutException) { return timedOut; }
        finally { write.TrySetResult(false); }
    }

    // Native audio calls can fail in many ways (device gone, driver errors, marshaling). None may escape a key press.
    private static bool EndpointError(Exception error) => error is not (OutOfMemoryException or StackOverflowException or AccessViolationException);

    private sealed class CoreAudioEndpoint(IAudioEndpointVolume volume) : IGeuttunDeckAudioEndpoint
    {
        private const int EndpointNotFound = unchecked((int)0x80070490);
        private const uint ClsctxAll = 0x17;

        internal static IGeuttunDeckAudioEndpoint? Open(string target)
        {
            var capture = target == "mic";
            var enumerator = (IMMDeviceEnumerator)(object)new MMDeviceEnumerator();
            try
            {
                // The Windows default devices (Sound settings' output and input), not the separate communications pair:
                // muting a different microphone than the one apps record from would leave the user's mic live.
                var hr = enumerator.GetDefaultAudioEndpoint(capture ? DataFlow.Capture : DataFlow.Render, Role.Console, out var device);
                if (hr == EndpointNotFound) return null;
                Marshal.ThrowExceptionForHR(hr);
                try
                {
                    var iid = typeof(IAudioEndpointVolume).GUID;
                    device.Activate(in iid, ClsctxAll, 0, out var volume);
                    return new CoreAudioEndpoint((IAudioEndpointVolume)volume);
                }
                finally { Marshal.ReleaseComObject(device); }
            }
            finally { Marshal.ReleaseComObject(enumerator); }
        }

        public int? Level()
        {
            volume.GetMasterVolumeLevelScalar(out var level);
            return level is >=0 and <=1 ? (int)Math.Round(level*100) : null;
        }
        public bool GetMute()
        {
            volume.GetMute(out var muted);
            return muted;
        }

        public void SetMute(bool muted) => volume.SetMute(muted, 0);

        public void Dispose() => Marshal.ReleaseComObject(volume);
    }

    private enum DataFlow { Render, Capture }
    private enum Role { Console = 0, Multimedia = 1, Communications = 2 }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private sealed class MMDeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(DataFlow flow, uint stateMask, out IDeviceCollection devices);
        [PreserveSig]
        int GetDefaultAudioEndpoint(DataFlow flow, Role role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(in Guid iid, uint clsContext, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        // Keep the preceding Windows SDK slots in order so the mute calls use the correct vtable entries.
        void RegisterControlChangeNotify(nint notify);
        void UnregisterControlChangeNotify(nint notify);
        void GetChannelCount(out uint count);
        void SetMasterVolumeLevel(float db, nint context);
        void SetMasterVolumeLevelScalar(float level, nint context);
        void GetMasterVolumeLevel(out float db);
        void GetMasterVolumeLevelScalar(out float level);
        void SetChannelVolumeLevel(uint channel, float db, nint context);
        void SetChannelVolumeLevelScalar(uint channel, float level, nint context);
        void GetChannelVolumeLevel(uint channel, out float db);
        void GetChannelVolumeLevelScalar(uint channel, out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, nint context);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }
}

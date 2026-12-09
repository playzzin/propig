using System.Net.Http;
using ProPig.Habits;

internal static class WidgetDataSafetyChecks
{
    private sealed class FixtureClock : TimeProvider
    {
        internal DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
    }

    internal static async Task Run(string directory)
    {
        await CheckMemoReplies();
        await CheckSharing(directory);
        Console.WriteLine("PASS memo close acknowledgements and PC share-off persistence, retries and account isolation.");
    }

    private static async Task CheckMemoReplies()
    {
        var timeout = TimeSpan.FromMilliseconds(30);
        var old = new MemoCloseAttempt();
        Check(!old.Reply(old.Id, null) && !old.Reply(old.Id, "unknown"), "Only an explicit known reply can settle a close.");
        Check(!await old.WaitAsync(timeout, default), "An unresponsive renderer must block close.");
        Check(!old.Reply(old.Id, "saved"), "An expired attempt cannot become successful later.");

        foreach (var status in new[] { "unchanged", "draft", "saved", "blocked" })
        {
            var current = new MemoCloseAttempt();
            Check(!current.Reply(old.Id, "saved"), "A delayed or unrelated reply cannot settle a new close.");
            Check(current.Reply(current.Id, status) && !current.Reply(current.Id, "saved"), "Only the first reply settles the attempt.");
            Check(await current.WaitAsync(timeout, default) == (status != "blocked"), "Only verified preservation authorizes close.");
        }

        var navigated = new MemoCloseAttempt();
        navigated.Cancel();
        Check(!navigated.Reply(navigated.Id, "saved") && !await navigated.WaitAsync(timeout, default),
            "Navigating away invalidates the previous renderer's proof.");
    }

    private static async Task CheckSharing(string directory)
    {
        const string first = "sharing-fixture-a", second = "sharing-fixture-b";
        var file = new WidgetSettingsFile<Choices>(Path.Combine(directory, "share-fixture.json"));
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var otherPc = Guid.NewGuid();
        var choices = file.ReadOrUpdate(() => new(), state =>
        {
            state.PcDevices[first] = new() { Id = firstId, Share = true };
            state.PcDevices[second] = new() { Id = secondId, Share = true };
        });
        PcDeviceLink Update(string account, Action<PcDeviceLink> change)
        {
            choices = file.ReadOrUpdate(() => new(), state => change(state.PcDevices[account]));
            return choices.PcDevices[account];
        }
        var copies = new HashSet<(string, Guid)> { (first, firstId), (first, otherPc), (second, secondId) };
        var calls = new List<(string, Guid, bool)>();
        PcSnapshot? published = null;
        var clock = new FixtureClock();
        var active = first;
        var online = false;
        var uploadGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource? deleteGate = null;
        async Task Send(string account, Guid device, PcSnapshot? sample, CancellationToken cancel)
        {
            calls.Add((account, device, sample == null));
            if (sample != null)
            {
                await uploadGate.Task.WaitAsync(cancel);
                copies.Add((account, device));
                published = sample;
                return;
            }
            if (deleteGate != null) await deleteGate.Task.WaitAsync(cancel);
            if (!online) throw new HttpRequestException("Fixture offline");
            copies.Remove((account, device));
        }
        PcWidgetHub Start() => new(() => active, Send, () => choices.PcDevices, Update, _ => { }, default, clock,
            sampleUsage: () => new(clock.GetUtcNow().ToUnixTimeMilliseconds(),
                [new("codex", "OK", 35, 60, null, null)], [], []));
        string? Status(PcWidgetHub hub, string account = first) => hub.DeletionStatus(account, choices.PcDevices[account]);

        using (var hub = Start())
        {
            var inflight = hub.Refresh();
            hub.ChangeSharing(first, "share-off");
            Check(calls.SequenceEqual([(first, firstId, false)]) && Status(hub) == "pending" && !choices.PcDevices[first].Share,
                "Stopping share persists before the pending delete waits for an already-started upload.");
            var timer = hub.Refresh();
            uploadGate.SetResult();
            await Task.WhenAll(inflight, timer);
            Check(calls.SequenceEqual([(first, firstId, false), (first, firstId, true)]) && Status(hub) == "failed",
                "A failed deletion must remain pending with an actionable failure and no further uploads.");
            Check(hub.ChangeSharing(first, "share-on").Length > 0 && !choices.PcDevices[first].Share,
                "Sharing can be re-enabled after the pending deletion is confirmed.");
        }

        choices = file.ReadOrUpdate(() => new());
        using var restarted = Start();
        Check(Status(restarted) == "pending" && Status(restarted, second) == null, "A restart restores only the first account's deletion intent.");
        await restarted.Refresh();
        Check(Status(restarted) == "failed", "The reconnect timer uses the same delete when the app restarts offline.");
        active = second;
        var beforeSwitch = calls.Count;
        restarted.ChangeSharing(first, "share-delete-retry");
        Check(calls.Count == beforeSwitch && Status(restarted, second) == null, "A stale request cannot delete another account's copy.");
        await restarted.Refresh();
        Check(calls.Last() == (second, secondId, false), "The new account's ordinary upload remains independent.");
        active = first;
        online = true;
        deleteGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        restarted.ChangeSharing(first, "share-delete-retry");
        Check(Status(restarted) == "deleting", "The explicit retry reports deletion in progress.");
        var beforeDuplicate = calls.Count;
        restarted.ChangeSharing(first, "share-delete-retry");
        Check(calls.Count == beforeDuplicate, "A repeated retry cannot start a second delete.");
        active = second;
        deleteGate.SetResult();
        await restarted.Refresh();
        Check(choices.PcDevices[first].Removing && Status(restarted, second) == null,
            "An acknowledgement from the previous account cannot complete the current account's operation.");
        active = first;
        clock.Now += TimeSpan.FromMinutes(2);
        await restarted.Refresh();
        Check(Status(restarted) == "complete" && calls.Last() == (first, firstId, true) &&
            !copies.Contains((first, firstId)) && copies.SetEquals([(first, otherPc), (second, secondId)]),
            "Automatic retry confirms only the destination account and device, including an already-absent copy.");
        choices = file.ReadOrUpdate(() => new());
        using var completed = Start();
        Check(Status(completed) == "complete", "A confirmed deletion survives restart.");
        completed.ChangeSharing(first, "share-on");
        Check(copies.Contains((first, firstId)) && Status(completed) == null, "A new opt-in resets the deletion status.");
        online = false;
        completed.ChangeSharing(first, "share-off");
        Check(Status(completed) == "failed", "A later opt-out records its own failure.");
        online = true;
        completed.ChangeSharing(first, "share-delete-retry");
        Check(Status(completed) == "complete" && !copies.Contains((first, firstId)),
            "A successful manual retry confirms removal for the active account.");

        var beforePreferences = calls.Count;
        var saved = await completed.Execute("pc-personalize/010/Studio%20%2F%20PC", null, first);
        Check(saved.Contains("저장") && calls.Count == beforePreferences && choices.PcDevices[first] is
            { Alias: "Studio / PC", ShareItems: { System: false, Usage: true, Mirabox: false } },
            "Saving a PC alias and selection while sharing is off cannot upload data.");
        Check((await completed.Execute("pc-personalize/111/wrong", null, second)).Contains("연결") &&
            (await completed.Execute("pc-personalize/invalid/bad", null, first)).Contains("확인") &&
            (await completed.Execute("pc-personalize/111/private%0Atext", null, first)).Contains("확인") &&
            choices.PcDevices[second].ShareItems == null, "Invalid or stale requests cannot change sharing preferences.");
        completed.ChangeSharing(first, "share-on");
        Check(published is { Alias: "Studio / PC", SharedItems: { System: false, Usage: true, Mirabox: false },
            System: { CpuName: null, GpuName: null, Cpu: null, Ram: null, Drives.Length: 0, Hardware: null, Network: null },
            Sensors: null, Mirabox: null }, "The upload contains the alias and only selected measurement categories.");
        Check(PcWidgetWindows.FromCommandLine([$"propig-widgets:press/{firstId:N}/1/0"]) == null,
            "A link from an older web copy cannot run a MiraBox key after MiraBox sharing is turned off.");
        choices = file.ReadOrUpdate(() => new());
        var builtIn = PcDockLayout.Read(new() { HiddenDock = ["chrome"] });
        Check(builtIn.Any(row => row.Item.Id == "chrome" && !row.Visible) && builtIn[0].Item.Id == "chatgpt",
            "Old hidden lists retain their visibility and default ordering.");
        var customDock = new PcDockCustom(Guid.NewGuid().ToString("N"), "Dock fixture", "web", "https://example.invalid/private-dock-target");
        Update(first, link => { link.HiddenDock = ["chrome"]; link.CustomDock = [customDock]; link.DockOrder = [customDock.Id, "gemini"]; });
        choices = file.ReadOrUpdate(() => new());
        Check(completed.Dock(first).Take(2).Select(item => item.Id).SequenceEqual([customDock.Id, "gemini"]) &&
            !completed.Dock(first).Any(item => item.Id == "chrome") && !completed.Dock(second).Any(item => item.Id == customDock.Id),
            "Custom order and visibility remain isolated to their account after reload.");
        Check(!System.Text.Json.JsonSerializer.Serialize(completed.Read(first, includeHardware: false, includeDock: true), PcWidgetSampler.Json)
                .Contains("private-dock-target") && !PcDockLayout.CanAdd("web", "javascript:alert(1)") &&
            !PcDockLayout.CanAdd("web", "https://user:secret@example.invalid") && PcDockLayout.CanAdd("folder", directory),
            "The bridge has display metadata only and custom targets use bounded validated types.");
        Check((await completed.ExecuteDock(customDock.Id, null, second, () => true, localOnly: false)).Contains("계정") &&
            (await completed.ExecuteDock(customDock.Id, null, first, () => true, localOnly: true)).Contains("온라인") &&
            (await completed.ExecuteDock("chrome", null, first, () => true, localOnly: false)).Contains("찾을 수 없"),
            "Retired, hidden, and offline-only scopes restrict what the renderer can dispatch.");
        Check(choices.PcDevices[first] is { Alias: "Studio / PC", ShareItems.System: false } &&
            choices.PcDevices[second] is { Alias: null, ShareItems: null }, "PC preferences persist per account.");
    }
}

namespace ProPig.Habits;

internal static partial class PcMiraBoxDevice
{
    internal sealed partial class Reader
    {
        private sealed record SwipeRoute(Selection Device, PcLocalMiraLocation From, string Mode, bool Sync,
            PcLocalMiraLocation? Previous, PcLocalMiraLocation? Next);
        private sealed record SwipeOffer(string Id, long At, SwipeRoute Route);
        private SwipeOffer? swipeOffer;

        private static string SlideMode(string ini, Selection device)
        {
            var unit = device.Model.Replace("[", "").Replace("]", "").Replace(" ", "") + device.Serial;
            string? Option(string key) => Setting(ini, unit, key) ?? Setting(ini, "MBoxN4", key);
            if (!bool.TryParse(Option("enableTouchBarMode"), out var controlBar)) return "unknown";
            if (controlBar) return "control-bar";
            if (!bool.TryParse(Option("enableTouchSlide"), out var enabled)) return "unknown";
            if (!enabled) return "disabled";
            // Qt QSettings escapes the '+' separators in the setting specific to this N4.
            return Setting(ini, $"MBoxN4%2B{device.Serial}%2B", "SlideSwitchMode") switch
            {
                "0" => "scene", "1" => "page", _ => "unknown"
            };
        }

        private PcLocalMiraSwipe? PrepareSwipe(Selection device, string ini, PcMiraBoxPreferences? settings,
            LocalProfile? profile, string? page, PcLocalMiraLocation? active, bool ready)
        {
            if (family != MiraBoxFamily.N4 || device.Serial == null) return null;
            var mode = SlideMode(ini, device);
            var source = profile?.Location(page);
            if (!ready || source == null || settings == null || mode is not ("scene" or "page") ||
                settings.SyncDevice && (syncOffer == null || source != active))
            {
                swipeOffer = null;
                return new(mode, null);
            }

            PcLocalMiraLocation? Adjacent(int step)
            {
                if (mode == "page")
                {
                    var pages = profile!.PageIds;
                    var index = Array.IndexOf(pages, page);
                    return pages.Length < 2 ? null : profile.Location(pages[(index + step + pages.Length) % pages.Length]);
                }
                if (catalogue.Length < 2) return null;
                var scene = Array.IndexOf(catalogue, profile!);
                var target = catalogue[(scene + step + catalogue.Length) % catalogue.Length];
                return settings.SyncDevice ? target.Location(target.Current) : new(target.Record.Id, target.Record.PreferredPageId);
            }

            var route = new SwipeRoute(device, source, mode, settings.SyncDevice, Adjacent(-1), Adjacent(1));
            var token = swipeOffer?.Route == route ? swipeOffer.Id : Guid.NewGuid().ToString("N");
            swipeOffer = new(token, Ticks(), route);
            return new(mode, token);
        }

        internal Task<string> SwipeLocal(string token, string direction, Func<bool> current)
        {
            if (!current() || direction is not ("next" or "previous")) return Task.FromResult(SyncChanged);
            SwipeRoute route;
            PcLocalMiraLocation? target;
            string? syncId;
            lock (gate)
            {
                if (swipeOffer is not { } offer || offer.Id != token || Ticks() - offer.At > 15_000)
                    return Task.FromResult(SyncChanged);
                // Re-read the vendor setting, selection, ordered neighbours and consent at gesture release.
                var fresh = ReadLocalView(includeArt: false, allowSpecial: true);
                if (fresh.Swipe?.Revision != token) return Task.FromResult(SyncChanged);
                route = offer.Route;
                target = direction == "next" ? route.Next : route.Previous;
                swipeOffer = null;
                if (target == null)
                    return Task.FromResult(route.Mode == "scene" ? "이 N4에는 전환할 다른 장면이 없습니다." : "이 장면에는 전환할 다른 페이지가 없습니다.");
                if (!route.Sync)
                    return Task.FromResult(BrowseLocalPage(target.ProfileId, target.PageId));
                syncId = fresh.SyncRevision;
            }
            bool StillEnabled()
            {
                if (!current() || preferences?.Read().SyncDevice != true) return false;
                try
                {
                    var device = ReadSelection(root, true, MiraBoxFamily.N4, out var ini);
                    return route.Device.SameDevice(device) && SlideMode(ini, route.Device) == route.Mode;
                }
                catch (Exception e) when (Unavailable(e)) { return false; }
            }
            return syncId == null ? Task.FromResult(SyncChanged) : SyncLocalPage(syncId, target.ProfileId, target.PageId, StillEnabled);
        }
    }
}

using System.Globalization;

namespace ProPig.Habits;

internal static class NativeUsageModel
{
    internal static readonly (string Id, string Name, string Note)[] Providers =
        [("codex", "Codex · GPT", "ChatGPT 계정의 Codex 한도"),
            ("claude", "Claude Code", "Claude Code 계정 한도"),
            ("antigravity", "Gemini · Antigravity", "Antigravity의 Gemini 모델 그룹 한도")];

    private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");
    // Older readings are dimmed with their age; after six hours they are no longer shown as limits.
    internal static readonly TimeSpan DimAfter = TimeSpan.FromMinutes(10);
    internal static readonly TimeSpan MaxAge = TimeSpan.FromMilliseconds(PcAiUsage.MaxAgeMs);
    internal static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(4);

    internal enum Level { Normal, Warning, Danger }

    internal static PcProvider? Current(PcProvider? provider, DateTimeOffset now)
    {
        if (provider == null) return null;
        if (provider.Id == "claude" && provider.AuthStatus == "signed-out")
            return provider with { Status = "LOGIN", Plan = null, Short = null, Weekly = null, ShortReset = null, WeeklyReset = null, Limits = null };
        if (provider.Status is not ("OK" or "NONE")) return provider;
        var observed = Time(provider.MeasuredAt);
        if (observed is { } measured && (now - measured > MaxAge || measured > now.AddMinutes(1)))
            return provider with { Status = "STALE", MeasuredAt = measured > now.AddMinutes(1) ? null : provider.MeasuredAt,
                Short = null, Weekly = null, ShortReset = null, WeeklyReset = null, Limits = null, Plan = null };
        if (provider.Status == "NONE") return provider;
        // A window whose reset passed has reset: it is shown as unused (and marked) until the next reading.
        var shortExpired = Time(provider.ShortReset) <= now;
        var weeklyExpired = Time(provider.WeeklyReset) <= now;
        return provider with
        {
            Short = shortExpired ? 100 : provider.Short, ShortReset = shortExpired ? null : provider.ShortReset,
            Weekly = weeklyExpired ? 100 : provider.Weekly, WeeklyReset = weeklyExpired ? null : provider.WeeklyReset,
            Limits = Windows(provider).Select(limit => Time(limit.ResetsAt) <= now
                ? limit with { Remaining = 100, ResetsAt = null, Eta = null, Expired = true } : limit).ToArray()
        };
    }

    // The provider's windows: the detailed list, or the classic 5-hour and weekly pair.
    internal static PcLimit[] Windows(PcProvider provider)
    {
        if (provider.Limits is { } limits) return limits;
        var list = new List<PcLimit>();
        if (provider.Short is double s) list.Add(new("5h", s, provider.ShortReset, 300));
        if (provider.Weekly is double w) list.Add(new("7d", w, provider.WeeklyReset, 10080));
        return list.ToArray();
    }

    internal static string Label(string providerId, PcLimit limit)
    {
        var span = limit.Minutes switch
        {
            300 => "5시간",
            10080 => limit.Model == null && providerId is "codex" or "claude" ? "7일" : "주간",
            int m and > 0 when m % 1440 == 0 => $"{m / 1440}일",
            int m and > 0 => $"{Math.Max(1, m / 60)}시간",
            _ => limit.Id
        };
        return (limit.Model == null ? span : limit.Model + " " + span) + " 잔여";
    }

    // Warning: 80% used or running out within an hour. Danger: 95% used or within ten minutes.
    internal static Level Severity(PcLimit limit, DateTimeOffset now)
    {
        if (limit.Expired) return Level.Normal;
        var used = 100 - limit.Remaining;
        var minutes = Time(limit.Eta) is { } eta ? (eta - now).TotalMinutes : double.MaxValue;
        if (used >= 95 || minutes <= 10) return Level.Danger;
        return used >= 80 || minutes <= 60 ? Level.Warning : Level.Normal;
    }

    internal static string Exhaustion(PcLimit limit, DateTimeOffset now)
    {
        if (limit.Expired || Time(limit.Eta) is not { } eta || eta <= now) return "";
        var local = eta.ToLocalTime();
        var format = local.Date == now.ToLocalTime().Date ? "HH:mm" : "MM-dd HH:mm";
        return local.ToString(format, Korean) + " 소진 예상";
    }

    internal static bool Dimmed(PcProvider? provider, DateTimeOffset now) =>
        Time(provider?.MeasuredAt) is { } observed && now - observed > DimAfter && observed <= now.AddMinutes(1);

    internal static string State(string id, PcProvider? provider) => provider?.Status switch
    {
        "OK" => "조회 완료", "WAIT" => id == "claude" ? "확인 중" : "조회 중", "BUSY" => "조회 제한",
        "LOGIN" => "로그인 필요", "INSTALL" => "CLI 설치 필요", "SETUP" => id == "claude" ? "자동 확인 꺼짐" : "상태줄 연결 필요",
        "IDE" => "IDE에서 직접 기록 가능", "NONE" => "한도 미제공", "ERROR" => "조회 실패",
        "MANUAL" => "직접 입력", "STALE" => id == "claude" ? "갱신 대기" : "최근 사용량 대기",
        null => "수집 전", _ => "상태 미확인"
    };

    internal static string Guidance(string id, PcProvider? provider)
    {
        if (id == "claude" && provider != null)
        {
            var guidance = provider switch
            {
                { AuthStatus: "signed-out", Status: not "OK" } => "측정할 PC의 Claude Code에 로그인한 뒤 작업을 실행해 주세요.",
                { Status: "OK", Source: "api-expired" } => "Claude Code 로그인 토큰이 만료되어 마지막 값을 보여 줍니다. Claude Code를 한 번 실행하면 갱신됩니다.",
                { Status: "WAIT" } => "Claude Code 계정 한도를 확인하는 중입니다.",
                { Status: "SETUP" } => "이 PC 연결 설정에서 ‘Claude Code 자동 확인 켜기’를 눌러 주세요. 이 PC의 Claude Code 로그인으로 Anthropic에서 한도를 읽습니다.",
                { Status: "STALE" } => "Claude Code를 한 번 실행하면 로그인이 갱신되어 한도를 다시 읽습니다.",
                { Status: "LOGIN" } => "이 PC에서 Claude Code 로그인 정보를 찾지 못했습니다. Claude Code에서 로그인해 주세요.",
                { Status: "NONE" } => "Anthropic이 알려 준 계정 한도가 없습니다.",
                _ => null
            };
            if (guidance != null) return guidance;
        }
        var cli = id switch { "codex" => "Codex CLI", "claude" => "Claude Code", _ => "Antigravity CLI" };
        return provider?.Status switch
        {
            "OK" or "MANUAL" => Windows(provider).Length == 0 ? "표시할 잔여 한도가 없습니다." : "",
            "INSTALL" => $"이 PC에 {cli}를 설치하고 로그인해 주세요.",
            "LOGIN" => $"{cli}에서 로그인해 주세요.",
            "SETUP" => $"이 PC 연결 설정에서 {cli} 상태줄을 연결해 주세요.",
            "IDE" => "IDE에서 확인한 잔여량을 사용량 직접 기록에 입력해 주세요.",
            "NONE" => $"{cli}에서 잔여 한도를 확인해 주세요.",
            "BUSY" => "조회가 제한되었습니다. 잠시 뒤 다시 확인해 주세요.",
            "WAIT" or "STALE" => id == "codex" ? "최신 한도를 기다리는 중입니다. Codex를 사용하면 기록에서 바로 갱신됩니다."
                : $"연결한 {cli}에서 작업을 실행하면 상태줄의 한도가 갱신됩니다.",
            null => "이 PC에서 사용량을 수집하는 중입니다.",
            _ => $"{cli} 실행 상태와 이 PC의 연결을 확인해 주세요."
        };
    }

    internal static string Source(PcProvider? provider) => provider?.Source switch
    {
        "api" or "api-expired" => "Anthropic 계정 한도 · 자동 확인",
        "app" => "Codex 계정 한도",
        "log" => "이 PC의 Codex 기록",
        null when provider?.Id == "claude" => "Claude Code 상태줄에서 수집",
        "statusline" when provider?.Id == "claude" => "Claude Code 상태줄에서 수집",
        "statusline" or null when provider?.Id == "antigravity" => "Antigravity CLI 상태줄에서 수집",
        _ => ""
    };

    internal static string ClaudeAuth(string? value) => value switch
    {
        "connected" => "CLI 로그인 확인됨", "signed-out" => "CLI 로그아웃 상태", "unavailable" => "CLI 로그인 상태 미확인",
        "checking" => "CLI 로그인 확인 중", _ => ""
    };

    internal static string Ago(DateTimeOffset observed, DateTimeOffset now)
    {
        var minutes = Math.Max(0, (long)Math.Floor((now - observed).TotalMinutes));
        return minutes >= 60 ? $"{minutes / 60}시간 {minutes % 60}분 전" : $"{minutes}분 전";
    }

    internal static string Stamp(long? value, DateTimeOffset now)
    {
        if (Time(value) is not { } observed || observed > now.AddMinutes(1)) return "";
        if (now - observed > MaxAge) return "이전 측정 " + LocalTime(observed);
        return now - observed > DimAfter ? Ago(observed, now) + " 측정" : "측정 " + LocalTime(observed);
    }

    // Time left until a reset: whole days from two days on, otherwise hours and minutes.
    internal static string Reset(long? value, DateTimeOffset now, bool expired = false)
    {
        if (expired) return "초기화됨 · 다음 측정 대기";
        if (Time(value) is not { } reset) return "";
        var remaining = (long)Math.Ceiling((reset - now).TotalMinutes);
        if (remaining <= 0) return "초기화됨 · 다음 측정 대기";
        var until = remaining >= 2880 ? $"{remaining / 1440}일"
            : remaining >= 60 ? $"{remaining / 60}시간 {remaining % 60}분" : $"{remaining}분";
        return $"{until} 후 초기화";
    }

    internal static string ResetClock(long? value, DateTimeOffset now, bool expired = false)
    {
        var relative = Reset(value, now, expired);
        return Time(value) is { } reset ? "초기화 " + LocalTime(reset) + "  ·  " + relative
            : relative.Length > 0 ? relative : "초기화 시각 미제공";
    }

    internal static string SampleStamp(PcProvider? provider, DateTimeOffset now)
    {
        if (Time(provider?.MeasuredAt) is not { } observed || observed > now.AddMinutes(1) || provider?.AuthStatus == "signed-out")
            return "마지막 측정 없음";
        var stamp = Stamp(provider?.MeasuredAt, now);
        return now - observed > MaxAge ? stamp : "마지막 측정 " + LocalTime(observed) +
            (now - observed > DimAfter ? "  ·  " + Ago(observed, now) : "");
    }

    internal static string Pace(PcProvider provider, long? updated, DateTimeOffset now)
    {
        if (provider.Id == "antigravity" || provider.Weekly is not double weekly ||
            Time(provider.WeeklyReset) is not { } reset || reset <= now ||
            Time(provider.MeasuredAt ?? (provider.Id == "codex" ? updated : null)) is not { } observed || reset <= observed) return "";
        var days = (reset - observed).TotalDays;
        var amount = Format(weekly * Math.Min(1, 1 / days)) + "%p";
        return days < 1 ? $"초기화까지 사용 가능 {amount}" : $"측정 시점 기준 하루 약 {amount} 사용 가능";
    }

    // Today's usage from this PC's logs, priced at public API list prices (not what a subscription bills).
    internal static string Spend(PcSpend? today)
    {
        if (today == null) return "";
        var text = today.Cost is double cost
            ? "오늘 $" + cost.ToString(cost >= 100 ? "N0" : "N2", CultureInfo.InvariantCulture) + " · 가중 토큰 " + Tokens(today.Tokens) + " (API 정가 환산)"
            : "오늘 가중 토큰 " + Tokens(today.Tokens) + " · 단가를 모르는 모델이라 금액 없음";
        if (today.Cost != null && today.Unpriced > 0) text += " · 단가 미상 " + Tokens(today.Unpriced) + " 토큰 제외";
        return text;
    }

    internal static string Format(double number) => number.ToString("0.#", Korean);
    internal static string Tokens(long number) => number.ToString("N0", Korean);
    private static string LocalTime(DateTimeOffset value) => value.ToLocalTime().ToString("MM-dd HH:mm", Korean);
    internal static DateTimeOffset? Time(long? value) => value is >= 1_000_000_000_000 and <= 4_102_444_800_000
        ? DateTimeOffset.FromUnixTimeMilliseconds(value.Value) : null;
}

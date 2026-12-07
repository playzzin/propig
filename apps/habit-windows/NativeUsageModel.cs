using System.Globalization;

namespace ProPig.Habits;

internal static class NativeUsageModel
{
    internal static readonly (string Id, string Name, string Note)[] Providers =
        [("codex", "Codex · GPT", "ChatGPT 계정의 Codex 한도"),
            ("claude", "Claude Code", "Claude Code 계정 한도"),
            ("antigravity", "Gemini · Antigravity", "Antigravity의 Gemini 모델 그룹 한도")];

    private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");
    private static readonly TimeSpan Freshness = TimeSpan.FromMinutes(15);
    internal static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(4);

    internal static PcProvider? Current(PcProvider? provider, DateTimeOffset now)
    {
        if (provider == null) return null;
        if (provider.Id == "claude" && provider.AuthStatus == "signed-out")
            return provider with { Status = "LOGIN", Plan = null, Short = null, Weekly = null, ShortReset = null, WeeklyReset = null, Limits = null };
        if (provider.Status is not ("OK" or "NONE")) return provider;
        var observed = Time(provider.MeasuredAt);
        if (observed is { } measured && (now - measured > Freshness || measured > now.AddMinutes(1)))
            return provider with { Status = "STALE", MeasuredAt = measured > now.AddMinutes(1) ? null : provider.MeasuredAt,
                Short = null, Weekly = null, Limits = null, Plan = null };
        if (provider.Status == "NONE") return provider;
        var active = Windows(provider).Where(limit => !(Time(limit.ResetsAt) <= now)).ToArray();
        return provider with { Limits = active,
            Short = active.FirstOrDefault(limit => limit.Id == "5h")?.Remaining,
            Weekly = active.FirstOrDefault(limit => limit.Id == "7d")?.Remaining,
            Status = active.Length == 0 ? "STALE" : "OK" };
    }

    internal static PcLimit[] Windows(PcProvider provider)
    {
        if (provider.Limits != null) return provider.Limits;
        var windows = new List<PcLimit>();
        if (provider.Short is double shortValue) windows.Add(new("5h", shortValue, provider.ShortReset, 300));
        if (provider.Weekly is double weekly) windows.Add(new("7d", weekly, provider.WeeklyReset, 10_080));
        return windows.ToArray();
    }

    internal static string LimitLabel(string provider, PcLimit limit) => (limit.Minutes switch
    {
        10_080 => provider == "claude" ? "7일" : "주간",
        int minutes when minutes % 1440 == 0 => $"{minutes / 1440}일",
        int minutes when minutes % 60 == 0 => $"{minutes / 60}시간",
        int minutes => $"{minutes}분",
        _ => "계정"
    }) + " 잔여";

    internal static string State(string id, PcProvider? provider) => provider?.Status switch
    {
        "OK" => "조회 완료", "WAIT" => id == "claude" ? "수집 대기" : "조회 중", "BUSY" => "조회 제한",
        "LOGIN" => "로그인 필요", "INSTALL" => "CLI 설치 필요", "SETUP" => "상태줄 연결 필요",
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
                { Status: "WAIT" } => "Claude Code의 다음 응답이 끝나면 상태줄에서 계정 한도를 받습니다.",
                { Status: "SETUP" } => "이 PC 연결 설정에서 Claude Code 상태줄을 연결해 주세요. 기존 상태줄을 사용 중이면 연결 버튼에서 함께 사용하는 방법을 확인할 수 있습니다.",
                { Status: "STALE" } => "새 한도를 받으려면 연결한 Claude Code에서 작업을 실행해 주세요.",
                { Status: "NONE" } => "Claude Code 상태줄에서 제공한 계정 한도가 없습니다.",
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
            "WAIT" or "STALE" => id == "codex" ? "최신 한도를 기다리는 중입니다. Codex CLI 로그인을 확인해 주세요."
                : $"연결한 {cli}에서 작업을 실행하면 상태줄의 한도가 갱신됩니다.",
            null => "이 PC에서 사용량을 수집하는 중입니다.",
            _ => $"{cli} 실행 상태와 이 PC의 연결을 확인해 주세요."
        };
    }

    internal static string ClaudeAuth(string? value) => value switch
    {
        "connected" => "CLI 로그인 확인됨", "signed-out" => "CLI 로그아웃 상태", "unavailable" => "CLI 로그인 상태 미확인",
        "checking" => "CLI 로그인 확인 중", _ => ""
    };

    internal static string Stamp(long? value, DateTimeOffset now)
    {
        if (Time(value) is not { } observed || observed > now.AddMinutes(1)) return "";
        var prefix = now - observed > Freshness ? "이전 측정" : "측정";
        return prefix + " " + LocalTime(observed);
    }

    internal static string Reset(long? value, DateTimeOffset now)
    {
        if (Time(value) is not { } reset) return "";
        var remaining = (long)Math.Ceiling((reset - now).TotalMinutes);
        if (remaining <= 0) return LocalTime(reset) + " 초기화 시각 지남";
        var until = remaining >= 1440 ? $"{remaining / 1440}일 {remaining / 60 % 24}시간"
            : remaining >= 60 ? $"{remaining / 60}시간 {remaining % 60}분" : $"{remaining}분";
        return $"{LocalTime(reset)} 초기화 · {until} 후";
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

    internal static string Format(double number) => number.ToString("0.#", Korean);
    internal static string Tokens(long number) => number.ToString("N0", Korean);
    private static string LocalTime(DateTimeOffset value) => value.ToLocalTime().ToString("MM-dd HH:mm", Korean);
    private static DateTimeOffset? Time(long? value) => value is >= 1_000_000_000_000 and <= 4_102_444_800_000
        ? DateTimeOffset.FromUnixTimeMilliseconds(value.Value) : null;
}

using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ProPig.Habits;

internal sealed class NativeInternetSpeed : StackPanel
{
    private static readonly HttpClient Http = new(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false });
    private readonly TextBlock result = new() { Text = "Cloudflare · 측정할 때 최대 16 MB를 사용합니다.", TextWrapping = TextWrapping.Wrap };
    private readonly Button measure = new() { Content = "속도 측정", HorizontalAlignment = HorizontalAlignment.Left };
    private CancellationTokenSource? active;

    internal NativeInternetSpeed()
    {
        measure.Style = (Style)FindResource("HabitButton");
        AutomationProperties.SetLiveSetting(result, System.Windows.Automation.AutomationLiveSetting.Polite);
        Children.Add(result);
        Children.Add(measure);
        measure.Click += async (_, _) =>
        {
            if (active != null) { Cancel(); return; }
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            active = deadline;
            measure.Content = "측정 취소";
            try
            {
                result.Text = "다운로드 측정 중…";
                await Transfer(false, 0, deadline.Token);
                var down = await Measure(false, deadline.Token);
                result.Text = $"다운로드 {down:0.#} Mbps · 업로드 측정 중…";
                var up = await Measure(true, deadline.Token);
                result.Text = $"다운로드 {down:0.#} Mbps · 업로드 {up:0.#} Mbps";
            }
            catch (OperationCanceledException) { result.Text = "측정이 중단되었습니다. 다시 측정할 수 있습니다."; }
            catch (Exception e) when (e is IOException or HttpRequestException)
            { result.Text = "측정 서버에 연결하지 못했습니다. 인터넷 연결 후 다시 측정하세요."; }
            finally { active = null; measure.Content = "다시 측정"; }
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) Cancel(); };
    }

    internal void Cancel() => active?.Cancel();

    private static async Task<double> Measure(bool upload, CancellationToken token)
    {
        double rate = 0;
        foreach (var bytes in new[] { 100_000, 900_000, 7_000_000 })
        {
            var elapsed = await Transfer(upload, bytes, token);
            rate = bytes * 8 / Math.Max(.001, elapsed) / 1000;
            if (elapsed >= 750) break;
        }
        return rate;
    }

    private static async Task<double> Transfer(bool upload, int size, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        using var request = new HttpRequestMessage(upload ? HttpMethod.Post : HttpMethod.Get, upload
            ? "https://speed.cloudflare.com/__up" : "https://speed.cloudflare.com/__down?bytes=" + size);
        request.Headers.CacheControl = new() { NoCache = true };
        if (upload) request.Content = new ByteArrayContent(RandomNumberGenerator.GetBytes(size));
        var clock = Stopwatch.StartNew();
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (!upload)
        {
            using var body = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            var buffer = new byte[16_384];
            var received = 0;
            while (received <= size)
            {
                var count = await body.ReadAsync(buffer, deadline.Token).ConfigureAwait(false);
                if (count == 0) break;
                received += count;
            }
            if (received != size) throw new IOException("Unexpected download length.");
        }
        return clock.Elapsed.TotalMilliseconds;
    }
}

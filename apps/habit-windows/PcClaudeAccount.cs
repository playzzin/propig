using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace ProPig.Habits;

internal static class PcClaudeAccount
{
    internal static ProcessStartInfo? FindCli()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var executable = PcAiUsage.FindInPath("claude.exe") ?? Path.Combine(home, ".local", "bin", "claude.exe");
        if (File.Exists(executable)) return new ProcessStartInfo(executable);
        var shim = PcAiUsage.FindInPath("claude.cmd");
        if (shim == null) return null;
        var package = Path.Combine(Path.GetDirectoryName(shim)!, "node_modules", "@anthropic-ai", "claude-code");
        var script = Path.Combine(package, "cli.js");
        var node = PcAiUsage.FindInPath("node.exe");
        return File.Exists(script) && node != null ? new ProcessStartInfo(node) { ArgumentList = { script } } : null;
    }

    internal static string ParseLogin(JsonElement value) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty("loggedIn", out var login)
            ? login.ValueKind switch { JsonValueKind.True => "connected", JsonValueKind.False => "signed-out", _ => "unavailable" }
            : "unavailable";

    internal sealed record Login(string Status, string? Plan = null);

    internal static Login ParseAccount(JsonElement value)
    {
        var status = ParseLogin(value);
        return new(status, status == "connected" ? PcUsagePlans.Claude(value) : null);
    }

    internal static async Task<string> Read(CancellationToken cancel) => (await ReadAccount(cancel).ConfigureAwait(false)).Status;

    internal static async Task<Login> ReadAccount(CancellationToken cancel)
    {
        var start = FindCli();
        if (start == null) return new("unavailable");
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        start.WorkingDirectory = Environment.SystemDirectory;
        start.RedirectStandardOutput = start.RedirectStandardError = start.RedirectStandardInput = true;
        foreach (var arg in new[] { "auth", "status", "--json" }) start.ArgumentList.Add(arg);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        using var process = new Process { StartInfo = start };
        Task? drainError = null;
        try
        {
            if (!process.Start()) return new("unavailable");
            process.StandardInput.Close();
            drainError = process.StandardError.BaseStream.CopyToAsync(Stream.Null, deadline.Token);
            var buffer = new byte[16 * 1024];
            var count = await process.StandardOutput.BaseStream.ReadAtLeastAsync(buffer, buffer.Length,
                throwOnEndOfStream: false, cancellationToken: deadline.Token).ConfigureAwait(false);
            if (count == buffer.Length) return new("unavailable");
            using var json = JsonDocument.Parse(buffer.AsMemory(0, count), new JsonDocumentOptions { MaxDepth = 8 });
            await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
            // Some CLI versions exit non-zero for a signed-out account and still return valid status JSON.
            return ParseAccount(json.RootElement);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or
            OperationCanceledException or Win32Exception or JsonException) { return new("unavailable"); }
        finally
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (Exception error) when (error is Win32Exception or InvalidOperationException or NotSupportedException) { }
            if (drainError != null)
            {
                try { await drainError.ConfigureAwait(false); }
                catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException) { }
            }
        }
    }
}

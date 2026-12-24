using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

// Keep only short, named metadata on the local display. Never fall back to a
// prompt, conversation preview, command, environment variable or complete path.
internal static partial class TaskLabels
{
    [GeneratedRegex(@"(?i)(?:[\\/<>@=]|(?:^|\s)(?:bearer|password|authorization|cookie|secret|token|api[_ -]?key|비밀번호|인증키|인증번호)\b|\bsk-[\w-]+|gh[pousr]_|github_pat_|AIza|[a-z0-9_+-]{32,}|\d{7,}|\p{C})",RegexOptions.CultureInvariant)]
    private static partial Regex Unsafe();

    [GeneratedRegex(@"^run-[a-zA-Z0-9]{6}$",RegexOptions.CultureInvariant)]
    private static partial Regex ScratchRun();

    internal static string IdeFolder(string caption)
    {
        // The IDE appends its product name to the active workspace. Never
        // publish the raw caption, document name, drive or arbitrary path.
        var parts=caption.Split(" - ",StringSplitOptions.TrimEntries);
        if(parts.Length<2||parts[^1] is not ("Antigravity IDE" or "Antigravity"))return "";
        string folder=parts[^2];
        if(folder is "Welcome" or "시작" or "Untitled" or "설정" or "Settings" ||
           folder.IndexOfAny(Path.GetInvalidFileNameChars())>=0||Path.HasExtension(folder))return "";
        return Project(folder);
    }

    internal static string Title(string? value, int limit=48)
    {
        if(string.IsNullOrWhiteSpace(value)||value.Length>120||Unsafe().IsMatch(value))return "";
        string label=value.Trim();
        var boundaries=StringInfo.ParseCombiningCharacters(label);
        return boundaries.Length<=limit?label:label[..boundaries[limit]]+"…";
    }

    internal static string Project(string? cwd)
    {
        if(string.IsNullOrWhiteSpace(cwd)||cwd.Length>4096)return "";
        string leaf=Path.GetFileName(Path.TrimEndingDirectorySeparator(cwd));
        if(leaf.Equals(Environment.UserName,StringComparison.OrdinalIgnoreCase)||
           leaf.Equals("temp",StringComparison.OrdinalIgnoreCase)||leaf.Equals("tmp",StringComparison.OrdinalIgnoreCase)||
           leaf is "." or ".." or "Users" or "Desktop" or "Documents" or "Downloads" or "System32" or "Windows")return "";
        return Title(leaf,26);
    }

    internal static string Workspace(string? uris)
    {
        if(string.IsNullOrWhiteSpace(uris)||uris.Length>8192)return "";
        try{
            foreach(string? value in JsonSerializer.Deserialize<string[]>(uris)??[])
                if(Uri.TryCreate(value,UriKind.Absolute,out var uri)&&uri.IsFile&&!uri.IsUnc&&
                   Project(uri.LocalPath) is { Length:>0 } project&&!ScratchRun().IsMatch(project))return project;
        }catch(JsonException){}
        return "";
    }

    // Classify only typed event/tool headers. Do not infer completion or a test
    // result from text. An opaque tool wrapper is simply "도구 실행 중".
    internal static string Phase(ReadOnlySpan<byte> head)
    {
        if(!head.StartsWith("{\"timestamp\":"u8)||head.IndexOf("\"type\":\"response_item\""u8)<0)return "";
        try{
            var r=new Utf8JsonReader(head,false,default);
            bool response=false,tool=false;
            while(r.Read()){
                if(r.TokenType!=JsonTokenType.PropertyName)continue;
                if(r.CurrentDepth==1&&r.ValueTextEquals("type"u8)){
                    if(!r.Read()||!r.ValueTextEquals("response_item"u8))return "";
                    response=true;
                }else if(response&&r.CurrentDepth==1&&r.ValueTextEquals("payload"u8)){
                    if(!r.Read()||r.TokenType!=JsonTokenType.StartObject||!r.Read()||!r.ValueTextEquals("type"u8)||!r.Read())return "";
                    if(r.ValueTextEquals("reasoning"u8))return "analysis";
                    tool=r.ValueTextEquals("function_call"u8)||r.ValueTextEquals("custom_tool_call"u8);
                    if(!tool)return "";
                }else if(tool&&r.CurrentDepth==2&&r.ValueTextEquals("name"u8)&&r.Read()){
                    return r.GetString() switch {
                        "apply_patch" or "write_file" or "edit_file"=>"edit",
                        "run_tests" or "test"=>"test",
                        "build" or "compile"=>"build",
                        "search" or "read_file" or "find" or "open" or "view_image"=>"review",
                        _=>"tool"
                    };
                }
            }
        }catch(Exception ex)when(ex is JsonException or InvalidOperationException){}
        return "";
    }
}

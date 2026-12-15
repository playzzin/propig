using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using static ProPig.Habits.LauncherTools;

namespace ProPig.Habits;

internal sealed record HomeReading(string Entity,string State,DateTimeOffset Checked);
internal sealed record HomeSettings(string Endpoint,string[] Allowed)
{
    internal Uri Base()
    {
        if(!Uri.TryCreate(Endpoint,UriKind.Absolute,out var url) || url.Scheme!="https" && !(url.Scheme=="http" && url.IsLoopback) ||
            url.UserInfo!="" || url.PathAndQuery!="/" || url.Fragment!="" || Allowed is not { Length:>0 and <=16 } ||
            Allowed.Any(id=>id==null || !Regex.IsMatch(id,@"\A(?:light|sensor|binary_sensor|switch)\.[a-z0-9_]{1,90}\z")))
            throw new ArgumentException("HTTPS 서버 주소와 허용할 장치 ID를 확인하세요. 최대 16개입니다.");
        return url;
    }
    internal async Task<HomeReading> Query(HttpClient client,string id,string token,CancellationToken stop)
    {
        var root=Base();
        if(!Allowed.Contains(id) || token.Length==0)
            throw new InvalidOperationException("등록한 장치와 토큰을 확인하세요.");
        using var request=new HttpRequestMessage(HttpMethod.Get,new Uri(root,"api/states/"+id));
        request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
        using var response=await client.SendAsync(request,stop);
        response.EnsureSuccessStatusCode();
        using var document=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(stop));
        if(!document.RootElement.TryGetProperty("entity_id",out var entity) || entity.GetString()!=id ||
            !document.RootElement.TryGetProperty("state",out var state) || state.GetString() is not {Length: >0 and <=255} value)
            throw new InvalidDataException();
        return new(id,value,DateTimeOffset.Now);
    }
}

internal sealed partial class LauncherPreferences
{
    public HomeSettings? Home { get; set; }
}

internal sealed partial class QuickLauncherView
{
    private void SmartHome(At at)
    {
        if(!Valid(at)) return;
        var settings=LauncherPreferences.For(store).Home;
        var dialog=Dialog("스마트홈",514,566,Window.GetWindow(this));
        var status=Text("연결 전 · 상태 확인 불가",true);
        var panel=Body(dialog,status);
        var host=Input("서버 주소",settings?.Endpoint??"",256);
        var devices=Input("허용할 장치 ID",string.Join("\n",settings?.Allowed??[]),1800);
        devices.Height=86;devices.AcceptsReturn=true;devices.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
        var token=new PasswordBox { Margin=new(3),Padding=new(6),MaxLength=4096 };
        token.SetResourceReference(Control.ForegroundProperty,"HabitText");
        token.SetResourceReference(Control.BackgroundProperty,"HabitWidgetSurface");
        token.SetResourceReference(Control.BorderBrushProperty,"HabitControlLine");
        var results=new StackPanel();
        var read=Action("상태 확인",()=>{},true);
        using var stop=new CancellationTokenSource();
        using var http=new HttpClient(new HttpClientHandler { AllowAutoRedirect=false, UseCookies=false })
            { Timeout=TimeSpan.FromSeconds(6),MaxResponseContentBufferSize=256*1024 };
        panel.Children.Add(Text("Home Assistant   ·   HTTPS 서버 주소"));
        panel.Children.Add(host);
        panel.Children.Add(Text("장치 ID를 한 줄씩 입력하세요. 예  light.office",true));
        panel.Children.Add(devices);
        panel.Children.Add(Text("액세스 토큰  ·  이 창에서만 사용합니다.",true));
        panel.Children.Add(token);
        panel.Children.Add(Row(read,Text("읽기 전용",true)));
        panel.Children.Add(results);
        void Reset()
        {
            token.Clear();results.Children.Clear();status.Text="연결 전 · 상태 확인 불가";
        }
        host.TextChanged+=(_,_)=>Reset();
        devices.TextChanged+=(_,_)=>Reset();
        bool Ready()=>Valid(at) && !stop.IsCancellationRequested && dialog.IsVisible;
        bool running=false;
        async Task Read()
        {
            if(!Ready() || running) return;
            var cfg=new HomeSettings(host.Text.Trim(),devices.Text.Split(['\n','\r'],StringSplitOptions.TrimEntries|
                StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray());
            running=true;
            read.IsEnabled=host.IsEnabled=devices.IsEnabled=token.IsEnabled=results.IsEnabled=false;
            try
            {
                cfg.Base();
                status.Text="상태 확인 중…";
                results.Children.Clear();
                foreach(var device in cfg.Allowed)
                {
                    if(!Ready()) return;
                    var state=await cfg.Query(http,device,token.Password,stop.Token);
                    if(!Ready()) return;
                    var row=Row(Text($"{device}   {state.State}   ·   {state.Checked:HH:mm:ss}"));
                    results.Children.Add(row);
                }
                if(Ready()) LauncherPreferences.For(store,p=>p.Home=cfg);
                status.Text="마지막 확인  "+DateTime.Now.ToString("HH:mm:ss")+"   ·   토큰은 저장하지 않습니다.";
            }
            catch(Exception e) when(WorkspaceRestore.Recoverable(e)||e is HttpRequestException or OperationCanceledException or FormatException)
            { status.Text="상태 확인 불가 · 서버 주소, 장치 ID와 토큰을 확인하세요."; }
            finally { running=false;read.IsEnabled=host.IsEnabled=devices.IsEnabled=token.IsEnabled=results.IsEnabled=true; }
        }
        read.Click+=(_,_)=>_=Read();
        dialog.Closed+=(_,_)=>{ stop.Cancel();token.Clear(); };
        dialog.ShowDialog();
    }
}

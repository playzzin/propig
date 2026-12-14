using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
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
    internal bool CanControl(string id,bool enabled,bool confirmed) =>
        enabled && confirmed && Allowed.Contains(id) && id.StartsWith("light.",StringComparison.Ordinal);
    internal async Task<HomeReading> Query(HttpClient client,string id,string token,CancellationToken stop,
        bool? power=null,bool enabled=false,bool confirmed=false)
    {
        var root=Base();
        if(!Allowed.Contains(id) || token.Length==0 || power!=null && !CanControl(id,enabled,confirmed))
            throw new InvalidOperationException("연결 또는 조명 제어 권한이 없습니다.");
        using var request=new HttpRequestMessage(power==null?HttpMethod.Get:HttpMethod.Post,
            new Uri(root,power==null?"api/states/"+id:"api/services/light/"+(power.Value?"turn_on":"turn_off")));
        request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
        if(power!=null) request.Content=new StringContent(JsonSerializer.Serialize(new { entity_id=id }),Encoding.UTF8,"application/json");
        using var response=await client.SendAsync(request,stop);
        response.EnsureSuccessStatusCode();
        if(power!=null) return await Query(client,id,token,stop);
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
        var results=new StackPanel();
        var control=Check("이번에만 조명 제어 허용");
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
        panel.Children.Add(Row(read,control));
        panel.Children.Add(results);
        void Reset()
        {
            token.Clear();control.IsChecked=false;results.Children.Clear();status.Text="연결 전 · 상태 확인 불가";
        }
        host.TextChanged+=(_,_)=>Reset();
        devices.TextChanged+=(_,_)=>Reset();
        bool Ready()=>Valid(at) && !stop.IsCancellationRequested && dialog.IsVisible;
        bool running=false;
        async Task Read(string? id=null,bool? power=null)
        {
            if(!Ready() || running) return;
            var cfg=new HomeSettings(host.Text.Trim(),devices.Text.Split(['\n','\r'],StringSplitOptions.TrimEntries|
                StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray());
            bool confirmed=false;
            running=true;
            read.IsEnabled=host.IsEnabled=devices.IsEnabled=token.IsEnabled=results.IsEnabled=control.IsEnabled=false;
            try
            {
                cfg.Base();
                if(power!=null && id!=null)
                {
                    if(control.IsChecked!=true || MessageBox.Show(dialog,$"{id} 조명을 {(power.Value?"켤까요?":"끌까요?")}",
                        "조명 제어 확인",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes || !Ready()) return;
                    confirmed=true;
                }
                status.Text="상태 확인 중…";
                if(id!=null) await cfg.Query(http,id,token.Password,stop.Token,power,control.IsChecked==true,confirmed);
                results.Children.Clear();
                foreach(var device in cfg.Allowed)
                {
                    if(!Ready()) return;
                    var state=await cfg.Query(http,device,token.Password,stop.Token);
                    if(!Ready()) return;
                    var row=Row(Text($"{device}   {state.State}   ·   {state.Checked:HH:mm:ss}"));
                    if(device.StartsWith("light.",StringComparison.Ordinal))
                    {
                        row.Children.Add(Action("켜기",()=>_ = Read(device,true)));
                        row.Children.Add(Action("끄기",()=>_ = Read(device,false)));
                    }
                    results.Children.Add(row);
                }
                if(Ready()) LauncherPreferences.For(store,p=>p.Home=cfg);
                status.Text="마지막 확인  "+DateTime.Now.ToString("HH:mm:ss")+"   ·   토큰은 저장하지 않습니다.";
            }
            catch(Exception e) when(WorkspaceRestore.Recoverable(e)||e is HttpRequestException or OperationCanceledException or FormatException)
            { status.Text="상태 확인 불가 · 서버 주소, 장치 ID와 토큰을 확인하세요."; }
            finally { running=false;read.IsEnabled=host.IsEnabled=devices.IsEnabled=token.IsEnabled=results.IsEnabled=control.IsEnabled=true; }
        }
        read.Click+=(_,_)=>_=Read();
        dialog.Closed+=(_,_)=>{ stop.Cancel();token.Clear(); };
        dialog.ShowDialog();
    }
}

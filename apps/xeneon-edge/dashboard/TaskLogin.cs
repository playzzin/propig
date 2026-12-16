using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Flows;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Util.Store;
namespace XeneonDashboard;

// Only this user's Windows profile can open the OAuth cache. Nothing from it goes to WebView.
internal sealed class TaskVault(string directory):IDataStore
{
    static readonly byte[] Purpose=Encoding.UTF8.GetBytes("XeneonEdge.Tasks.OAuth.1");
    string PathFor<T>(string key)=>Path.Combine(directory,
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(typeof(T).FullName+"."+key)))+".bin");
    public Task ClearAsync(){
        foreach(var path in Directory.EnumerateFiles(directory,"*.bin"))File.Delete(path);
        return Task.CompletedTask;
    }
    public Task DeleteAsync<T>(string key){
        File.Delete(PathFor<T>(key));return Task.CompletedTask;
    }
    public Task<T> GetAsync<T>(string key){
        var file=PathFor<T>(key);if(!File.Exists(file))return Task.FromResult(default(T)!);
        var bytes=ProtectedData.Unprotect(File.ReadAllBytes(file),Purpose,DataProtectionScope.CurrentUser);
        try{return Task.FromResult(Newtonsoft.Json.JsonConvert.DeserializeObject<T>(Encoding.UTF8.GetString(bytes))!);}
        finally{CryptographicOperations.ZeroMemory(bytes);}
    }
    public Task StoreAsync<T>(string key,T value){
        Directory.CreateDirectory(directory);
        var path=PathFor<T>(key);
        byte[] bytes=Encoding.UTF8.GetBytes(Newtonsoft.Json.JsonConvert.SerializeObject(value));
        try{
            var encrypted=ProtectedData.Protect(bytes,Purpose,DataProtectionScope.CurrentUser);
            File.WriteAllBytes(path+".new",encrypted);
            File.Move(path+".new",path,true);
        }finally{CryptographicOperations.ZeroMemory(bytes);}
        return Task.CompletedTask;
    }
}
internal sealed class GoogleTasksLogin
{
    public const string Project=DisplayProfile.TaskProject;
    const string Tasks="https://www.googleapis.com/auth/tasks";
    const string Events="https://www.googleapis.com/auth/calendar.events";
    const string Identity="https://www.googleapis.com/auth/userinfo.email";
    const string Main="google",Pending="google.pending";
    static readonly string[] Wanted={Tasks,Events,Identity};
    readonly string dir;
    readonly TaskVault vault;
    public GoogleTasksLogin(string dataFolder){
        dir=Path.Combine(dataFolder,"GoogleTasks");
        Directory.CreateDirectory(dir);
        vault=new TaskVault(dir);
    }
    public static string IdentityHash(string email)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(email.Trim().ToLowerInvariant())));
    public async Task<bool> HasClient()=>await vault.GetAsync<ClientSecrets>("desktop") is {ClientId.Length:>0};
    public async Task SetClient(string path){
        if(!File.Exists(path)||new FileInfo(path).Length>16384)throw new TaskLinkIssue("client");
        using var payload=JsonDocument.Parse(await File.ReadAllBytesAsync(path));
        if(!payload.RootElement.TryGetProperty("installed",out var config)||
           !config.TryGetProperty("project_id",out var project)||project.GetString()!=Project)throw new TaskLinkIssue("client");
        var id=config.GetProperty("client_id").GetString();
        var secret=config.GetProperty("client_secret").GetString();
        if(string.IsNullOrWhiteSpace(id)||!id.EndsWith(".apps.googleusercontent.com",StringComparison.OrdinalIgnoreCase)||string.IsNullOrWhiteSpace(secret))throw new TaskLinkIssue("client");
        // Only read the client ID and secret. Google library defaults supply all endpoints.
        await vault.StoreAsync("desktop",new ClientSecrets{ClientId=id,ClientSecret=secret});
    }
    public static string? PickClient(){
        using var picker=new OpenFileDialog{Title="제논 엣지용 Google 데스크톱 앱 JSON 선택",CheckFileExists=true,Multiselect=false,
            Filter="Google 데스크톱 설정 (*.json)|*.json",RestoreDirectory=true,
            InitialDirectory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads")};
        return picker.ShowDialog(Form.ActiveForm)==DialogResult.OK?picker.FileName:null;
    }
    GoogleAuthorizationCodeFlow.Initializer Setup(ClientSecrets client)=>new(){
        ClientSecrets=client,Scopes=Wanted,DataStore=vault,Prompt="consent select_account"
    };
    static bool Complete(TokenResponse? token)=>!string.IsNullOrEmpty(token?.RefreshToken)&&
        (token.Scope??"").Split(' ') is var granted&&granted.Contains(Tasks)&&granted.Contains(Events);
    // Uses the saved sign-in without ever opening a browser.
    public async Task<(UserCredential user,string identity)?> Resume()
    {
        var client=await vault.GetAsync<ClientSecrets>("desktop");
        var token=await vault.GetAsync<TokenResponse>(Main);
        var identity=await vault.GetAsync<string>("identity");
        if(client==null||!Complete(token)||string.IsNullOrEmpty(identity))return null;
        return (new UserCredential(new GoogleAuthorizationCodeFlow(Setup(client)),Main,token),identity);
    }
    // The previous sign-in stays in place until the new one is complete and belongs to the same account.
    public async Task Authorize(string? expected,CancellationToken token)
    {
        var client=await vault.GetAsync<ClientSecrets>("desktop");
        if(client==null)throw new TaskLinkIssue("setup");
        await vault.DeleteAsync<TokenResponse>(Pending);
        var callback=new LocalServerCodeReceiver(
            "<!doctype html><html lang='ko'><meta charset='utf-8'><title>XENEON EDGE</title><body style='background:#0d1d33;color:#eefaff;font:22px system-ui;padding:8vw'><h2>XENEON EDGE</h2>이 창을 닫고 제논 엣지에서 Google 연결 결과를 확인하세요.</body></html>",
            LocalServerCodeReceiver.CallbackUriChooserStrategy.ForceLoopbackIp);
        try{
            var user=await GoogleWebAuthorizationBroker.AuthorizeAsync(Setup(client),Wanted,Pending,true,token,vault,callback);
            if(!Complete(user.Token))throw new TaskLinkIssue("scope");
            var access=await user.GetAccessTokenForRequestAsync(null,token);
            using var check=new HttpRequestMessage(HttpMethod.Get,"https://www.googleapis.com/oauth2/v2/userinfo?fields=email");
            check.Headers.Authorization=new("Bearer",access);
            using var reply=await IdentityClient.SendAsync(check,token);
            if(!reply.IsSuccessStatusCode)throw new TaskLinkIssue("auth");
            using var json=JsonDocument.Parse(await reply.Content.ReadAsByteArrayAsync(token));
            var email=json.RootElement.TryGetProperty("email",out var actual)?actual.GetString():null;
            if(string.IsNullOrWhiteSpace(email))throw new TaskLinkIssue("auth");
            var identity=IdentityHash(email);
            if(expected!=null&&expected!=identity)throw new TaskLinkIssue("account");
            await vault.StoreAsync("identity",identity);
            await vault.StoreAsync(Main,user.Token);
        }finally{await vault.DeleteAsync<TokenResponse>(Pending);}
    }
    static readonly HttpClient IdentityClient=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){Timeout=TimeSpan.FromSeconds(18)};
}

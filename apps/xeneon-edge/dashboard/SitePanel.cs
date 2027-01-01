namespace XeneonDashboard;

// The optional site adapter and its WebView are compiled only on the configured PC.
sealed class CyPanel : IDisposable
{
    public CyPanel(string path, Action<string> notify) { }
    public object Status => new { state = "unconfigured" };
    public void Activate(bool visible) { }
    public void Message(string message) { }
    public void Dispose() { }
}

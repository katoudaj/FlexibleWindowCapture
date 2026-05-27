namespace FlexibleWindowCaptureApp;

public class AppSettings
{
    public List<string> OpenWindowIds { get; set; } = new();
    public Dictionary<string, WindowProfile> WindowProfiles { get; set; } = new();
}

public class WindowProfile
{
    public string SelectedWindowTitle { get; set; } = string.Empty;
    public double ScaleX { get; set; } = 1.0;
    public double ScaleY { get; set; } = 1.0;
    public double OffsetX { get; set; } = 0.0;
    public double OffsetY { get; set; } = 0.0;
    public bool IsFullscreen { get; set; } = false;
    public double Left { get; set; } = 0.0;
    public double Top { get; set; } = 0.0;
    public double Width { get; set; } = 0.0;
    public double Height { get; set; } = 0.0;
    public bool IsMaximized { get; set; } = false;
    public int MonitorLeft { get; set; } = 0;
    public int MonitorTop { get; set; } = 0;
    public int MonitorWidth { get; set; } = 0;
    public int MonitorHeight { get; set; } = 0;
    public string MonitorDeviceName { get; set; } = string.Empty;
}

public class WindowInfo
{
    public IntPtr Handle { get; }
    public string Title { get; }

    public WindowInfo(IntPtr handle, string title)
    {
        Handle = handle;
        Title = title;
    }

    public override string ToString() => Title;
}



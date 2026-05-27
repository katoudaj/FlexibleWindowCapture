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



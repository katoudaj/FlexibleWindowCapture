# FlexibleWindowCapture

FlexibleWindowCapture is a WPF-based Windows app for capturing another window and displaying its live preview with adjustable scale, position, and fullscreen restore.

## Features

- Capture a selected window using `PrintWindow` or screen copy fallback
- Multiple viewer windows with separate profiles
- Per-window settings saved to local JSON
- Window position, size, and fullscreen state restored on startup
- Subwindow deletion and main window exit control

## Build

```powershell
cd c:\Users\kjuny\desk\FlexibleWindowCapture
dotnet build FlexibleWindowCaptureApp.csproj
```

## Run

```powershell
dotnet run --project FlexibleWindowCaptureApp.csproj
```

## Notes

- Settings are stored in `%LOCALAPPDATA%\FlexibleWindowCaptureApp\settings.json`.
- Subwindows are restored only if they remain in the saved window list.
- Fullscreen restore includes monitor information to preserve the display target.

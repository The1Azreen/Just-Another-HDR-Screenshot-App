# HDR Screenshot

Capture any **screen**, **app window** or **region** in true HDR, or tone-map it to a clean SDR image that looks right everywhere.

Most screenshot tools capture 8-bit and clip everything brighter than SDR white, so HDR games and videos come out blown-out or washed-out. This app captures the desktop's real FP16 scRGB data through Windows.Graphics.Capture. It keeps the HDR values, and when you need an ordinary PNG/JPG it tone-maps them with a proper curve instead of clipping.

![The Capture tab with a Limbus Company capture in the preview](docs/ui-capture.png)

## Download

Get the latest `HDRScreenshot-*.exe` from [Releases](https://github.com/The1Azreen/Just-Another-HDR-Screenshot-App/releases). There's no installer; just run the exe.

- `HDRScreenshot-<version>-win-x64.exe` runs anywhere (the .NET runtime is bundled, ~70 MB).
- `HDRScreenshot-<version>-win-x64-needs-dotnet10.exe` is much smaller but needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).

The exe isn't code-signed, so the first time you run it Windows SmartScreen may say "Windows protected your PC". Click **More info → Run anyway**.

## Example capture

![Limbus Company captured in HDR and tone-mapped to SDR](docs/limbus-sdr.jpg)

*Limbus Company, captured with **App** mode on an HDR monitor: 3840 × 2160, peak 993 nits, 7% of the frame brighter than SDR white (188 nits). Shown above tone-mapped with **Natural**. On an HDR display, open [the HDR PNG](docs/limbus-hdr.png) (1080p, BT.2020 PQ) in the app's HDR Viewer tab, or in Chrome or Edge, to see the real highlights.*

![Fire Emblem: Fortune's Weave captured in HDR](docs/fe-fortune-weave-hdr.png)

*Fire Emblem: Fortune's Weave: 3840 × 2160, peak 1,489 nits, 72% of the frame brighter than SDR white (188 nits). Shown above is the HDR PNG itself (1080p, BT.2020 PQ), not tone-mapped. On an HDR display in Chrome or Edge you see the real highlights; elsewhere it may look washed out, so open it in the app's HDR Viewer tab instead.*

## HDR Viewer tab

![The HDR Viewer tab in Split mode: HDR on the left, tone-mapped SDR on the right](docs/ui-viewer.png)

Windows Photos shows HDR PNGs washed out, and most editors can't show HDR at all, so the app has its own viewer. It draws through an FP16 scRGB swap chain, so on an HDR monitor you see the real highlight brightness inside the app.

- **What it opens**
  - Your latest capture.
  - **JXR** files, including Xbox Game Bar captures.
  - **HDR PNG** (PQ or HLG, as written by this app, Chrome or cameras).
  - **Ultra HDR JPEG** (gain map), as written by this app and Android phones.
  - Ordinary PNG, JPG, BMP, TIFF and WebP files.

  Use **Open image…** or drop a file anywhere on the window.
- **Show**
  - **HDR**: the captured light levels, exactly as they were on screen.
  - **Tone-mapped**: what the SDR export will look like, with the tone mapping and exposure set on the Capture tab.
  - **Split**: HDR on the left, tone-mapped on the right. Drag the white divider to compare.
- **Zoom**: Fit or 100%. Scroll to zoom around the cursor, drag to pan.
- **Display check**: tells you whether the window is on an HDR display. On an SDR monitor, highlights clip, so move the window to your HDR screen.
- **Convert files**: a file opened here becomes the current image, so you can save it in another format from the Capture tab. For example, you can turn a Game Bar `.jxr` into a tone-mapped PNG for Discord.

## Features

- **Three sources**
  - **Screen**: any monitor, at native resolution.
  - **App**: any window, even if it's covered by other windows. You get a searchable list with icons.
  - **Region**: the screen freezes, then you drag a box. Click a window to snap to it, Enter takes the whole screen, Esc cancels.
- **Crop before saving**
  - Click **Crop** above the preview (or press `Ctrl+R`), then drag to move the box, or drag an edge or corner to resize it. Enter or a double-click applies; Esc cancels. **Undo crop** brings back the full capture.
  - The crop is applied to the HDR data, so every export format, the clipboard and the HDR Viewer get the cropped image.
  - Turn on **Crop after each capture** to get the crop box after every capture, hotkeys included. Copying and auto-save wait until you apply the crop or press **Skip** (Esc) to keep the whole image.
- **Real HDR output**
  - **JXR**: lossless FP16 scRGB, the same format Xbox Game Bar uses. Opens in HDR in Windows Photos.
  - **HDR PNG**: 16-bit BT.2020 PQ with `cICP` + `cLLi` chunks. Displays in HDR in Chrome, Edge and other HDR-aware viewers. Windows Photos doesn't read the `cICP` tag yet, so it shows these files grey and washed out. Use JXR for Photos.
  - **Ultra HDR**: a JPEG with an HDR gain map (Android Ultra HDR / Adobe gain map format). Chrome, Edge and Android show it in HDR; every other app and site sees an ordinary tone-mapped JPEG. Best for sharing, because it never looks wrong.
- **SDR tone mapping** for PNG/JPG/clipboard
  - **Natural** (BT.2390 EETF): SDR content stays exactly as it looked, and highlights roll off smoothly. This is the default.
  - **Filmic** (Hable), **Reinhard**, or **Clip** (no tone mapping).
  - Exposure slider (±3 EV) and a live preview.
  - **Show HDR areas** stripes every pixel brighter than SDR white, so you can see what tone mapping affects.
- **[HDR Viewer tab](#hdr-viewer-tab)**: view captures and HDR files in real HDR, with an HDR vs tone-mapped split view.
- Reads each monitor's **SDR white level** and **peak brightness**, so SDR UI in the shot keeps its brightness.
- **Global hotkeys**: `Ctrl+Alt+S` region · `Ctrl+Alt+W` active window · `Ctrl+Alt+F` screen under the cursor.
- **Runs in the tray**: closing the window keeps the app (and its hotkeys) running in the notification area. Left-click the icon to open it; right-click for Capture region/screen, **Start with Windows** and Exit. Turn this off with **Keep running in tray**. Opening the exe again brings up the running copy instead of starting a second one.
- Optional **auto-save** and **copy to clipboard**. A small toast confirms hotkey captures without stealing focus from your game.
- Capture delay, cursor on/off, and hides itself while capturing.

## Requirements

- Windows 10 2004 or newer. Windows 11 is recommended because it removes the yellow capture border.
- For HDR capture, turn on "Use HDR" in Settings → Display. On an SDR monitor the app still works; HDR exports are then anchored at 203-nit reference white.

## Build

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
.\build.ps1                  # dist\HDRScreenshot.exe (needs .NET 10 Desktop Runtime)
.\build.ps1 -SelfContained   # dist\HDRScreenshot.exe with the runtime bundled
```

To release, push a tag such as `v1.1.0`. [The release workflow](.github/workflows/release.yml) builds both exes and attaches them to a GitHub Release.

Or run from source: `dotnet run --project src\HdrScreenshot`.

## How it works

| Step | Where |
|---|---|
| Frames are captured as `R16G16B16A16_FLOAT` via `GraphicsCaptureItem` (monitor or HWND) and read back through a D3D11 staging texture | [Capture/CaptureEngine.cs](src/HdrScreenshot/Capture/CaptureEngine.cs) |
| SDR white level and HDR state come from `DisplayConfigGetDeviceInfo`; peak luminance comes from `IDXGIOutput6` | [Capture/Displays.cs](src/HdrScreenshot/Capture/Displays.cs) |
| Stats (robust 99.99th-percentile peak) and tone mapping run in parallel on the FP16 data | [Imaging/ToneMapper.cs](src/HdrScreenshot/Imaging/ToneMapper.cs) |
| JXR goes through WIC; HDR PNG uses a small built-in PNG writer | [Imaging/Exporters.cs](src/HdrScreenshot/Imaging/Exporters.cs) |
| Ultra HDR stores log2(HDR ÷ SDR luminance) per pixel as a greyscale JPEG gain map, appended to the SDR JPEG with `hdrgm` XMP and an MPF index | [Imaging/UltraHdr.cs](src/HdrScreenshot/Imaging/UltraHdr.cs) |
| The HDR viewer hosts a Win32 child window with an FP16 scRGB swap chain drawn by Direct2D, so DWM composites it in HDR | [UI/HdrView.cs](src/HdrScreenshot/UI/HdrView.cs), [Imaging/ImageLoader.cs](src/HdrScreenshot/Imaging/ImageLoader.cs) |

In scRGB, 1.0 = 80 nits. A pixel is "HDR" when it's brighter than the monitor's SDR white (`SDRWhiteLevel / 1000 × 80` nits).

Settings are stored in `%APPDATA%\HDRScreenshot\settings.json`. If the app hits an unexpected error, the details go to `crash.log` in the same folder; please attach it to bug reports. **Start with Windows** adds an `HDR Screenshot` entry under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` that launches the exe with `--tray`. The UI shares its palette with [Pixelizer](https://github.com/The1Azreen/pixelizer) and [60fps GIF Maker](https://github.com/The1Azreen/60fpsgif). The icon is generated by `tools/make_icon.py`.

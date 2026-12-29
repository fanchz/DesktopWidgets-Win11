English | [Русский](README.ru.md)

# Desktop Widgets for Windows 11

Lightweight, customizable **Windows 11 Desktop Widgets** built with **C# (.NET 8) + WPF**.  
Pinned strictly to the desktop layer (always beneath app windows, never hidden on `Win+D`, hidden from Alt+Tab and Taskbar) with **~62–88 MB RAM** and **0% idle CPU**.

![Desktop Widgets Demo](docs/preview.gif)

<sub>Prefer crisp HD video or a static shot? Attach/watch <code>demo_github.mp4</code> in <strong>Releases</strong> or open <a href="docs/preview.png">docs/preview.png</a>.</sub>

---

## Features

- **Dark & Light Themes × 4 Background Styles** (independent selectors with live preview in Settings):
  - **Acrylic** — real frosted glass blur (dark slate or soft frosty-white tint) with live opacity slider
  - **Solid** — matte `#1C1E24` (Dark) / `#F2F2F7` (Light)
  - **High Contrast** — pure **OLED Black** (`#000000`) / **Pure White** (`#FFFFFF`)
  - **Transparent** — completely transparent floating content on your wallpaper with subtle contrast shadows (hover outline appears only when unlocked)
- **3 Native Windows 11 DWM Corner Modes:** `Standard` (`DWMWCP_ROUND`), `Small` (`DWMWCP_ROUNDSMALL`), and `Sharp` (`DWMWCP_DONOTROUND`) — all with a crisp `1 px` adaptive edge border for clear separation from any wallpaper.
- **7 Modular, Toggleable Widgets** (disabled widgets are never created and consume 0 RAM / 0 timers):
  1. **Clock** — **Digital** or adaptive **Analog** squircle dial (`iOS / macOS Sonoma` style, `1 Hz` tick, 60 minute ticks, sans-serif `1–12` numerals, orange `#FF9F0A` second hand). Adapts automatically to `Dark / Light` and `Acrylic` (real glass blur!) / `Solid` / `High Contrast` / `Transparent` (floating dial directly on your wallpaper). Also includes 24h / 12h (`AM/PM`), optional seconds, curated clock fonts (`Dosis ExtraBold` with dotless `0`, `Segoe UI Variable Display`, `Segoe UI`, `Bahnschrift`, `Arial Rounded MT Bold`, `Consolas`) + custom `.ttf` picker, adaptive color swatches, `70–130%` scaling, and optional dragging.
  2. **Media Player (SMTC)** — Native `Windows.Media.Control` (prioritizes desktop Yandex Music, falls back to any active player). Adaptive **vertical ↔ horizontal** layout, crisp rounded `480 px` covers with **20-item LRU cache** and **seamless transitions** (no flash to note icon), working seek bar, marquee title, and non-activating auto-hide when idle (`SW_SHOWNOACTIVATE`).
  3. **Google Calendar** — Official API v3 + OAuth 2.0 Desktop App, multi-calendar selection (including Samsung Calendar sync), click-to-open video call (`Meet / Zoom / Teams`) or event link, **hover Edit & Delete**, quick **`+` add event** window, local cache.
  4. **Battery Monitor** — Auto-discovers **all connected Bluetooth devices** (`DEVPKEY_Bluetooth_Battery`) and external **`HidBatt`** USB batteries with zero ghost rows, plus dedicated protocol readers (see below) and **native low-battery notifications** (`15%` / `20%`, once per discharge cycle).
  5. **Quick Notes** *(enabled by default)* — Transparent desktop notepad with debounced auto-save to `%AppData%\DesktopWidgets\notes.txt`, Copy & Clear buttons, keyboard focus on click (`Esc` returns to desktop layer).
  6. **Web Search** *(toggle on in Settings)* — Compact search bar with instant engine switching (**Google, Yandex, DuckDuckGo, Bing, Perplexity**), opens in your default browser.
  7. **System Monitor** *(toggle on in Settings)* — Ultra-light **CPU %** and **RAM GB/%** monitor using pure Win32 `GetSystemTimes` / `GlobalMemoryStatusEx` (2-second interval, no admin rights, no `PerformanceCounter`).
- **Desktop Layer & Multi-Monitor Safety:**
  - `GWLP_HWNDPARENT` + `HWND_BOTTOM` / `WM_WINDOWPOSCHANGING` without `SetParent` (`Win+D` safe).
  - Automatic off-screen recovery on startup and display changes (`EnumDisplayMonitors` / `GetMonitorInfo`): disconnected second monitors never strand widgets off-screen.
  - Default layout keeps the **left side free for desktop icons**.
  - Stepped **`20 px` resize**, **`10 px` magnetic cross-widget alignment**, **`8 px` collision avoidance**, hard `WorkArea` clamping, live size badge, and tray lock toggle.
- **Bilingual UI (English / Russian):** auto-detects Windows language (`Auto`), instant switch in Settings.
- **Single-File Release:** pure Win32 `Shell_NotifyIconW` tray (no WinForms/GDI+), custom app icon, local config in `%AppData%\DesktopWidgets\settings.json` (with automatic migration from legacy settings).

---

## Supported Battery Devices

The Battery widget automatically discovers all connected Bluetooth devices exposing `DEVPKEY_Bluetooth_Battery` (same as *Settings → Bluetooth & devices*) and external Windows `HidBatt` batteries.

Dedicated protocol readers in `Services/Battery/` activate automatically when matching hardware is detected:
- **Darmoshark M3 V2** — USB 2.4 GHz receiver (`VID_0BDA&PID_FFE0`, Realtek 8K HID report protocol)
- **Samsung Galaxy Buds 3** — Bluetooth RFCOMM (`L / R / Case` split; falls back to Windows battery if the official Galaxy Buds app holds the socket)
- **Sony DualSense / DualSense Edge** — Bluetooth & USB HID (`VID_054C`, optional `Feature Report 0x05` toggle in Settings)

---

## Roadmap (`v1.1`)

- **Liquid Glass** theme (specular highlight + subtle refractive edge shader)
- Optional compact weather widget
- Profile export / import for sharing layouts

---

## Installation

1. Install **.NET 8 Desktop Runtime (x64)**: https://dotnet.microsoft.com/download/dotnet/8.0
2. Download `DesktopWidgets-v1.0.0-win-x64.zip` from **Releases** and extract it anywhere.
3. Run `DesktopWidgets.exe`. Use the system tray icon to lock/unlock widgets, reset positions, open Settings, or toggle **Start with Windows**.
4. *(Optional)* To connect Google Calendar, follow **[SETUP_CALENDAR.en.md](SETUP_CALENDAR.en.md)** (Russian: [SETUP_CALENDAR.md](SETUP_CALENDAR.md)).

> **Windows SmartScreen note:** Unsigned open-source binaries may trigger a SmartScreen warning on first launch. Click **More info → Run anyway**, or build from source below.

---

## Build from Source

```powershell
dotnet build DesktopWidgets.csproj -c Release
```

Output: `bin\Release\net8.0-windows10.0.19041.0\DesktopWidgets.exe`

---

## Credits & License

- Battery HID/RFCOMM protocol logic ported from **[ferloom/Wireless-Device-Battery-Monitor](https://github.com/ferloom/Wireless-Device-Battery-Monitor)** (GPL-3.0).
- Bundles a modified `Dosis ExtraBold` font (dot removed from `zero`) under **SIL Open Font License 1.1**.
- See **[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)** for full notices.

Licensed under **GNU General Public License v3.0 (GPL-3.0)** — see **[LICENSE](LICENSE)**.

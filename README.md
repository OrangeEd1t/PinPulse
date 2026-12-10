# PinPulse

On Windows, **Display settings → Display mode → Fixed on taskbar** lets you drag the monitor within the primary taskbar and remembers its position (`taskbarPositionOffset`, in pixels from the available right or bottom edge). Switching back to floating mode restores its previous position. Fixed content is clipped to the taskbar and hides when the taskbar is unavailable or auto-hidden. It overlays the taskbar and may cover task buttons; it does not reserve taskbar space. The JSON option is `"windowDisplayMode": "taskbar"`; the default is `"floating"`.

[English](README.md) | [简体中文](README.zh-CN.md)

PinPulse is a lightweight, always-on-top desktop monitor for Windows and macOS. It periodically requests JSON APIs and renders selected values in a draggable floating window. Although the default configuration shows BTC and ETH prices, the same item model can display exchange rates, website availability, market indicators, build status, weather, or other JSON data.

## Features

- Configurable `GET`, `POST`, `PUT`, `PATCH`, `DELETE`, and `HEAD` requests
- JSONPath-like value extraction and numeric formatting
- Independent refresh interval and timeout for each monitor item
- Cached last-known values when a refresh fails
- Draggable, always-on-top window; Windows sizes to content with optional maximum width and height
- Configurable font, wrapping, background color, and transparency
- Chinese and English interface text
- Start-at-login support on Windows and macOS
- Native Windows settings window for editing and testing items
- Optional Windows CPU/RAM/GPU usage, memory/VRAM usage and temperature display, including hardware-only configurations

## Quick start

### Windows

Requirements:

- 64-bit Windows 10 / 11
- [Zig 0.13.0](https://ziglang.org/download/0.13.0/) for compilation, either on PATH, under `bin/tools/zig-windows-x86_64-0.13.0/`, or supplied with `-ZigPath`
- .NET Framework 4.x for the settings helper and its compiler; the resident monitor does not load .NET
- PowerShell; Python 3 is also required for native integration tests

Build and run from the repository root:

```powershell
.\build.ps1
.\PinPulse.exe
```

Distribute both generated executables together:

- `PinPulse.exe`: an x64 C++ / Win32 resident monitor using WinHTTP, GDI+, and the system tray.
- `PinPulse.Settings.exe`: the existing WinForms settings UI, launched only when requested. It preserves editing, item testing, and display preferences, notifies the monitor after saving, and exits when closed.

For a minimal Windows installation, keep these two executables and your `config.json`. The `bin/` directory (including Zig, its download archive, old builds, and test output) is not needed at runtime. Removing the local Zig toolchain means it must be downloaded again or supplied with `-ZigPath` before rebuilding. Keep source files and `native/vendor/` for future builds, including the JSON library license.

The native monitor redraws on content or style changes, shares decoded images between its cache and window, and cancels pending requests on exit. No forced garbage collection or working-set trimming is used. The build has no NuGet dependencies; nlohmann/json 3.11.3 and its MIT license are vendored under `native/vendor/`.

```powershell
.\build.ps1 -OutputPath .\bin\native\PinPulse.exe
.\tests\run-native.ps1
.\tests\run.ps1
.\tests\run.ps1 -Platform x64
.\build.ps1 -Managed -Platform x86 -OutputPath .\bin\managed\PinPulse.exe
```

Native builds require x64: the Zig 0.13.0 x86 C++ exception path failed local testing. The managed fallback still supports x86.

On first launch, `config.json` is created beside the executable. Only one instance can run at a time.

Windows controls:

- Drag the floating text with the left mouse button.
- Right-click the tray icon to show/hide the window, refresh, open Settings, open the config folder, or exit.
- Double-click the tray icon to open Settings.
- Use **General** for language, startup, and default refresh/timeout.
- Use **Display** for layout, maximum width, typography, and background, with a persistent text preview on the right. Width follows content unless limited; text wraps at the limit and height grows with content. When opened from the tray, the preview uses the resident process's current readings, DPI, and matching layout rules; unavailable readings or edited templates use samples. Layout/style changes apply after saving.
- Choose **Horizontal**, **One per line**, or **Custom rows**, with spaces, bars, or a custom separator. Drag fields to arrange them. Editor fields use equal-sized buttons; standard custom rows share column widths in both the preview and floating window. Any field can be removed regardless of its enabled state; removal affects display only, and Add content restores it. Deleting a row merges its fields. Newly enabled, unassigned fields are appended unless explicitly removed.
- Expand the advanced template editor to insert fields or press Enter for a line break. Explicit line breaks are always retained; automatic wrapping prefers boundaries between complete items.
- Use **Monitor Items** to add, duplicate, reorder, enable, test, and edit data sources.

### macOS

Requirements:

- macOS 11 or later
- Xcode Command Line Tools with `swiftc`

Build and run:

```bash
bash macos/build.sh
open dist/macos/PinPulse.app
```

The build script creates `dist/macos/PinPulse.app`. On first launch, the app creates:

```text
~/Library/Application Support/PinPulse/config.json
```

Use the menu bar item or right-click the floating window to refresh, show/hide the window, open or reload the configuration, toggle start at login, or exit. macOS currently uses JSON configuration rather than the Windows settings dialog.

## Configuration

Start with [`config.example.json`](config.example.json). Windows writes its active configuration beside `PinPulse.exe`; macOS stores it under the user Application Support directory shown above.

```json
{
  "language": "zh-CN",
  "refreshSeconds": 300,
  "requestTimeoutSeconds": 10,
  "displayTemplate": "{items}",
  "itemSeparator": "   ",
  "startWithWindows": false,
  "items": [
    {
      "type": "coin",
      "symbol": "BTC",
      "quoteCurrency": "USD",
      "id": "btc",
      "name": "BTC",
      "enabled": true,
      "url": "https://api.alternative.me/v2/ticker/?convert=USD&limit=10",
      "method": "GET",
      "template": "BTC ${$.data.1.quotes.USD.price:0.00}"
    }
  ],
  "windowMaxWidth": 0,
  "windowMaxHeight": 0,
  "windowFontFamily": "Microsoft YaHei UI",
  "windowFontSize": 10,
  "windowFontBold": false,
  "windowFontColor": "#000000",
  "windowTextWrap": true,
  "windowBackgroundColor": "#FFFFFF",
  "windowBackgroundTransparent": true
}
```

### Global fields

| Field | Purpose |
| --- | --- |
| `language` | `zh-CN` or `en-US`; defaults to the system language when omitted |
| `refreshSeconds` | Default refresh interval, from 1 to 86400 seconds |
| `requestTimeoutSeconds` | Default request timeout, from 3 to 120 seconds |
| `displayTemplate` | Final display format; must include `{items}` when saved through Windows Settings |
| `itemSeparator` | Text placed between rendered items; `\n` and `\t` escapes are supported |
| `displayRows` | Optional Windows text layout: arrays of field references, e.g. `[["item:btc","item:eth"],["hardware:cpuUsage","time"]]` |
| `displayExcludedFields` | Explicitly removed Windows field references, e.g. `["item:btc","hardware:gpuUsage"]`; preserved across layout changes and re-enabling |
| `startWithWindows` | Controls startup on both platforms; the historical key name is retained for schema compatibility |
| `windowMaxWidth` | Windows maximum width in pixels; `0` follows content automatically. At the limit, text wraps or clips according to the wrapping setting |
| `windowMaxHeight` | Maximum height in pixels for manual configuration; `0` keeps automatic height. Content beyond the limit is clipped. Saving from Windows Settings resets this to `0` |
| `windowFontFamily` / `windowFontSize` / `windowFontColor` / `windowFontBold` | Floating-window font settings |
| `windowTextWrap` | Automatic wrapping switch for manual configuration; explicit line breaks are always retained. Saving from Windows Settings enables this |
| `windowTextAlignment` | Text alignment: `left`, `center` (default), or `right` |
| `windowBackgroundColor` | Background color in `#RRGGBB` format |
| `windowBackgroundTransparent` | Makes the window background transparent when `true` |
| `windowLeft` / `windowTop` | Saved window position; maintained automatically when the window is moved |

The combined display template supports `{items}`, `{count}`, `{date}`, and `{time}`. Dates use `yyyy-MM-dd`; times use `HH:mm:ss`.

Row references use `item:<id>`, `hardware:<metric-key>`, `time`, `date`, or `count`. `itemSeparator` joins fields within each row, and `{items}` receives the combined rows. Missing/disabled references do not create blank lines; unassigned enabled items are appended on a final row unless explicitly removed. Without `displayRows`, the existing layout is preserved. Images continue to appear below the text; macOS does not yet use this field.

Examples:

```json
"displayTemplate": "[{time}] {items}"
```

```json
"displayTemplate": "{count} feeds\n{items}"
```

### Hardware monitoring (Windows)

Open **Settings → Hardware** to choose individual metrics and a hardware refresh interval (1–60 seconds, default 2). All metrics default to off. Hardware results follow API items and use the same separator, display template and styling; `{count}` includes selected hardware metrics. Disable all API items or set `"items": []` for hardware-only monitoring.

The `hardware` object accepts these fields; see [`config.example.json`](config.example.json) for defaults:

| Field | Purpose |
| --- | --- |
| `cpuUsage` / `gpuUsage` / `memoryUsage` | CPU, GPU and physical memory utilization (%) |
| `memoryUsed` | Used / total physical memory (GiB) |
| `gpuMemoryUsed` | Total dedicated VRAM used across adapters (GiB), excluding shared system memory |
| `networkUpload` / `networkDownload` | Independent upload / download rate switches, off by default; compact B/s, K/s, M/s or G/s units, using multiples of 1024 |
| `cpuTemperature` / `gpuTemperature` / `memoryTemperature` | CPU, GPU and RAM temperatures (°C) |
| `refreshSeconds` | Hardware sampling interval, 1–60 seconds; preserves each API item's request interval |
| `sensorUrl` | LibreHardwareMonitor JSON URL; defaults to `http://127.0.0.1:8085/data.json` |

CPU and RAM use Windows APIs, while GPU utilization and VRAM use Windows performance counters. These metrics need no additional software. CPU utilization requires two samples. GPU utilization sums processes on each physical engine and reports the busiest engine across adapters, capped at 100%. Sampling uses the existing background worker, so network requests may delay display updates.

Network rates sum the interfaces exposed by Windows `Network Interface` performance counters, using byte changes between samples. The first sample shows `--`. These are transfer rates rather than cumulative totals, follow the hardware refresh interval, and need no temperature provider. Multiple active interfaces are combined, including virtual interfaces exposed by the system.

For temperatures, run [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) separately, enable its web server in Options, and enter its `/data.json` URL. PinPulse only reads data; it does not install drivers or launch the provider. Temperatures report the highest matching sensor per component type; RAM temperature requires suitable sensors. Missing sensors, unavailable counters or provider failures show `--`; stale temperatures are cleared. Numeric `RawValue` and older Celsius `Value` text are supported ([provider implementation](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/master/LibreHardwareMonitor.Windows.Forms/Utilities/HttpServer.cs)). Hardware monitoring is not yet implemented on macOS.

### Monitor item fields

| Field | Purpose |
| --- | --- |
| `type` | `coin`, `exchangeRate`, `httpStatus`, or `customApi` |
| `symbol` | Coin symbol used by `coin` items |
| `baseCurrency` / `quoteCurrency` | Currency pair used by `exchangeRate` items |
| `id` | Stable, unique cache key |
| `name` | Display name and fallback label |
| `enabled` | Keeps an item in the file without displaying it when `false` |
| `url` | Request URL |
| `method` | HTTP method; defaults to `GET` |
| `headers` | Request headers as a JSON object |
| `body` | Optional UTF-8 request body for non-`GET`/`HEAD` methods |
| `template` | Text plus data paths used to render the response |
| `intervalSeconds` | Per-item interval; `0` or omission uses the global interval |
| `timeoutSeconds` | Per-item timeout; `0` or omission uses the global timeout |

The application wakes at the shortest effective interval among enabled items. Each item is fetched only when its own interval is due. If a request fails, the cached value is kept; before the first successful request, the fallback is `<name>: --`.

The built-in item types provide defaults:

- `coin` builds an Alternative.me request/template for known symbols.
- `exchangeRate` builds an open.er-api.com request/template from the currency pair.
- `httpStatus` measures HTTP status and response time without parsing JSON.
- `customApi` uses the supplied URL, request options, and template unchanged.

### Item template syntax

| Syntax | Result |
| --- | --- |
| `$.field.path` | Reads a nested property |
| `${$.field.path}` | Delimits a path next to punctuation or other text |
| `${$.field.path:0.00}` | Formats a numeric value |
| `$.list[0].price` | Reads an array item |
| `$.list[-1].price` | Reads the last array item |
| `$..price` | Finds the first matching field recursively |
| `$$` | Renders a literal `$` |

Missing values render as `--`. The legacy `jsonPath` item field is accepted as an alias for `template`.

## How it works

```text
Program / App delegate
        │
        ├── loads config.json and schedules the shortest refresh interval
        │
        └── Monitor service ──> HTTP requests ──> per-item cache
                                      │
                                      └── item templates ──> combined display template
                                                                  │
                                                                  └── floating window + tray/menu bar
```

Windows starts in `native/WinMain.cpp`, which coordinates the floating window, tray, timers, and settings subprocess. `native/Core.cpp` owns configuration, WinHTTP requests, item caches, image decoding, and templates. The worker exclusively owns the service; immutable results carry a configuration generation so stale updates can be discarded. The C# implementation remains available for the settings helper and managed fallback.

The macOS implementation follows the same data flow in native Swift/AppKit. Its app delegate coordinates the menu bar, floating panel, configuration store, startup manager, and monitor service.

## Repository structure

```text
PinPulse/
├── README.md                    English documentation
├── README.zh-CN.md              Simplified Chinese documentation
├── config.example.json          Shared configuration example
├── native/                      Native Win32 monitor and vendored JSON library
├── build-managed.ps1            Managed fallback build
├── build.ps1                    Windows build script
├── src/
│   ├── Program.cs               Settings entry point and managed fallback
│   ├── MonitorForm.cs           Floating window, tray menu, timers, dragging, rendering
│   ├── SettingsForm.cs          Windows settings and item test UI
│   ├── AppConfig.cs             Config loading, validation, migration, and item defaults
│   ├── MonitorService.cs        HTTP requests, item scheduling/cache, final composition
│   ├── JsonTemplateRenderer.cs  JSON path evaluation and value formatting
│   ├── Localization.cs          Chinese and English Windows strings
│   └── StartupManager.cs        Windows Startup-folder shortcut management
├── macos/
│   ├── PinPulse.swift           AppKit UI, config, networking, templates, localization
│   └── build.sh                 Builds the macOS `.app` bundle
└── assets/                      Application icon sources and generated icons
```

## Compatibility notes

- The Windows and macOS implementations share the current `items` and `window...` schema.
- Older `apiItems`, `jsonPath`, and `taskbar...` keys are read for backward compatibility. Saved configuration uses the current keys.
- Historical taskbar anchor/offset settings are ignored because the current UI is a free-floating window.
- The default public endpoints are examples and may be subject to provider availability, rate limits, or schema changes.

### Image responses (Windows)

Direct PNG, JPEG, GIF and BMP responses display automatically without an image template. GIF uses a static frame; SVG and WebP are not supported.

For JSON such as `{"image":"https://example.com/chart.png"}`, use the item template `![image](${$.image})`. Relative URLs and Base64 image data URIs also work. Text and multiple image markers can be combined. URL-encode spaces and parentheses in image URLs. API headers are not forwarded to image downloads.

Text appears above images, which are stacked in item order and scaled down proportionally within the configured window limits (or screen working area when unset). Test Item includes an image preview. Responses are limited to 10 MB and individual images to 20 million pixels. Failed downloads or decoding retain the last successful result under the existing refresh policy.

The macOS Swift implementation and build script are unchanged. Configuration remains shared, but this change has been validated on Windows only; a Mac build and device test are still required. `tests/template-cases.json` is shared by the native and managed Windows tests; macOS does not yet run those fixtures. HTTP redirects are bounded to five hops, HTTPS downgrades are refused, and custom request headers are not forwarded across origins.

Native numeric formatting covers common decimal patterns and standard formats exercised by the shared fixtures; it does not implement the entire .NET custom numeric format language. Local HTTP text smoke testing measured approximately 2.96 MiB private working set, 3.87 MiB private commit, and 20.52 MiB total working set. These are distinct metrics; real APIs, TLS, and larger images can increase usage.

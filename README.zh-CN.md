# PinPulse

[English](README.md) | [简体中文](README.zh-CN.md)

PinPulse 是一款面向 Windows 和 macOS 的轻量级桌面数据监控工具。它会定时请求 JSON API，通过可配置模板提取数据，并显示在可拖动、始终置顶的悬浮窗中。默认配置展示 BTC 和 ETH 价格，但相同的监控项结构也可用于汇率、网站可用性、市场指标、构建状态、天气及其他 JSON 数据。

## 功能特点

- 支持配置 `GET`、`POST`、`PUT`、`PATCH`、`DELETE` 和 `HEAD` 请求
- 支持类 JSONPath 的数据提取与数字格式化
- 每个监控项可单独设置刷新间隔和超时时间
- 刷新失败时保留最近一次成功结果
- 可拖动、始终置顶的悬浮窗；Windows 支持按内容调整尺寸，并可限制最大宽度和高度
- 可配置字体、换行、背景颜色和透明背景
- 支持中文和英文界面
- Windows 和 macOS 均支持登录时启动
- Windows 提供可视化设置窗口，可编辑并测试监控项
- Windows 可选显示 CPU、内存、GPU 使用率、已用内存/显存及温度，支持仅显示硬件指标

## 快速开始

### Windows

环境要求：

- 64 位 Windows 10 / 11
- 构建时使用 [Zig 0.13.0](https://ziglang.org/download/0.13.0/)，可放在 `bin/tools/zig-windows-x86_64-0.13.0/`，也可通过 `-ZigPath` 指定，无需全局安装
- 设置程序及其构建需要 .NET Framework 4.x；常驻监控进程不加载 .NET
- PowerShell；运行原生集成测试还需要 Python 3

在仓库根目录构建并运行：

```powershell
.\build.ps1
.\PinPulse.exe
```

默认生成两个文件，应放在同一目录分发：

- `PinPulse.exe`：64 位 C++ / Win32 原生监控程序，使用 WinHTTP 请求、GDI+ 绘制和系统托盘，不驻留 CLR。
- `PinPulse.Settings.exe`：按需打开的现有 WinForms 设置界面，保留监控项编辑、测试及显示设置；保存后通知原生进程重新加载配置，关闭后退出。

最小 Windows 运行目录只需保留这两个程序和自己的 `config.json`。`bin/` 中的 Zig 工具链、下载压缩包、旧构建及测试输出均不参与运行；删除本地 Zig 后，再次编译前需重新下载或通过 `-ZigPath` 指定。源码和 `native/vendor/`（含 JSON 库许可证）应保留，供后续构建使用。

原生进程仅在内容或样式变化时绘制，图片由缓存和窗口共享，网络请求在独立工作线程执行。退出会取消正在进行的请求。没有强制 GC 或裁剪工作集。

构建过程不依赖 NuGet。JSON 解析使用仓库内固定版本的 nlohmann/json 3.11.3（MIT，许可证位于 `native/vendor/`）。如需指定输出目录、运行测试或构建保留的 C# 版本：

```powershell
.\build.ps1 -OutputPath .\bin\native\PinPulse.exe
.\tests\run-native.ps1
.\tests\run.ps1
.\tests\run.ps1 -Platform x64
.\build.ps1 -Managed -Platform x86 -OutputPath .\bin\managed\PinPulse.exe
```

原生版本固定为 x64：Zig 0.13.0 的 x86 C++ 异常处理在本机测试中无法可靠工作。32 位仅保留为托管版本的构建选项。

本机本地 HTTP 测试中，原生文字场景私有工作集约 2.96 MiB、私有提交约 3.87 MiB、总工作集约 20.52 MiB；16×16 PNG 场景分别约 2.98 / 3.89 / 20.71 MiB。它们是不同统计口径，不能互相替代，也不能代表包含真实 API、TLS 或大图片的日常占用。可运行 `tests/run-native.ps1` 重测。

首次启动会在可执行文件旁创建 `config.json`。程序仅允许同时运行一个实例。

Windows 操作方式：

- 按住鼠标左键拖动悬浮文字。
- 在**显示设置 → 显示方式**中选择**固定在任务栏显示**，可将内容限制在主任务栏内拖动并记住位置；切回悬浮模式会恢复原位置。任务栏隐藏或不可用时固定窗口也隐藏。固定模式按任务栏尺寸裁切内容，以覆盖方式显示，可能遮挡任务按钮，不会为内容预留系统任务栏空间。
- 右键单击系统托盘图标，可显示/隐藏窗口、立即刷新、打开设置、打开配置目录或退出。
- 双击托盘图标可打开设置。
- **通用**页用于设置语言、开机启动和默认刷新/超时。
- **显示设置**页集中设置布局、最大宽度、字体和背景，右侧保持文字预览可见。未限制宽度时随内容调整；限制后超宽自动换行，高度随内容增长。从托盘打开设置时，预览读取主程序当前监控数据，并使用相同的 DPI 和排版规则；尚无读数或修改模板的项使用示例数据。布局与样式保存后应用到悬浮窗。
- 布局可选**横向排列**、**每项一行**或**自定义分行**；项间分隔可直接选择空格、竖线或自定义文本。
- 自定义分行中可拖动 API 项、硬件指标及时间/日期/数量字段。编辑区字段等大排列；普通分行显示按列统一宽度，预览与悬浮窗保持一致。所有字段均可“移除所选字段”，与启用状态无关；移除只影响显示，可通过“添加内容”恢复。删除行会合并内容，新启用且未主动移除的项自动追加。
- 整体模板放在高级选项中，支持 Enter 和“插入换行”按钮；手动分行始终保留，自动换行优先在完整监控项之间发生。
- **监控项**页用于新增、复制、排序、启用、测试和编辑数据源。
- **硬件监控**页可分别勾选使用率、内存容量和温度，设置 1～60 秒采样间隔及温度数据源；保存后生效。

### macOS

环境要求：

- macOS 11 或更高版本
- 已安装带有 `swiftc` 的 Xcode Command Line Tools

构建并运行：

```bash
bash macos/build.sh
open dist/macos/PinPulse.app
```

脚本会生成 `dist/macos/PinPulse.app`。首次启动时，程序会创建：

```text
~/Library/Application Support/PinPulse/config.json
```

通过菜单栏图标或右键单击悬浮窗，可以刷新、显示/隐藏窗口、打开或重新加载配置、切换登录时启动以及退出。macOS 当前通过 JSON 文件配置，尚未移植 Windows 的可视化设置窗口。

## 配置说明

可从 [`config.example.json`](config.example.json) 开始修改。Windows 的有效配置位于 `PinPulse.exe` 旁；macOS 的有效配置位于上文所示的用户 Application Support 目录。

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

### 全局字段

| 字段 | 作用 |
| --- | --- |
| `language` | `zh-CN` 或 `en-US`；省略时按系统语言选择 |
| `refreshSeconds` | 默认刷新间隔，范围为 1～86400 秒 |
| `requestTimeoutSeconds` | 默认请求超时，范围为 3～120 秒 |
| `displayTemplate` | 最终显示格式；通过 Windows 设置保存时必须包含 `{items}` |
| `itemSeparator` | 各监控项结果之间的分隔文本；支持 `\n`、`\t` 转义 |
| `displayRows` | Windows 文字分行布局，可省略；每行是字段引用数组，例如 `[["item:btc","item:eth"],["hardware:cpuUsage","time"]]` |
| `displayExcludedFields` | Windows 主动移除的字段引用数组，例如 `["item:btc","hardware:gpuUsage"]`；切换布局或重新启用时仍保留移除结果 |
| `startWithWindows` | 在两个平台上控制登录时启动；为兼容既有配置而保留了这个历史字段名 |
| `windowMaxWidth` | Windows 最大宽度（像素）；`0` 表示随内容自动调整，达到上限后按换行设置换行或裁切 |
| `windowMaxHeight` | 兼容手动配置的最大高度（像素）；`0` 表示自动高度，超出上限的内容会被裁切。通过 Windows 设置保存时重置为 `0` |
| `windowFontFamily` / `windowFontSize` / `windowFontColor` / `windowFontBold` | 悬浮窗字体设置 |
| `windowTextWrap` | 兼容手动配置的自动换行开关；关闭后仍保留主动分行。通过 Windows 设置保存时启用 |
| `windowTextAlignment` | 文字对齐方式：`left` 左对齐、`center` 居中（默认）、`right` 右对齐 |
| `windowBackgroundColor` | `#RRGGBB` 格式的背景颜色 |
| `windowBackgroundTransparent` | 为 `true` 时使用透明背景 |
| `windowLeft` / `windowTop` | 窗口位置；拖动窗口后由程序自动维护 |
| `windowDisplayMode` | Windows 显示方式：`floating`（默认，可拖动）或 `taskbar`（固定在主任务栏通知区域旁）；固定模式保留悬浮位置 |
| `taskbarPositionOffset` | Windows 任务栏内的位置，按距可用区域右侧（竖向任务栏为底部）的像素数保存，默认 `0`；拖动后自动维护 |

整体显示模板支持 `{items}`、`{count}`、`{date}` 和 `{time}`。日期格式为 `yyyy-MM-dd`，时间格式为 `HH:mm:ss`。

`displayRows` 中 API 项使用 `item:<id>`，硬件指标使用 `hardware:<指标键>`，也支持 `time`、`date`、`count`。`itemSeparator` 用于行内分隔，`{items}` 接收所有行；无效/停用引用不产生空白行，未分配且未主动移除的启用项追加在末行之后。省略此字段时保持旧版拼接方式。图片仍显示在文字下方，macOS 暂不使用此布局字段。

示例：

```json
"displayTemplate": "[{time}] {items}"
```

```json
"displayTemplate": "共 {count} 项\n{items}"
```

### 硬件监控（Windows）

所有硬件指标默认关闭，在设置中按需勾选。结果追加到 API 数据后，沿用 `itemSeparator`、`displayTemplate` 和窗口样式；`{count}` 包含选中的硬件指标。允许禁用全部 API 项或使用 `"items": []`，仅显示本地硬件数据。

`hardware` 对象支持以下字段，完整默认值见 [`config.example.json`](config.example.json)：

| 字段 | 作用 |
| --- | --- |
| `cpuUsage` / `gpuUsage` / `memoryUsage` | CPU、GPU、物理内存使用率（%） |
| `memoryUsed` | 已用 / 总物理内存（GiB） |
| `gpuMemoryUsed` | 所有显卡的已用专用显存之和（GiB），不包含共享系统内存 |
| `networkUpload` / `networkDownload` | 网络实时上行 / 下行速率；独立开关，默认关闭，以 B/s、K/s、M/s、G/s 简写显示，按 1024 换算 |
| `cpuTemperature` / `gpuTemperature` / `memoryTemperature` | CPU、GPU、内存温度（°C） |
| `refreshSeconds` | 硬件采样间隔，1～60 秒，默认 2 秒；不改变 API 项各自的请求间隔 |
| `sensorUrl` | LibreHardwareMonitor Web 服务器的 JSON 地址，默认 `http://127.0.0.1:8085/data.json` |

CPU 和内存数据通过 Windows API 读取，GPU 使用率/显存通过 Windows 性能计数器读取，无需额外软件。CPU 使用率需要两次采样；GPU 使用率先汇总同一引擎的各进程，再取所有显卡中最忙的引擎，范围为 0～100%。硬件刷新沿用后台工作线程，网络请求耗时可能使实际显示更新推迟。

上下行速率汇总 Windows `Network Interface` 性能计数器中的网络接口，按相邻采样间的字节变化计算，首次采样显示 `--`。这是实时传输速率，不是累计流量；使用硬件刷新间隔，无需温度数据源。多个网络接口同时工作时显示合计，包含系统公开的虚拟网络接口。

温度需另行运行 [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)，在其 Options 菜单中开启 Web 服务器，然后填写对应的 `/data.json` 地址。PinPulse 只读取数据，不安装驱动或自动启动该软件。传感器按 CPU、GPU、内存标识分类，同类取最高温度；内存温度还需硬件提供对应传感器。数据源无法连接、驱动不支持或没有传感器时显示 `--`，不沿用过期温度。接口支持数值型 `RawValue`，也兼容旧版带 °C 的 `Value` 文本（[接口实现](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/master/LibreHardwareMonitor.Windows.Forms/Utilities/HttpServer.cs)）。macOS 暂未接入硬件监控。

### 监控项字段

| 字段 | 作用 |
| --- | --- |
| `type` | `coin`、`exchangeRate`、`httpStatus` 或 `customApi` |
| `symbol` | `coin` 类型使用的币种代码 |
| `baseCurrency` / `quoteCurrency` | `exchangeRate` 类型使用的基础/计价货币 |
| `id` | 稳定且唯一的缓存键 |
| `name` | 显示名称，也是请求失败时的回退标签 |
| `enabled` | 为 `false` 时保留配置但不显示该项 |
| `url` | 请求地址 |
| `method` | HTTP 方法，默认为 `GET` |
| `headers` | JSON 对象形式的请求头 |
| `body` | 非 `GET`/`HEAD` 请求可使用的 UTF-8 请求体 |
| `template` | 用于渲染响应的文本和数据路径 |
| `intervalSeconds` | 单项刷新间隔；设为 `0` 或省略时使用全局值 |
| `timeoutSeconds` | 单项超时时间；设为 `0` 或省略时使用全局值 |

程序按所有已启用监控项中的最短有效间隔唤醒，但只有到达各自刷新时间的监控项才会重新请求。请求失败时会继续显示缓存结果；若从未成功请求，则显示 `<名称>: --`。

内置监控项类型会自动补齐常用配置：

- `coin`：为已知币种生成 Alternative.me 请求和模板。
- `exchangeRate`：根据货币对生成 open.er-api.com 请求和模板。
- `httpStatus`：直接测量 HTTP 状态和响应耗时，不解析 JSON。
- `customApi`：原样使用填写的 URL、请求选项和模板。

### 监控项模板语法

| 语法 | 效果 |
| --- | --- |
| `$.field.path` | 读取嵌套属性 |
| `${$.field.path}` | 路径紧邻标点或其他文本时明确边界 |
| `${$.field.path:0.00}` | 格式化数值 |
| `$.list[0].price` | 读取数组元素 |
| `$.list[-1].price` | 读取最后一个数组元素 |
| `$..price` | 递归查找第一个同名字段 |
| `$$` | 输出字面量 `$` |

找不到值时显示 `--`。旧版监控项中的 `jsonPath` 字段仍可作为 `template` 的别名使用。

## 运行流程

```text
Program / App Delegate
        │
        ├── 读取 config.json，并按最短刷新间隔调度
        │
        └── 数据服务 ──> HTTP 请求 ──> 按监控项缓存
                                  │
                                  └── 单项模板 ──> 整体显示模板
                                                        │
                                                        └── 悬浮窗 + 托盘/菜单栏
```

Windows 默认从 `native/WinMain.cpp` 启动，由原生应用协调悬浮窗、托盘、计时器与设置子进程。`native/Core.cpp` 负责配置、WinHTTP 请求、监控项缓存与模板渲染。工作线程独占数据服务，UI 线程接收结果快照，配置代次用于丢弃保存设置前的过期结果。原有 C# 实现保留用于独立设置程序和托管回退版本。

macOS 版本使用原生 Swift/AppKit 实现相同的数据流，由应用委托协调菜单栏、悬浮面板、配置存储、启动项管理和数据服务。

## 代码结构

```text
PinPulse/
├── README.md                    英文文档
├── README.zh-CN.md              简体中文文档
├── config.example.json          两个平台共用的配置示例
├── build.ps1                    Windows 原生程序与设置程序构建
├── build-managed.ps1            保留的托管版本构建
├── native/
│   ├── WinMain.cpp              原生入口、悬浮窗、托盘、设置子进程
│   ├── Core.cpp / Core.h        配置、HTTP、缓存、图片和模板
│   ├── HardwareMonitor.cpp      Windows 硬件采样和温度数据解析
│   └── vendor/                  固定版本 JSON 库及 MIT 许可证
├── src/
│   ├── Program.cs               设置程序入口、托管版本入口
│   ├── MonitorForm.cs           悬浮窗、托盘菜单、计时器、拖动和绘制
│   ├── SettingsForm.cs          Windows 设置界面和监控项测试
│   ├── AppConfig.cs             配置读取、校验、迁移和类型默认值
│   ├── MonitorService.cs        HTTP 请求、监控项调度/缓存、结果组合
│   ├── HardwareMonitor.cs       托管版硬件采样和共享硬件配置
│   ├── JsonTemplateRenderer.cs  JSON 路径求值和格式化
│   ├── Localization.cs          Windows 中英文界面文本
│   └── StartupManager.cs        Windows 启动文件夹快捷方式管理
├── macos/
│   ├── PinPulse.swift           AppKit UI、配置、网络、模板和本地化
│   └── build.sh                 构建 macOS `.app` 包
└── assets/                      应用图标源文件及生成结果
```

## 兼容性说明

- Windows 和 macOS 继续共用当前的 `items` 与 `window...` 配置结构。macOS Swift 代码和构建脚本未改动；本次在 Windows 上验证，尚未完成 Mac 实机构建或运行测试。
- `tests/template-cases.json` 为原生与托管 Windows 实现共用的模板测试数据；macOS 尚未接入自动化测试。
- 原生模板覆盖现有 JSON 路径子集及常用数字格式（如 `0.00`、`#,##0.##`、`N2`、`F2`、`P2`、`E2`、`D5`），没有实现 .NET 的完整自定义数字格式语言。
- HTTP(S) 重定向最多跟随 5 次，拒绝 HTTPS 降级；跨源重定向不会转发原请求的自定义请求头。
- 为兼容旧版，仍可读取 `apiItems`、`jsonPath` 和 `taskbar...` 字段；保存时会写入当前字段。
- 旧版任务栏锚点和偏移设置在当前自由悬浮窗模式下不再生效。
- 默认公共 API 仅作为示例，可能受服务可用性、频率限制或响应结构变化影响。

### 返回图片（Windows）

接口直接返回 PNG、JPEG、GIF 或 BMP 时会自动显示图片，无需填写图片模板。GIF 显示静态首帧；暂不支持 SVG、WebP。

如果接口返回 JSON，例如 `{"image":"https://example.com/chart.png"}`，将监控项模板设为 `![图片](${$.image})`。也支持相对图片地址和 `data:image/png;base64,...`。可以在模板中同时填写文字和多个图片标记。图片地址的空格和括号需进行 URL 编码；下载图片时不转发 API 请求头。

悬浮窗先显示文字，再按监控项顺序纵向显示图片，保持比例、不放大；尺寸受窗口最大宽高限制，未设置限制时图片按屏幕工作区缩小。“测试监控项”会预览图片。每次响应上限 10 MB，单张图片上限 2000 万像素；下载或解码失败时沿用原有的最近成功结果策略。

# KeyTime

跨平台（Windows / macOS / Linux）每日键鼠统计工具：后台记录**每个键盘按键的按下次数**、**鼠标每个按键的点击次数**、**滚轮滚动格数**，并统计亮屏 / 活跃 / 空闲 / 锁屏 / 熄屏时长；带自适应彩色 TUI、JSON 持久化、CSV / JSON 导出、当前用户登录自启，按 **C# NativeAOT** 设计（无运行时依赖、单可执行文件）。

![.NET](https://img.shields.io/badge/.NET-10.0-512BD4) ![Platform](https://img.shields.io/badge/Windows%20%7C%20macOS%20%7C%20Linux-x64%2Farm64-0078D4) ![AOT](https://img.shields.io/badge/NativeAOT-ready-2EA043)

## 界面预览

100×30 终端下的总览视图（由测试模拟数据生成，`docs/preview-overview.txt`）：

```text
┌──────────────────────────────────────────────────────────────────────────────────────────────────┐
│ ┌─ 键盘按键 ───────────┐ ┌─ 鼠标点击 ──────────┐ ┌─ 滚轮滚动 ──────────┐ ┌─ 活跃时长 ──────────┐ │
│ │ 154 次               │ │ 39 次               │ │ 27 格               │ │ 11s                 │ │
│ │ 50 种按键            │ │ 左 26·右 7·中 3     │ │ 上 16·下 7·横 4     │ │ 亮屏 11s·活跃 100%  │ │
│ └──────────────────────┘ └─────────────────────┘ └─────────────────────┘ └─────────────────────┘ │
├──────────────────────────────────────────────────────────────────────────────────────────────────┤
│  键盘频率 Top 14                                  │  鼠标与滚轮                                  │
│  1. A               25 █████████████████████  16% │ 左键   ████████████████░░░░░░░░      26  67% │
│  2. Space           12 ██████████░░░░░░░░░░░   8% │ 右键   ████░░░░░░░░░░░░░░░░░░░░       7  18% │
│  3. S                8 ███████░░░░░░░░░░░░░░   5% │ 中键   ██░░░░░░░░░░░░░░░░░░░░░░       3   8% │
│  4. D                6 █████░░░░░░░░░░░░░░░░   4% │ 侧键1  █░░░░░░░░░░░░░░░░░░░░░░░       2   5% │
│  5. F                6 █████░░░░░░░░░░░░░░░░   4% │ 侧键2  █░░░░░░░░░░░░░░░░░░░░░░░       1   3% │
│  6. J                6 █████░░░░░░░░░░░░░░░░   4% │ 滚轮 共 27 格                                │
│  7. K                6 █████░░░░░░░░░░░░░░░░   4% │ 上滚   ██████████████░░░░░░░░░░      16  59% │
│  8. L                6 █████░░░░░░░░░░░░░░░░   4% │ 下滚   ██████░░░░░░░░░░░░░░░░░░       7  26% │
│  9. Enter            5 ████░░░░░░░░░░░░░░░░░   3% │ 左滚   █░░░░░░░░░░░░░░░░░░░░░░░       1   4% │
│ 10. LeftShift        5 ████░░░░░░░░░░░░░░░░░   3% │ 右滚   ███░░░░░░░░░░░░░░░░░░░░░       3  11% │
│ 11. 1                4 ███░░░░░░░░░░░░░░░░░░   3% │                                              │
│ 12. 2                4 ███░░░░░░░░░░░░░░░░░░   3% │                                              │
│ 13. 3                4 ███░░░░░░░░░░░░░░░░░░   3% │                                              │
│ 14. Backspace        4 ███░░░░░░░░░░░░░░░░░░   3% │                                              │
├──────────────────────────────────────────────────────────────────────────────────────────────────┤
│  时长统计                                                                                        │
│  亮屏时间 11s   活跃 11s   空闲 0s   锁屏/离开 0s                                                │
│  活跃率 ████████████████████████████████████████████████████████████████████████████████████ 100%│
│  首次输入 11:18:51   最近输入 11:18:58   后台运行 11s                                            │
└──────────────────────────────────────────────────────────────────────────────────────────────────┘
                                                                        2026-12-22 周二 11:19:03
```

更多预览：`docs/preview-keyboard.txt`（全部按键明细，按次数排序、支持翻页）、`docs/preview-overview.txt`。

界面保持简洁并自动刷新：外框顶部不显示标题，原先位于顶部的时钟（`yyyy-MM-dd 周X HH:mm:ss`）已移到最下方快捷键说明行的右侧，内容区整体上移 2 行。今天视图右侧显示当前日期与实时时钟；浏览历史日期时，右侧同一位置改为显示所选日期 `2026-12-21 周一 · 历史`，不再单独占一行，按 `T` 回到今天。数据读取异常时在底部状态行左侧显示 `! 数据读取失败`。**开机自启状态体现在底部快捷键上**：`A 开机自启:开`（绿色，当前 exe 已注册）、`A 开机自启:其他`（黄色，注册的是其他路径）、`A 开机自启:关`（灰色，未开启）。底部快捷键会根据宽度自动简化（例如 100 列时省略 `R 刷新` 并把标签缩短为 `Tab 明细`），确保与右侧时钟不重叠。底部不再显示数据文件路径，按 `O` 即可在资源管理器中打开数据目录并定位到当前查看日期的 JSON 文件。底部“时长统计”为全宽区域，主指标是亮屏时间，并列出活跃、空闲、锁屏/离开（以及熄屏）、活跃率进度条、当天首次/最近输入时间和后台运行时长；本程序只做时长统计，不提供阻止息屏/睡眠的“屏幕常亮”功能。

## 功能

- **键盘**：全局按键监听，按平台原生键码映射为稳定按键名（`A`、`Space`、`LeftShift`、`Num7`、`F12`、`;` 等）；Windows 基于 `WH_KEYBOARD_LL` 并按 `vkCode + 扩展标志 + 扫描码` 区分左右修饰键和小键盘，macOS 基于 `CGEventTap`，Linux 基于 `evdev`。自动重复（长按连发）逐次计数。
- **鼠标**：全局鼠标监听，统计左键、右键、中键、侧键 1、侧键 2；滚轮按 120 单位为一格累计（高精度滚轮/触控板零头会累计，方向反转时清零），支持垂直与水平滚轮。
- **时长**：每个本地自然日记录亮屏、活跃、空闲、锁屏/离开、熄屏、后台运行时长，以及当天首次/最近输入时间。
- **TUI**：256 色 ANSI 仪表盘、CJK 宽字符对齐、`100×30` 四卡片 / `80×30` 紧凑 / `120×36` 三列明细自适应；支持查看历史日期、全部按键明细分页、导出、自启开关，界面按秒自动刷新。终端过小时给出放大提示。
- **后台运行**：`--daemon` 无窗口后台进程；Windows 由隐藏消息窗口负责钩子消息循环、会话/电源通知与定时器，macOS/Linux 由平台输入线程 + 统一调度循环驱动；每 2 秒原子写入当日 JSON，退出/午夜切换/`--stop` 时强制落盘。
- **系统托盘**：Windows 后台采集运行时在任务栏通知区域显示键盘图标；左键单击打开统计界面（自动新建控制台窗口），鼠标悬停显示今日摘要（键盘、鼠标、滚轮、亮屏时间），右键菜单提供 `打开统计界面` / `导出今日 CSV` / `开机自启`（勾选状态）/ 今日摘要 / `退出后台采集`；资源管理器重启后会自动重新添加图标。macOS/Linux 当前通过 TUI 与命令行操作。
- **开机自启**：Windows 写入 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`；macOS 写入 `~/Library/LaunchAgents/com.keytime.daemon.plist`（LaunchAgent）；Linux 写入 `~/.config/autostart/keytime.desktop`（XDG Autostart）。`--install-autostart` / `--uninstall-autostart` / `--autostart-status` 统一管理。
- **NativeAOT**：项目启用 `PublishAot=true`、源生成 JSON、零第三方依赖；GitHub Actions 在 `windows-latest`、`ubuntu-latest`、`macos-latest` 上分别发布对应平台的 AOT 单文件并上传 artifact。

## 快速开始

### 直接运行本地构建（当前机器已生成）

本机缺少 MSVC 链接器，无法在本地完成 NativeAOT 链接，因此本地 `dist\KeyTime.exe` 是**自包含单文件（CoreCLR，非 AOT）**回退构建，可直接运行：

```powershell
# 打开 TUI（会自动拉起后台采集）
.\dist\KeyTime.exe

# 输出一帧纯文本快照（不启动后台，适合脚本/CI）
.\dist\KeyTime.exe --once --width 100 --height 30

# 复制到固定目录、注册开机自启并打开 TUI
.\scripts\install.ps1

# 命令行查看状态 / 停止后台
.\dist\KeyTime.exe --status
.\dist\KeyTime.exe --stop
```

### NativeAOT 可执行文件（GitHub Actions）

仓库已包含 `.github/workflows/build-aot.yml`：推送到 `main`、提交 Pull Request 或手动 `workflow_dispatch` 时，在 `windows-latest`、`ubuntu-latest`、`macos-latest` 三个平台并行执行 NativeAOT 发布与冒烟测试：

```bash
dotnet publish src/KeyTime/KeyTime.csproj -c Release -r <win-x64|linux-x64|osx-arm64|osx-x64> --self-contained true -p:PublishAot=true -p:DebugType=None -p:DebugSymbols=false -o publish/aot
```

成功后从该次 Actions 运行的 **Artifacts** 下载对应平台的产物：`KeyTime-win-x64-aot`（`KeyTime.exe`）、`KeyTime-linux-x64-aot`（`KeyTime`）、`KeyTime-osx-arm64-aot` / `KeyTime-osx-x64-aot`（`KeyTime`），均无 .NET 运行时依赖。Windows 额外附带 `smoke-snapshot` 文本快照。也可以用命令行下载：

```powershell
gh run download --name KeyTime-win-x64-aot --dir .\aot
.\aot\KeyTime.exe --version
```

> 本地运行 `scripts\publish-aot.ps1` 需要先安装 Visual Studio Build Tools 的“使用 C++ 的桌面开发”工作负载（MSVC 链接器 + Windows SDK）；脚本检测不到时会给出提示并退出，不会自动安装系统组件。

## 使用方式

### TUI 快捷键

| 按键 | 作用 |
| --- | --- |
| `Q` / `Esc` | 退出 TUI（后台采集继续运行；`--stop` 才停止后台） |
| `←` / `→`（或 `[` / `]`） | 前一天 / 后一天（不能超过今天） |
| `T` | 回到今天并恢复跟随 |
| `Tab` / `V` | 切换 总览 ⇄ 全部按键明细 |
| `↑` / `↓`（或 `PgUp` / `PgDn`） | 全部按键明细翻页 |
| `A` | 开关开机自启（Windows Run 键 / macOS LaunchAgent / Linux XDG Autostart） |
| `E` | 先刷新落盘，再导出当前查看日期为 CSV 到 `exports/` |
| `O` | 打开数据目录并定位当前查看日期的 JSON 文件（Windows 资源管理器 / macOS 访达 / Linux 文件管理器） |
| `R` / `F5` | 刷新数据；后台未运行时尝试重新拉起 |

TUI 启动时若检测到后台未运行，会自动用当前 exe 拉起 `--daemon`。终端建议至少 `80×26`（宽度 < 92 时四卡片改为 2×2，需要 `80×30`）。

### 命令行

```text
KeyTime.exe                  交互式 TUI（自动拉起后台）
KeyTime.exe --once           输出一帧纯文本快照后退出（不启动后台）
KeyTime.exe --daemon         无窗口后台采集
KeyTime.exe --status         查看后台状态与某天统计（--date yyyy-MM-dd）
KeyTime.exe --stop           停止后台并保存数据
KeyTime.exe --export [csv|json] [--date yyyy-MM-dd] [--out 文件]
KeyTime.exe --install-autostart     注册当前用户登录自启并启动后台
KeyTime.exe --uninstall-autostart   取消登录自启
KeyTime.exe --autostart-status      查看自启注册信息
KeyTime.exe --where          查看 exe、数据、导出、日志路径
KeyTime.exe --version / --help
```

通用选项：`--data-dir <目录>` 自定义数据目录（默认：Windows `%LOCALAPPDATA%\KeyTime`，macOS `~/Library/Application Support/KeyTime`，Linux `$XDG_DATA_HOME/KeyTime` 或 `~/.local/share/KeyTime`）；`--date yyyy-MM-dd` 指定查看/导出日期；`--view overview|keyboard`、`--page N` 指定初始视图/页码（可配合 `--once` 输出快照）；`--width`、`--height` 指定 `--once` 画布尺寸。

## 统计口径

| 字段 | 含义 |
| --- | --- |
| `keyboard.<Key>` | 该按键按下次数（含长按自动重复；Windows 忽略注入事件） |
| `mouseButtons.Left/Right/Middle/X1/X2` | 对应按键按下次数（不把双击消息重复计数） |
| `wheel.Up/Down/Left/Right` | 滚轮/水平滚轮满 120 单位记 1 格，高精度零头累计 |
| `screenOnSeconds` | 亮屏秒数：会话未锁定、未断开且显示器点亮（非关闭） |
| `activeSeconds` | 亮屏且距最近一次有效输入 ≤ 60 秒的秒数 |
| `idleSeconds` | 亮屏但超过 60 秒无输入（或当日尚无输入）的秒数 |
| `lockedSeconds` | 锁屏、UAC 安全桌面、切换用户或会话断开期间的秒数（macOS 使用 CGSession 锁屏状态；Linux 使用 logind `LockedHint`） |
| `screenOffSeconds` | 会话未锁定但显示器关闭的秒数（Windows 来自 `GUID_CONSOLE_DISPLAY_STATE`，macOS 来自 `CGDisplayIsAsleep`） |
| `runtimeSeconds` | 后台采集进程运行秒数（含锁屏） |
| `firstInputAt` / `lastInputAt` / `updatedAt` | 本地时间 `yyyy-MM-dd HH:mm:ss` |

补充说明：

- Windows 默认忽略 `SendInput` / 宏 / 远程注入事件（键盘 `LLKHF_INJECTED`、鼠标 `LLMHF_INJECTED`）；测试时可设 `KEYTIME_COUNT_INJECTED=1`。
- 后台进程被杀或断电时最多丢失约 2 秒数据（正常 `--stop`、注销、午夜切换都会强制落盘）。
- 系统睡眠/休眠唤醒后不会把休眠间隔错误计入屏幕点亮或活跃时长。
- 键盘名称基于平台原生键码，不随输入法/大写锁定改变；macOS 与 Linux 尽量映射到与 Windows 相同的名称（`A`、`Space`、`LeftShift`、`F12` 等）。
- Windows 上以管理员身份运行的窗口可能收不到普通权限进程的低级钩子（受完整性级别/UIPI 影响）；若需要覆盖管理员窗口，可以管理员身份运行 `KeyTime.exe --daemon`（或自行用任务计划程序以最高权限启动）。

## 平台支持

| 能力 | Windows | macOS | Linux |
| --- | --- | --- | --- |
| 键鼠/滚轮采集 | `WH_KEYBOARD_LL` + `WH_MOUSE_LL` 低级钩子 | `CGEventTap`（需在“系统设置 → 隐私与安全性 → 辅助功能”授权） | `/dev/input/event*`（evdev，需 `input` 组或 udev 读权限） |
| 锁屏/亮屏状态 | WTS 会话通知 + 电源通知 | `CGSession` 锁屏状态 + `CGDisplayIsAsleep` | `loginctl` 的 `LockedHint`（亮屏按未锁定计） |
| 开机自启 | `HKCU\...\Run` | `~/Library/LaunchAgents/com.keytime.daemon.plist` | `~/.config/autostart/keytime.desktop` |
| 系统托盘 | ✅ 图标 + 菜单 + 气泡 | —（使用 TUI/CLI） | —（使用 TUI/CLI） |
| 后台采集 | WinExe 隐藏消息窗口 | `--daemon` 后台进程 + POSIX 信号 | `--daemon` 后台进程 + POSIX 信号 |
| NativeAOT 构建 | `win-x64` | `osx-arm64` / `osx-x64` | `linux-x64` |

Linux 权限提示：普通用户默认通常不能读取 `/dev/input/event*`，可将当前用户加入 `input` 组后重新登录（`sudo usermod -aG input $USER`），或为 KeyTime 配置 udev 规则授予读权限。守护进程即使没有输入权限也会正常启动并记录日志，只是不会采集真实输入；`--once`、导出、TUI 手动刷新等功能仍可用。

## 数据与导出

```text
Windows: %LOCALAPPDATA%\KeyTime\
macOS:   ~/Library/Application Support/KeyTime/
Linux:   ~/.local/share/KeyTime/ (或 $XDG_DATA_HOME/KeyTime/)
├─ data\2026-12-22.json        # 每日统计（每 2 秒原子写入）
├─ exports\                    # CSV / JSON 导出
├─ tmp\                        # 原子写入临时文件
└─ daemon.log                  # 后台启动、输入源状态、错误与退出日志（>512 KB 轮转）
```

`data\YYYY-MM-DD.json` 示例（节选）：

```json
{
  "version": 1,
  "date": "2026-12-22",
  "keyboard": { "A": 25, "Space": 12, "Enter": 5, "LeftShift": 5 },
  "mouseButtons": { "Left": 26, "Right": 7, "Middle": 3, "X1": 2, "X2": 1 },
  "wheel": { "Up": 16, "Down": 7, "Left": 1, "Right": 3 },
  "screenOnSeconds": 1800,
  "activeSeconds": 900,
  "idleSeconds": 900,
  "lockedSeconds": 0,
  "screenOffSeconds": 0,
  "runtimeSeconds": 1850,
  "firstInputAt": "2026-12-22 09:01:12",
  "lastInputAt": "2026-12-22 18:22:40",
  "updatedAt": "2026-12-22 18:22:40"
}
```

CSV 为长表格式（UTF-8 带 BOM，便于 Excel 直接打开），列为 `date,category,item,count`，`category` 取值 `keyboard` / `mouse_button` / `wheel` / `summary` / `duration_seconds`。

## 构建

要求：Windows x64 / macOS（x64 或 arm64）/ Linux x64，.NET 10 SDK（`global.json` 固定 `10.0.100`，`rollForward: latestFeature`）。项目会按当前操作系统自动选择 `net10.0-windows`（WinExe）或 `net10.0`（Exe）。仓库根目录提供 Visual Studio 解决方案 `KeyTime.slnx`（新版 XML 格式），可直接用 Visual Studio 打开，也可用 `dotnet` 构建。

```bash
# 普通开发构建（框架依赖，适合本机调试）
dotnet build KeyTime.slnx -c Release
# 或只构建项目
dotnet build src/KeyTime/KeyTime.csproj -c Release

# NativeAOT 发布（按当前平台选择 RID；推荐用 GitHub Actions）
# Windows 需要 MSVC 链接器；Linux 需要 clang 和 zlib1g-dev
dotnet publish src/KeyTime/KeyTime.csproj -c Release -r win-x64 --self-contained true -p:PublishAot=true -o publish/aot
dotnet publish src/KeyTime/KeyTime.csproj -c Release -r linux-x64 --self-contained true -p:PublishAot=true -o publish/aot
dotnet publish src/KeyTime/KeyTime.csproj -c Release -r osx-arm64 --self-contained true -p:PublishAot=true -o publish/aot

# Windows 本机无 MSVC 时的自包含单文件回退（非 AOT，约 70 MB）
.\scripts\publish-local.ps1
```

NativeAOT 兼容性要点：`PublishAot=true`、`InvariantGlobalization=true`；JSON 使用 `JsonSerializerContext` 源生成（已关闭反射序列化）；P/Invoke 使用 `[UnmanagedCallersOnly]` 函数指针与 blittable 结构；无任何 NuGet 第三方依赖。Windows 专属代码（低级钩子、托盘、注册表自启、控制台桥接）均通过 `#if WINDOWS` 条件编译隔离。

## 测试

```powershell
.\tests\smoke.ps1
# 或对发布产物测试
.\tests\smoke.ps1 -Exe .\dist\KeyTime.exe
```

```bash
# Linux / macOS
bash tests/smoke-unix.sh ./publish/aot/KeyTime
```

`tests/smoke-unix.sh` 覆盖 macOS/Linux 的版本与快照、后台守护进程 IPC、模拟键鼠/滚轮计数、落盘、时长累计、CSV 导出与优雅停止。`tests/smoke.ps1` 共 35 项断言，覆盖：

- CLI `--version` / `--help`（确认已无 keep-awake / 屏幕常亮相关内容）、空数据快照行数与列宽；
- 后台启动、单实例、`WH_KEYBOARD_LL` / `WH_MOUSE_LL` 钩子安装、键名映射（50 个按键）、鼠标五键、滚轮 120 单位累计与换向清零；
- 时间字段（亮屏/活跃/空闲/锁屏/熄屏/运行）与首次/最近输入时间持久化、JSON 不含 `keepAwakeSeconds`、重启续算；
- 已移除的 `--keep-awake` 参数被拒绝；
- `--status`（含亮屏时间且不再输出屏幕常亮）、CSV / JSON 导出内容；
- TUI `100×30` 总览、键盘明细两页、`80×30` 紧凑、`120×36` 三列、过小终端提示；
- `--stop` 优雅退出与日志无错误；
- `--install-autostart` / `--autostart-status` / `--uninstall-autostart` 注册表往返（结束自动恢复原值）。

测试专用环境变量（仅测试脚本使用，生产不生效）：

- `KEYTIME_TEST_API=1`：允许本地测试 pipe 发送 `SIMULATE KEY|MOUSE|WHEEL ...`，通过隐藏窗口消息走真实输入处理函数（不依赖物理桌面输入）；
- `KEYTIME_TEST_UNLOCKED=1`：跳过会话锁定/显示器电源状态检测，用于在断开/锁屏的构建机上验证时长累计；
- `KEYTIME_TEST_ISOLATE=1`：忽略真实系统钩子送入的输入，仅统计 `SIMULATE` 事件，避免在活跃桌面上跑测试时被真实键鼠干扰；
- `KEYTIME_COUNT_INJECTED=1`：允许统计注入输入事件。

> 实现备注：TUI 只对输出句柄开启 `ENABLE_VIRTUAL_TERMINAL_PROCESSING`，并在交互启动时显式清除输入句柄的 `ENABLE_VIRTUAL_TERMINAL_INPUT`。后者若开启，Windows Terminal/conhost 会把方向键转换成 `ESC` 序列，导致 `Console.ReadKey` 返回 `Key=None` 及错位的 `KeyChar`（曾出现左右键都变成“减日期”的问题）。同时 TUI 会关闭当前控制台窗口的“快速编辑模式（QuickEdit）”，避免鼠标点击/拖选时标题栏出现“选择 KeyTime”前缀并暂停界面刷新。

> 说明：本次开发环境处于断开的会话（`quser` 状态 `Disc`），无法用真实物理键鼠/SendInput 触发系统钩子回调；因此自动化测试通过 `SIMULATE` 路径验证计数、落盘、导出和 TUI，并检查了系统钩子安装成功。真实桌面会话中的物理输入回调路径与交互式 TUI 的 `AttachConsole`/`ReadKey` 路径尚未在该断开会话下人工验证。

## 项目结构

```text
KeyTime.slnx                     Visual Studio 解决方案（新版 XML 格式，包含 src/KeyTime/KeyTime.csproj）
src/KeyTime/
├─ Program.cs                     CLI 入口与命令分发（按平台选择守护进程宿主）
├─ Core/
│  ├─ AppPaths.cs                 跨平台数据目录与每日文件路径
│  ├─ DailyStats.cs               每日统计模型与时长格式化
│  ├─ StatsStore.cs               原子读写 + 源生成 JSON
│  ├─ CollectorEngine.cs          跨平台采集引擎（计数、滚轮累计、时长、跨日、落盘）
│  ├─ Platform.cs                 输入源/系统状态平台接口
│  ├─ KeyNames.cs                 Windows 虚拟键/扫描码 → 按键名
│  ├─ PlatformKeyNames.cs         Linux evdev / macOS 虚拟键码 → 按键名
│  ├─ DaemonHost.cs               Windows 宿主：隐藏窗口、低级钩子、定时器、会话/电源通知、托盘
│  ├─ PosixDaemonHost.cs          macOS/Linux 宿主：输入线程、调度循环、信号、IPC
│  ├─ Ipc.cs / IpcServer.cs       命名管道控制协议（每数据目录独立通道）
│  ├─ AutoStart.cs                登录自启（Windows Run / macOS LaunchAgent / Linux XDG）
│  ├─ TrayIcon.cs                 Windows 系统托盘图标、摘要提示与右键菜单
│  ├─ DaemonLog.cs                守护日志（>512 KB 轮转）
│  └─ Exporter.cs                 CSV / JSON 导出
├─ Interop/
│  ├─ NativeMethods.cs            Win32 P/Invoke 与结构体（#if WINDOWS）
│  └─ DetachedProcess.cs          后台启动器（Windows CreateProcessW / Unix nohup）
├─ Platform/
│  ├─ ConsoleBridge.cs            控制台桥接（Windows 附加/分配控制台，Unix 透传 ANSI）
│  ├─ LinuxInputSource.cs         Linux /dev/input/event*（evdev）采集
│  ├─ LinuxSystemState.cs         Linux loginctl 锁屏状态
│  └─ MacInputSource.cs           macOS CGEventTap 采集 + CGSession/CGDisplay 状态
├─ Assets/app.ico                 应用与托盘图标（Windows，16–256 多尺寸）
├─ Tui/
│  ├─ Screen.cs                   字符画布、CJK 宽字符、ANSI 渲染
│  ├─ Dashboard.cs                总览/键盘明细/页眉页脚布局
│  └─ TuiApp.cs                   交互循环、按键处理、刷新与提示
tests/smoke.ps1                   Windows 端到端冒烟测试（35 项）
tests/smoke-unix.sh               macOS/Linux 冒烟测试
scripts/                         publish-aot.ps1 / publish-local.ps1 / install.ps1
.github/workflows/build-aot.yml  GitHub Actions 三平台 NativeAOT 构建与 artifact
docs/                            总览与键盘明细预览文本
```

## 已知限制

- 仅支持桌面会话；不统计鼠标移动距离或坐标。
- 系统托盘仅 Windows 实现；macOS / Linux 通过 TUI 和命令行操作。
- macOS 需为 KeyTime 授予“辅助功能”权限才能采集全局键鼠；未授权时守护进程仍可运行但输入采集关闭。
- Linux 通过 `/dev/input/event*` 采集，需要当前用户具备读权限（`input` 组或 udev 规则）；亮屏时长按会话未锁定计，不单独识别显示器关闭。
- 锁屏/会话断开期间不会统计亮屏与活跃输入（系统也不会把该桌面输入送给采集进程）。
- 仅统计亮屏/活跃/空闲/锁屏/熄屏时长，不改变系统息屏或睡眠策略。
- 数据仅保存在本机当前用户目录，无加密与云同步；多用户共享电脑时各自统计各自会话。
- 可执行文件未做代码签名，首次运行可能触发系统安全提示。
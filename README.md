# 拾光便签

> 把重要的事，留在眼前。

**拾光便签（ShiGuang Notes）** 是一款轻巧的 Windows 桌面便签工具，使用 .NET 9 与 WPF 编写。支持多张便签、置顶屏幕、QQ 式靠边隐藏停靠、背景与文字透明度独立调节、低透明鼠标穿透、创建时间、实时倒计时、待办与每日 / 每周 / 每月循环任务、7 套主题、便签中心、系统托盘、全局快捷键、自动保存、备份导入导出、回收站与开机自启。

<p>
  <img src="docs/preview/main.png" width="340" alt="拾光便签主界面">
  <img src="docs/preview/edge-dock.png" width="480" alt="靠边隐藏停靠">
</p>

## 功能特性

### 便签与编辑

- 多张便签同时使用，单实例运行；重复启动会唤醒已有实例的便签中心。
- 直接点击标题或正文即可编辑，停止输入约 0.65 秒后自动保存，右下角显示“保存中…” / “已保存 HH:mm”。
- 窗口支持自由拖拽缩放：最窄 `260`、最矮 `180`，最大 `1100 × 1300`；窄窗与矮窗下自动收起非必要装饰并保持内容可滚动。
- 底部固定显示创建时间（悬停可查看精确到秒），底部状态栏显示保存状态。
- 便签以**悬浮窗**形式运行，不在任务栏占用图标；只有打开便签中心时任务栏才会出现它的窗口按钮，关闭便签中心后图标自动消失。
- 支持复制为新便签、导出为 TXT 文本、移入回收站；回收站支持恢复、彻底删除与清空。

### 置顶与靠边隐藏停靠

- 右上角图钉可随时切换窗口置顶（始终显示在其它窗口最前），状态随便签保存。
- **置顶与未置顶都可以停靠**：把便签拖到当前显示器的外侧边缘（左 / 右 / 上 / 下，距边缘约 12 px 内松手）即可吸附并自动隐藏。
- 停靠后鼠标离开约 0.55 秒，便签滑向边缘收起，只留下一条约 `10 × 72` 的主题色小标签；鼠标移入标签即滑出展开。
- 已置顶的便签滑出、收起后仍保持置顶；停靠过程中切换图钉不会取消停靠，也不会跳回停靠前的位置。
- 正在输入（最近约 1.8 秒内有按键）或打开设置抽屉时不会自动收起；从停靠态拖动标题栏离开边缘即可取消停靠。
- 记住停靠边与停靠前位置，重启后按上次状态恢复；可在设置抽屉中关闭「靠边隐藏停靠」。

### 外观与透明度

- 7 套主题：暖纸、薄荷、雾蓝、樱粉、柠檬、薰衣草、夜墨。
- **背景不透明度 0–100%** 与 **文字不透明度 0–100%** 相互独立，拖动滑块实时生效。
- 打开设置抽屉时隐藏底下的便签内容，抽屉面板同步应用背景 / 文字透明度，拖动滑块无需返回即可直接看到透明变化；顶部提供棋盘格叠加预览。输入框、滑块与按钮保留最低可读对比度，调到 0% 后仍可拖回。
- **低透明穿透**：设置抽屉中可调穿透阈值（步进 5%，默认 20%，0 为关闭），按**背景不透明度**判定。低于阈值时，除顶部置顶、新建、外观设置、收起四个按钮外，整张便签不响应鼠标，可直接点击操作下层软件；鼠标移入这四个按钮时自动恢复可点击，打开设置抽屉时暂停穿透。旧数据缺少该字段时默认按 20% 处理，导入导出会一并保留。
- 正文字号 `12–24 px`，可用按钮或 `Ctrl + 滚轮` 调整；每张便签的外观独立保存。

<p>
  <img src="docs/preview/appearance.png" width="360" alt="外观与设置">
  <img src="docs/preview/ink.png" width="360" alt="夜墨主题">
</p>
<p>
  <img src="docs/preview/manager.png" width="760" alt="便签中心">
</p>

### 倒计时

- 每张便签可设置一个倒计时：名称（可选）+ 目标日期时间，带“1 小时后 / 明天 09:00 / 3 天后 / 下周一 09:00”快捷预设。
- 目标日期支持 `2027-12-27`、`2027/12/27`、`2027.12.27`、`20271227`、`2027年12月27日`，也支持两位年份（如 `27-12-27` 会按 2027 年处理）与全角数字/符号；时间支持 `23:59`、`9:30` 等 24 小时制写法，保存后统一显示为 `yyyy-MM-dd` 与 `HH:mm`。
- 卡片每 250 ms 刷新：大于 0 天显示 `N 天 HH:mm:ss`，不足一天显示 `HH:mm:ss`，并展示目标时刻与“已走过 x%”进度条。
- 到点后通过托盘气泡与系统提示音提醒，点击气泡可打开对应便签；程序未运行时错过的提醒会在下次启动时对 15 分钟内到期的便签补发一次。

### 待办与循环任务

- 任务分为 **待办清单**、**每日循环**、**每周循环**、**每月循环** 四个分区；没有任何任务的循环分区整块隐藏，不占高度。
- 循环任务在进入新周期时自动恢复为未完成：每日任务每天 `00:00` 重置，每周任务周一 `00:00` 重置，每月任务每月 1 日 `00:00` 重置；普通待办不会自动重置。
- 任务输入支持 `Enter` 跳到下一项 / 在末尾新增、空项 `Backspace` 删除、失焦自动清理空项，勾选后文字自动加删除线。
- 标题、正文、任务与倒计时共用一个纵向内容区：
  - **正文非空**：正文自然展开，任务和倒计时依次排在下方。
  - **正文为空、有任务**：自动隐藏正文编辑区，任务上移到标题下方，窗口可以更窄更紧凑；第一个任务分区右侧出现“写正文”入口。
  - **正文与任务都为空**：显示紧凑的“写点什么…”输入区和任务添加入口。
- 内容区整体滚动，窗口再矮也能查看全部任务与倒计时。

<p>
  <img src="docs/preview/recurring.png" width="250" alt="循环任务分区">
  <img src="docs/preview/todo-narrow.png" width="250" alt="待办窄版">
  <img src="docs/preview/short-window.png" width="250" alt="短窗口">
</p>

### 便签中心

- 打开方式：双击托盘图标、按 `Ctrl + Alt + M`，或再次运行程序。
- 左侧筛选：全部便签 / 置顶屏幕 / 含倒计时 / 回收站，均带实时计数。
- 搜索支持空格分隔多个关键词（需同时匹配），匹配标题、正文、倒计时名称与任务文字；`Ctrl + F` 聚焦搜索框，`Esc` 关闭。
- 卡片展示状态徽标（显示中 / 已停靠 / 已收起 / 回收站）、置顶标记、正文预览、倒计时或待办摘要与创建日期。
- 支持导出 / 导入 JSON 备份（导入作为新便签加入，不覆盖现有内容）、显示全部便签与退出程序。

### 快捷键与托盘

| 操作 | 方式 |
| --- | --- |
| 新建便签 | 全局 `Ctrl + Alt + N`；便签内或便签中心 `Ctrl + N`；或点击 `＋` |
| 打开 / 切换便签中心 | 全局 `Ctrl + Alt + M`；或双击托盘图标 |
| 立即保存当前便签 | 便签内 `Ctrl + S`（平时自动保存） |
| 关闭设置抽屉 | `Esc` |
| 调整正文字号 | 正文中按住 `Ctrl` 滚动鼠标滚轮 |
| 托盘右键菜单 | 新建便签、便签中心、显示全部便签、开机自启、退出拾光便签 |

## 快速开始

### 运行环境

- Windows 10 1607（内部版本 14393）及以上 / Windows 11（x64）
- 从源码构建需要 [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)

> .NET 9 桌面运行时最低要求 Windows 10 1607；Windows 7 / 8 / 8.1 以及 Windows 10 1507 / 1511 无法运行当前版本。程序启动时会检测系统版本并给出不兼容提示，低版本系统需要先升级系统。

### 从源码运行

```powershell
dotnet run --project .\ShiGuangNotes.csproj
```

### 构建与发布

普通构建：

```powershell
dotnet build .\ShiGuangNotes.csproj -c Release
```

发布为免安装、自包含的 64 位版本（无需目标机器预装 .NET）：

```powershell
dotnet publish .\ShiGuangNotes.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=false `
  -p:DebugType=None -p:DebugSymbols=false -p:GenerateDocumentationFile=false `
  -o publish --nologo
```

发布目录会生成 `ShiGuangNotes.exe` 以及 5 个原生 DLL（`D3DCompiler_47_cor3.dll`、`PenImc_cor3.dll`、`PresentationNative_cor3.dll`、`vcruntime140_cor3.dll`、`wpfgfx_cor3.dll`）。分发时请将这 6 个文件放在同一目录。

> 请保持 `IncludeNativeLibrariesForSelfExtract=false`。在部分受控 Windows 环境下，开启 `IncludeNativeLibrariesForSelfExtract=true` 的单文件版本会因无法解压原生库到临时目录而启动失败。

### 旧系统兼容适配

程序内置 `Services/SystemCompat.cs` 兼容层，并针对旧版 Windows 10 做了以下处理：

- **自动切换软件渲染**：通过 `RtlGetVersion` 读取真实系统版本；在 Windows 10 及更早系统（含 Windows Server 2016/2019/2022）或远程桌面会话中，创建任何窗口前将 `RenderOptions.ProcessRenderMode` 设为 `SoftwareOnly`，避开旧显卡驱动在 WPF 硬件渲染管线（尤其是透明窗口与阴影）中导致的启动崩溃；Windows 11 仍保持默认硬件渲染。
- **安全模式**：设置环境变量 `SHIGUANG_SAFE_MODE=1`，或以 `ShiGuangNotes.exe --safe-mode` 启动，可在任意系统上强制使用软件渲染。
- **DPI 与原生 API 回退**：`GetDpiForWindow` 改为通过 `NativeLibrary.TryGetExport` 动态解析，缺失时依次回退到 WPF `VisualTreeHelper.GetDpi` 和 GDI `GetDeviceCaps`；窗口裁剪（`SetWindowRgn` / `CreateRectRgn`）与鼠标穿透样式（`SetWindowLong` / `SetWindowPos`）封装为安全调用，失败不会抛出异常。
- **启动兜底**：数据加载、托盘显示、全局快捷键、开机自启、便签窗口创建与便签中心打开均有独立异常保护；单个组件失败时记录日志并继续运行，不会直接启动崩溃。所有可见便签都创建失败时会弹出兼容模式提示。
- **托盘图标兜底**：通过 `Shell_NotifyIconGetRect` 校验图标是否真正注册；若开机自启时任务栏尚未就绪，`TrayService` 会自动重新发送 `NIM_ADD` 重试（前约 16 秒每 0.8 秒一次，之后每 5 秒一次）；同时监听 `TaskbarCreated` 广播，资源管理器重启后自动恢复托盘图标。关闭最后一张可见便签时托盘弹出一次“已隐藏在托盘”的提示气泡，提示可双击托盘图标或再次运行程序打开便签中心。
- **兼容清单**：`app.manifest` 声明 Windows 7 / 8 / 8.1 / 10 / 11 的 `supportedOS`，DPI 使用 `PerMonitorV2, PerMonitor` 有序回退，并保留 `dpiAware=true/pm` 供旧系统回退。
- **排障日志**：每次启动覆盖写入 `Data\compat.log`（系统版本、进程位数、完整性级别、远程会话、渲染模式、安全模式）；`Data\error.log` 中每条异常也会附带同样的环境信息。若 `Integrity=Low`，说明程序位于低完整性目录（如带 Low Mandatory Level 标签的项目文件夹），托盘图标和开机自启会受限，可用 `icacls "<文件夹>" /setintegritylevel (OI)(CI)Medium /T` 修复目录标签后重启。

## 数据与备份

程序采用**便携模式**，所有数据保存在程序目录的 `Data` 文件夹内，复制整个程序文件夹即可迁移：

| 文件 | 说明 |
| --- | --- |
| `notes.json` | 便签内容、待办与循环任务（含周期类型与完成周期）、倒计时、位置与外观设置；`DockEdge` 记录停靠边缘（`none` / `left` / `right` / `top` / `bottom`） |
| `notes.bak.json` | 每次保存前自动保留的上一版备份 |
| `settings.json` | 程序设置（开机自启、靠边隐藏停靠开关等） |
| `error.log` | 仅在发生异常时生成，便于排查；每条异常附带系统与渲染模式信息 |
| `compat.log` | 每次启动覆盖写入，记录系统版本、进程位数、完整性级别、是否远程会话、WPF 渲染模式与是否安全模式，便于低版本系统与权限问题排障 |

- 保存流程为“写入临时文件 → 备份上一版 → 原子替换”，尽量避免崩溃或断电造成数据损坏。
- `notes.json` 损坏时会自动隔离为 `notes.json.corrupt-时间戳` 并以空白数据启动。
- 开机自启写入当前用户注册表 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 下的 `ShiGuangNotes` 值；可在便签中心左下角或托盘菜单中随时开关。
- 卸载：关闭开机自启后删除程序文件夹即可。

## 项目结构

```text
.
├─ App.xaml / App.xaml.cs          # 应用入口、单实例、保存调度、倒计时与托盘协调
├─ ShiGuangNotes.csproj            # 项目配置（net9.0-windows / WPF / WinForms 托盘）
├─ app.manifest                    # 多版本 supportedOS、PerMonitorV2/PerMonitor 与旧系统 DPI 回退
├─ Assets/
│  └─ app.ico                       # 多尺寸应用图标
├─ Models/
│  ├─ AppSettings.cs                # 程序设置与备份包模型
│  ├─ ChecklistItem.cs              # 待办 / 循环任务模型与周期计算
│  ├─ NoteModel.cs                  # 便签模型、停靠边与窗口尺寸约束
│  └─ NoteTheme.cs                  # 7 套主题定义
├─ Services/
│  ├─ DataService.cs                # 便携数据读写、原子保存、导入导出与兼容环境日志
│  ├─ SystemCompat.cs               # 旧系统兼容层：系统版本探测、软件渲染切换、DPI/窗口/穿透安全回退
│  ├─ CountdownInput.cs             # 倒计时日期 / 时间输入解析（多格式、两位年份、全角兼容）
│  ├─ HotkeyService.cs              # 全局快捷键注册
│  ├─ StartupManager.cs             # 开机自启项管理
│  └─ TrayService.cs                # 系统托盘图标与菜单
├─ Themes/
│  └─ Base.xaml                     # 通用控件样式
├─ Windows/
│  ├─ NoteWindow.xaml(.cs)          # 便签主窗口：编辑、任务、倒计时、停靠、低透明穿透、抽屉
│  └─ ManagerWindow.xaml(.cs)       # 便签中心：筛选、搜索、回收站与备份
├─ Tools/
│  ├─ compose_preview.ps1           # 将窗口截图合成为圆角阴影预览图
│  └─ make_icon.ps1                 # 生成 Assets/app.ico
└─ docs/preview/                    # README 使用的界面预览图
```

## 开发提示

- 调试多开时，可设置环境变量 `SHIGUANG_INSTANCE_SUFFIX`（例如 `sgnote`），使单实例互斥量、唤醒事件与开机自启值名互相隔离；正常使用请勿设置，此时自启项值名为 `ShiGuangNotes`。
- 程序默认将 `Data` 放在可执行文件所在目录；调试多个实例时请复制可执行目录，避免共用同一份数据。
- 需要验证低版本系统兼容模式时，可设置 `SHIGUANG_SAFE_MODE=1` 或传入 `--safe-mode`，启动后查看 `Data\compat.log` 中的 `RenderMode=SoftwareOnly` 与 `SafeMode=True`。
- 需要重新生成预览图时，可先截取窗口原始截图，再运行 `pwsh ./Tools/compose_preview.ps1 -In <原图> -Out docs/preview/<名称>.png`。

## 许可证

本项目基于 [GNU General Public License v3.0](LICENSE) 开源。
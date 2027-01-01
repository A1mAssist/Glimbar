# Glimbar 开发指南

[English](DEVELOPMENT.md) · 简体中文 · [README](../README.zh-CN.md) · [架构导航](ARCHITECTURE.md)

本指南包含构建、渲染检查与本地发布命令。所有 PowerShell 命令均在仓库根目录运行。

## 开发环境

- 在 Windows x64 上使用 .NET 10 SDK。桌面项目目标为 `net10.0-windows10.0.19041.0`；Glimbar 的桌面体验以 **Windows 10 22H2（build 19045）** 与 **Windows 11 x64** 为验证基线。这两项是最低与推荐验证基线；更旧的 Windows 10 构建（包括 19041 目标框架基线）尚未完成全量验证。
- 依赖框架的构建需要 .NET 10 Desktop Runtime。
- 首次构建从 NuGet 恢复依赖，版本统一放在 [Directory.Packages.props](../Directory.Packages.props)。
- 图标导出需要带 librsvg 的 ImageMagick 7。
- 发布打包需要 Velopack CLI `1.2.161`（`dotnet tool install --global vpk --version 1.2.161`）。

### Windows 10 兼容性

Windows 10 支持以 build 19045 为验证基线。修改以下区域时请保留对应降级行为和已知限制：

- [`AcrylicWindowTarget.IsSupported()`](../src/Glimbar/Platform/Graphics/AcrylicWindowTarget.cs) 在 build 22000 以下返回 false（测试模式除外）。[`ThemePalette`](../src/Glimbar/Platform/Graphics/ThemePalette.cs) 会隐藏 Acrylic，并把已保存的 `acrylic` 选择映射为 `Black`；不要改用旧版 AccentPolicy 模糊作为替代。
- [`WindowCaptureService.IsCaptureSupported()`](../src/Glimbar/Platform/Graphics/WindowCaptureService.cs) 在 build 22000 以下禁用窗口级无边框捕获。Glass 会回退到 [`ScreenCaptureService`](../src/Glimbar/Platform/Graphics/ScreenCaptureService.cs) 中的普通屏幕捕获（桌面复制或 GDI 屏幕复制）；没有可用画面时渲染器绘制主题纯色底。捕获与录制中的外观可能与 Windows 11 不同。
- Windows 10 的 [`TrayIconVisibilityReader`](../src/Glimbar/Shell/Taskbar/TrayIconVisibilityReader.cs) 通过 [`TrayIconStreamsReader`](../src/Glimbar.Core/Taskbar/Model/TrayIconStreamsReader.cs) 读取旧版 `TrayNotify\IconStreams` 可见性。旧版历史记录不含可靠的图标位图或点击身份，因此 [`HiddenTrayIconResolver`](../src/Glimbar/Shell/Taskbar/HiddenTrayIconResolver.cs) 不会用它重建缺失托盘图标，托盘顺序也回退为 ManagedShell 原序而不是根据 `IconStreams` 猜测。
- 不提供 Windows 通知中心镜像；Glimbar 自身的通知、脚本通知与本地集成通知不受影响。
- 开启多屏自定义任务栏且 Glimbar Start 开启时，[`IslandController.StartMenu`](../src/Glimbar/App/IslandController.StartMenu.cs) 默认使用 Glimbar Start 在点击的任务栏位置展开。关闭 Glimbar Start 后，原生 Windows 开始菜单采用系统默认位置（通常是主屏）；Windows 10 不支持把原生 Windows 开始菜单定位到副屏显示。

## 构建

将构建结果放到仓库外：

```powershell
$artifacts = Join-Path $env:TEMP 'Glimbar-build'
dotnet build .\Glimbar.sln -c Release --artifacts-path $artifacts
```

两个项目都启用可空性检查，并把编译警告当作错误。

## 用本地视频检查动态壁纸

准备一段本机可播放的 MP4，以及包含 `Glimbar.exe` 的正常构建。诊断使用隐藏窗口，不会替换系统壁纸。

```powershell
$video = (Resolve-Path -LiteralPath (Read-Host 'MP4 文件路径')).Path
$report = Join-Path $artifacts 'wallpaper-check.txt'
$exe = Join-Path $artifacts 'bin\Glimbar\release\Glimbar.exe'
& $exe --wallpaper-check $video $report 12 copy rest | Out-Null
$exitCode = $LASTEXITCODE
Get-Content -LiteralPath $report
if ($exitCode -ne 0) { throw "Wallpaper check failed with exit code $exitCode" }
```

参数依次为视频路径、报告路径、持续秒数和选项。`copy` 将缩小的画面写到报告旁；`rest` 暂停解码四秒后恢复；可选的 `at=5` 从第五秒开始。报告中应有 `first new frame after waking` 和 `result: plays`。播放报错、缺少首帧或缺少要求的复制画面与唤醒帧时，进程返回非零退出码。

报告中的 CPU 是占**单个核心**的百分比，另有进程私有内存、工作集和显存读数。记录测量结果时保留视频、时长、适配器和选项。参数解析与成功条件见 [WallpaperCheckCommand.cs](../src/Glimbar/Shell/Taskbar/WallpaperCheckCommand.cs)。

## 启动与调试

启动新构建的 EXE 前，先从托盘菜单正常退出已有应用。`Local\Glimbar.SingleInstance` 被占用时，第二个交互实例会退出。此前使用过 `UseAppHost=false` 的，需要先重新构建。

```powershell
dotnet build .\Glimbar.sln -c Release --artifacts-path $artifacts
& (Join-Path $artifacts 'bin\Glimbar\release\Glimbar.exe') --settings
```

`--settings` 会正常启动应用并打开设置。启动会初始化托盘和后台服务，也可能修复快捷方式与启动项。需要独立用户配置时，使用另一个 Windows 账户。命令行解析见 [StartupCommandLine.cs](../src/Glimbar/App/StartupCommandLine.cs)，启动和单实例入口见 [Program.cs](../src/Glimbar/App/Program.cs)。

## 配置、日志与智能体钩子

未打包构建使用 `%APPDATA%\Glimbar\settings.json` 和 `%APPDATA%\Glimbar\glimbar.log`。打包版本的日志可能重定向到 `%LOCALAPPDATA%\Packages\<包族名>\LocalCache\Roaming\Glimbar`；[GlimbarAppDataPaths.cs](../src/Glimbar/Windowing/GlimbarAppDataPaths.cs) 负责确定实际日志位置。

跟踪配置修改时，从 [AppSettings.Persistence.cs](../src/Glimbar/App/AppSettings.Persistence.cs) 的 `SettingsStore` 进入，再看 [IslandController.Settings.cs](../src/Glimbar/App/IslandController.Settings.cs) 的 `ApplySettings`。持久化字段应保持 JSON 含义稳定并提供默认值。[GlimbarLocalization.cs](../src/Glimbar/Windowing/GlimbarLocalization.cs) 管理 `auto`、`en` 和 `zh-Hans`，英文原文是翻译键。

启动前设置 `GLIMBAR_LOOP_DEBUG=1`，可记录循环耗时与组件定时器唤醒、绘制、提交次数。[IslandController.LoopDiagnostics.cs](../src/Glimbar/App/IslandController.LoopDiagnostics.cs) 中的 `mem=` 来自 `GC.GetTotalMemory(false)`，表示托管内存。组件调度见 [IslandController.WidgetRendering.cs](../src/Glimbar/App/IslandController.WidgetRendering.cs)。

AI 智能体设置页提供 Claude Code、Codex、Antigravity、Gemini CLI、GitHub Copilot CLI、Oh My Pi、Pi、Kiki、Kimi Code、Qwen Code、DeepSeek Harness、OpenCode、ZCode 和按名称添加的自定义智能体。连接内置智能体会修改该智能体自己的钩子/配置文件，或安装带托管标记的本地 JS 扩展/插件，并为已有配置文件保留 `.glimbar-backup`，这些路径在 Glimbar 配置目录之外。路径和本机端点见[架构导航](ARCHITECTURE.md#ai-智能体配置)。

## 导出应用图标

可编辑的 SVG 母版是[主图标](../src/Glimbar/Assets/Branding/Glimbar.svg)和[小尺寸图标](../src/Glimbar/Assets/Branding/tray/Glimbar.svg)。`src/Glimbar/Glimbar.Assets.logo-128.png` 和 `src/Glimbar/app.ico` 由维护者用带 librsvg 的 ImageMagick 7 在本地从母版离线导出；ICO 中 20 像素及以下的帧使用小尺寸母版。替换图标后重新构建。

## 发布 Velopack 版本

发布版本只有一个来源：[Directory.Build.props](../Directory.Build.props) 中的 `<Version>`。发布工作流、`vpk` 1.2.161 和两个工程都读取这一值。

推送与 `Directory.Build.props` 完全一致的 `vX.Y.Z` 标签会触发 [`.github/workflows/release.yml`](../.github/workflows/release.yml)。工作流安装 Velopack CLI `1.2.161`，生成框架依赖的 Windows x64 发布目录，运行 `vpk pack` 并把 `net10.0-x64-desktop` 声明为运行时依赖，把安装程序和便携包重命名为带版本号的文件，并同步更新 `assets.win.json`，使 `vpk upload github` 按新文件名上传；随后核对 `releases.win.json` 中完整包哈希，写入 `SHA256SUMS.txt`，将结果上传为工作流产物，并发布 GitHub Release 与更新源；同时附加 `SHA256SUMS.txt` 与 `assets.win.json`。手动触发只打包并上传工作流产物，不创建 GitHub Release。

正式版还会镜像到 [Gitee](https://gitee.com/A1mAssist/Glimbar/releases)。Gitee 不重新构建：它只在校验 SHA-256 后同步 `main`、发布标签、发布说明和 GitHub Release 的七个附件。本地镜像脚本与凭据助手只放在被忽略的 `scripts/` 目录中，并通过 AskKey 的 `Gitee` 凭据（`GITEE_ACCESS_TOKEN`）认证。

Gitee 镜像上传默认滚动清理，正常发布不要传 `--no-rotate`。在 1 GiB 附件配额内，优先清理最旧的完整正式版镜像附件，且必须确认其校验清单与 GitHub 一致、原始下载仍可用。至少保留最近两版完整正式版镜像，保留所有 GitHub 原件以及 Gitee 标签和发布说明。空间允许时为下一版预留容量；除非上传前必须腾空间，否则等新版镜像验证通过后再清理。这是固定发布策略，无需逐版再次确认。

发布输出包含：

- `Glimbar-<版本>-win-Setup.exe`：每用户 Velopack 安装程序，创建桌面与开始菜单快捷方式；缺少 .NET 10 Desktop Runtime 时会先安装运行时。
- `Glimbar-<版本>-win-Portable.zip`：框架依赖的便携版，带有自身 Velopack 更新状态；机器需要预先安装 .NET 10 Desktop Runtime。
- `Glimbar-<版本>-full.nupkg`：供 Velopack 使用的更新包。
- `releases.win.json`、`assets.win.json` 与 `RELEASES`：Velopack 要求的固定名称更新源和资产清单。
- `SHA256SUMS.txt`：其余所有生成文件的 SHA-256 校验和。

如果存在 `docs/release-notes/<版本>.md`，工作流会传给 `vpk pack`，使更新源携带发布说明。`THIRD-PARTY-NOTICES.txt`、`licenses/`、`LICENSE`、字体许可与 `Everything-License.txt` 由 [Glimbar.csproj](../src/Glimbar/Glimbar.csproj) 复制进发布目录。

`Program.Main` 在解析命令和单实例互斥量之前调用 `VelopackApp.Build()...Run()`；`vpk pack` 会验证这一入口，不要移动。安装版与便携版由 [GlimbarUpdateService.cs](../src/Glimbar/Services/Updates/GlimbarUpdateService.cs) 在启动后及 **设置 → 关于 → 更新** 中按所选更新源（自动、GitHub 或 Gitee）检查更新。本地 `bin` 构建不受 Velopack 管理，其更新行会禁用。

推送到 `main` 或创建 Pull Request 时会运行 [`.github/workflows/build.yml`](../.github/workflows/build.yml) 的 Release 构建检查。

## 查找源码

| 内容 | 入口 |
| --- | --- |
| 数据模型、规则、格式化、协议 | [src/Glimbar.Core](../src/Glimbar.Core) |
| WPF、Skia、Direct3D、Windows 集成 | [src/Glimbar](../src/Glimbar) |
| 设置、通知、渲染与常见扩展路径 | [架构导航](ARCHITECTURE.md) |

应用内、脚本与本地集成通知由灵动岛渲染；Windows 通知中心镜像不在当前功能范围内。

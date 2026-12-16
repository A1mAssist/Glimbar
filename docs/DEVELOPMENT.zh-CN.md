# Glimbar 开发指南

[English](DEVELOPMENT.md) · 简体中文 · [README](../README.zh-CN.md) · [架构导航](ARCHITECTURE.md)

本指南包含构建、测试、渲染检查和本地发布命令。所有 PowerShell 命令均在仓库根目录运行。

## 开发环境

- 在 Windows x64 上使用 .NET 10 SDK。桌面项目目标为 `net10.0-windows10.0.19041.0`；Glimbar 的桌面体验面向 Windows 11。
- 依赖框架的构建需要 .NET 10 Desktop Runtime；内嵌网页功能需要 WebView2 Runtime。
- 首次构建从 NuGet 恢复依赖，版本统一放在 [Directory.Packages.props](../Directory.Packages.props)。
- 内嵌 JavaScript 测试使用 Node.js，无需安装 npm 包。图标导出需要带 librsvg 的 ImageMagick 7。

## 构建与测试

将构建结果放到仓库外：

```powershell
$artifacts = Join-Path $env:TEMP 'Glimbar-build'
$tests = '.\tests\Glimbar.Tests\Glimbar.Tests.csproj'
dotnet build .\Glimbar.sln -c Release --artifacts-path $artifacts
dotnet test $tests -c Release --artifacts-path $artifacts --no-build --no-restore
```

只有在相同配置和输出目录已构建后，才使用 `--no-build`。修改代码后先重新构建，或去掉 `--no-build`。三个项目都启用可空性检查，两个生产项目把编译警告当作错误。

已有应用锁定输出文件时，可以保留其运行状态，在新的临时目录测试，并关闭可执行宿主生成：

```powershell
$testArtifacts = Join-Path $env:TEMP ('Glimbar-tests-' + [guid]::NewGuid().ToString('N'))
dotnet test $tests -c Release --artifacts-path $testArtifacts -p:UseAppHost=false --filter 'FullyQualifiedName~StartupCommandLineTests'
```

将筛选条件替换为本次修改涉及的测试类。若使用这份构建生成预览，下文测试命令也要使用 `$testArtifacts` 并带上 `-p:UseAppHost=false`。此模式不生成新的 `Glimbar.exe`；启动新 EXE 前需恢复默认宿主重新构建。

修改手机共享页或浏览器扩展标签页逻辑时，还需运行：

```powershell
node --test .\tests\Glimbar.Tests\OfflinePageScripts.test.mjs
```

这些测试从源码读取脚本，模拟浏览器事件和网络响应，无需连接手机或启动浏览器。

## 生成离屏预览

设置 `GLIMBAR_TEST_RENDER_DIR` 后，渲染测试会保存 PNG：

```powershell
$preview = Join-Path $artifacts 'previews'
$env:GLIMBAR_TEST_RENDER_DIR = $preview
try {
    dotnet test $tests -c Release --artifacts-path $artifacts --filter 'FullyQualifiedName~IslandFrameLayoutTests|FullyQualifiedName~NoticeRenderingTests|FullyQualifiedName~SettingsWindowTests|FullyQualifiedName~IslandRenderingBehaviorTests|FullyQualifiedName~TilePayloadTests'
    Get-ChildItem -LiteralPath $preview -Filter '*.png'
} finally {
    Remove-Item Env:GLIMBAR_TEST_RENDER_DIR -ErrorAction SilentlyContinue
}
```

先检查 `compact-150.png` 和 `widgets-150-100.png`。显示缩放为 150%、应用大小和展开大小均为 100% 时，胶囊本身应为 318 × 54 像素，四组件面板应为 600 × 288 像素。PNG 四周包含透明留白。示例封面下半部的橙色应完整可见，天气和系统状态位于组件第二排。

同一筛选条件还会生成简体中文设置、关于页、快捷键、启动失败提示、通知卡片、双列磁贴及四种媒体进度条样式。每种进度条依次显示正常、悬停和拖动状态。源码示例见 [IslandFrameLayoutTests.cs](../tests/Glimbar.Tests/IslandFrameLayoutTests.cs)、[SettingsWindowTests.cs](../tests/Glimbar.Tests/SettingsWindowTests.cs) 和 [IslandRenderingBehaviorTests.cs](../tests/Glimbar.Tests/IslandRenderingBehaviorTests.cs)。

## 可选 Direct3D 桌面测试

在支持硬件 Direct3D 12 的 Windows 交互桌面运行。测试使用隐藏窗口，输出适配器及软件渲染状态，并要求硬件适配器。未设置启用变量时，这些用例会跳过。

```powershell
$env:GLIMBAR_TEST_DESKTOP_GRAPHICS = '1'
try {
    dotnet test $tests -c Release --artifacts-path $artifacts --filter 'FullyQualifiedName~GraphicsDeviceTests' --logger 'console;verbosity=detailed'
} finally {
    Remove-Item Env:GLIMBAR_TEST_DESKTOP_GRAPHICS -ErrorAction SilentlyContinue
}
```

[GraphicsDeviceTests.cs](../tests/Glimbar.Tests/GraphicsDeviceTests.cs) 覆盖 Skia 提交、交换链缩放、恢复与释放；[GraphicsDeviceTests.Interaction.cs](../tests/Glimbar.Tests/GraphicsDeviceTests.Interaction.cs) 检查收起和展开切换。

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

`--settings` 会正常启动应用并打开设置。启动会初始化托盘和后台服务，也可能修复快捷方式与启动项。需要独立用户配置时，使用另一个 Windows 测试账户。命令行解析见 [StartupCommandLine.cs](../src/Glimbar/App/StartupCommandLine.cs)，启动和单实例入口见 [Program.cs](../src/Glimbar/App/Program.cs)。

## 配置、日志与智能体钩子

未打包构建使用 `%APPDATA%\Glimbar\settings.json` 和 `%APPDATA%\Glimbar\glimbar.log`。打包版本的日志可能重定向到 `%LOCALAPPDATA%\Packages\<包族名>\LocalCache\Roaming\Glimbar`；[GlimbarAppDataPaths.cs](../src/Glimbar/Windowing/GlimbarAppDataPaths.cs) 负责确定实际日志位置。

跟踪配置修改时，从 [AppSettings.Persistence.cs](../src/Glimbar/App/AppSettings.Persistence.cs) 的 `SettingsStore` 进入，再看 [IslandController.Settings.cs](../src/Glimbar/App/IslandController.Settings.cs) 的 `ApplySettings`。持久化字段应保持 JSON 含义稳定并提供默认值。[GlimbarLocalization.cs](../src/Glimbar/Windowing/GlimbarLocalization.cs) 管理 `auto`、`en` 和 `zh-Hans`，英文原文是翻译键。

启动前设置 `GLIMBAR_LOOP_DEBUG=1`，可记录循环耗时与组件定时器唤醒、绘制、提交次数。[IslandController.LoopDiagnostics.cs](../src/Glimbar/App/IslandController.LoopDiagnostics.cs) 中的 `mem=` 来自 `GC.GetTotalMemory(false)`，表示托管内存。组件调度见 [IslandController.WidgetRendering.cs](../src/Glimbar/App/IslandController.WidgetRendering.cs)。

AI 智能体设置页提供 Claude Code、Codex、Antigravity 和按名称添加的自定义智能体。连接内置智能体会修改该智能体自己的钩子文件，并为已有文件保留 `.glimbar-backup`，这些路径在 Glimbar 配置目录之外。Hermes 解析和 YAML 编辑代码仍在仓库中，但当前没有 Hermes 连接卡片。路径和本机端点见[架构导航](ARCHITECTURE.md#ai-智能体与-hermes-配置)。

## 导出应用图标

仓库中的 [Export-Icons.ps1](branding/Export-Icons.ps1) 使用带 librsvg 的 ImageMagick 7。脚本先重新生成 `src/Glimbar/Glimbar.Assets.logo-128.png` 和 `src/Glimbar/app.ico`，再按需将导出文件复制到指定目录。导出后重新构建。

```powershell
.\docs\branding\Export-Icons.ps1 -OutputDirectory (Join-Path $artifacts 'branding')
```

可编辑母版：[主图标](../src/Glimbar/Assets/Branding/Glimbar.svg)和[小尺寸图标](../src/Glimbar/Assets/Branding/tray/Glimbar.svg)。ICO 中 20 像素及以下的帧使用小尺寸母版。

## 发布 Windows x64 自包含目录

```powershell
$publish = Join-Path $artifacts 'publish\Glimbar-win-x64'
dotnet publish .\src\Glimbar\Glimbar.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o $publish
```

分发时保留整个目录及其子目录，包括随构建和发布自动复制到输出根目录的 `LICENSE`（AGPL-3.0-only）。自包含发布包含 .NET，内嵌网页功能仍需要 WebView2 Runtime。SkiaSharp、HarfBuzz、WebView2 的原生资源和 Everything SDK 随程序集输出。字体及其许可位于 [Assets/Fonts](../src/Glimbar/Assets/Fonts)；Everything SDK 许可从 [Assets/Everything/License.txt](../src/Glimbar/Assets/Everything/License.txt) 复制为 `Everything-License.txt`。

## 查找源码

| 内容 | 入口 |
| --- | --- |
| 数据模型、规则、格式化、协议 | [src/Glimbar.Core](../src/Glimbar.Core) |
| WPF、Skia、Direct3D、Windows 集成 | [src/Glimbar](../src/Glimbar) |
| xUnit 与离线脚本测试 | [tests/Glimbar.Tests](../tests/Glimbar.Tests) |
| 设置、通知、渲染与常见扩展路径 | [架构导航](ARCHITECTURE.md) |

监听 Windows 通知中心需要应用包身份和用户授权；应用内通知与离屏预览无需打包。修改接入逻辑前先读 [NotificationListenerService.cs](../src/Glimbar/Platform/Windows/NotificationListenerService.cs)。

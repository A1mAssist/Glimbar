<img src="src/Glimbar/Glimbar.Assets.logo-128.png" alt="Glimbar 深紫叠岛" width="96" height="96" />

# Glimbar 浮光 · 0.1.0-dev

Glimbar 是一个面向 Windows 11 x64 的桌面灵动岛。屏幕顶部的胶囊显示媒体、通知和实时状态，展开后可以控制播放、使用组件或暂存文件。任务栏、动态壁纸、桌面组件和设备集成均可单独配置。

本文覆盖构建、测试、预览与发布。源码分区、调用路径和常见扩展入口见 [架构导航](docs/ARCHITECTURE.md)。仓库：[A1mAssist/Glimbar](https://github.com/A1mAssist/Glimbar)。

## 打开设置

单击时钟旁的叠岛图标即可进入设置，首次启动只显示欢迎页。需要回看操作演示时，可从托盘菜单打开引导。

- 「小组件」集中管理应用内组件。时钟在这里选择世界时钟、模拟时钟或日期时钟，岛内与桌面使用同一款式。
- 「扩展」集中管理直播、性能监控、桌面视觉、联网组件、捕获中心、网页工作区、AI 智能体和工具，搜索可直接跳到对应设置。
- 「捕获中心」可截图、开始或停止录屏、打开保存目录。默认截图快捷键为 `Ctrl+Alt+S`，录屏为 `Ctrl+Alt+Shift+R`。
- 「高级」提供诊断与报告导出。手机文件传输与分享剪贴板分别控制，默认不向手机展示复制的文字。

## 应用启动器与 Everything 文件搜索

开始菜单搜索仍会查找已安装应用、Windows 设置页、最近使用的文件、电源命令、网页搜索和资源管理器搜索。安装并运行 [Everything](https://www.voidtools.com/) 后，还会通过其官方 x64 SDK 把本机索引中匹配的文件加入「Everything results」分组，默认开启；可在「设置 → 扩展 → 工具 → 文件搜索」关闭。关闭或 Everything 未运行时，其余搜索与回退行为保持不变。

## 在 Windows x64 上构建

主程序目标为 Windows 10 build 19041 及以上，开发使用 x64 .NET 10 SDK，运行需要 .NET 10 Desktop Runtime。内嵌网页功能需要 WebView2 Runtime。首次构建需要联网，`dotnet build` 会从 NuGet 恢复主程序和测试项目依赖。

在解决方案目录打开 PowerShell，执行以下命令。构建结果会写到系统临时目录。

```powershell
$artifacts = Join-Path $env:TEMP 'Glimbar-build'
$tests = '.\tests\Glimbar.Tests\Glimbar.Tests.csproj'
dotnet build .\Glimbar.sln -c Release --artifacts-path $artifacts
dotnet test $tests -c Release --artifacts-path $artifacts --no-build --no-restore
```

修改代码后再跑 `dotnet test` 时去掉 `--no-build`，或先重新构建解决方案。三个项目都启用可空性检查，两个生产项目把编译警告当作错误。`.github/workflows/build.yml` 在 Windows 上执行 Release 构建、.NET 测试和离线脚本测试。

修改手机共享页或扩展标签页逻辑时，另用 Node.js 运行内嵌脚本。测试从源码读取脚本，模拟浏览器事件和网络响应，无需安装 npm 包或连接手机。

```powershell
node --test .\tests\Glimbar.Tests\OfflinePageScripts.test.mjs
```

## 预览灵动岛、设置和通知

先看 `$preview` 中的 `compact-150.png` 和 `widgets-150-100.png`。系统缩放为 150%、应用大小和展开大小均为 100% 时，媒体胶囊应为 318 × 54 像素，封面下半部的橙色应完整可见。四组件面板应为 600 × 288 像素，天气和系统状态在第二排。图片四周包含透明留白。

离屏测试还会生成简体中文的常规页、关于页、快捷键、启动失败提示、通知卡片、双列磁贴和四种媒体进度条预览。进度条预览从左到右依次是正常、悬停、拖动。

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

在具备 Direct3D 12 硬件加速的 Windows 桌面上，还可以验证灵动岛收起、展开、再收起时的显卡输出，以及 Skia 提交帧、交换链缩放、故障恢复和跨线程释放。测试使用隐藏窗口，输出中会标明适配器和是否使用软件渲染。默认的无桌面测试会跳过这些用例。

```powershell
$env:GLIMBAR_TEST_DESKTOP_GRAPHICS = '1'
try {
    dotnet test $tests -c Release --artifacts-path $artifacts --filter 'FullyQualifiedName~GraphicsDeviceTests' --logger 'console;verbosity=detailed'
} finally {
    Remove-Item Env:GLIMBAR_TEST_DESKTOP_GRAPHICS -ErrorAction SilentlyContinue
}
```

## 用本地视频检查动态壁纸

准备一段本机可播放的 MP4，运行下面的命令，按提示输入文件路径。诊断使用隐藏窗口，不会替换系统壁纸。`copy` 将缩小的画面写到报告旁，`rest` 暂停解码四秒再恢复。报告中应有 `first new frame after waking` 和 `result: plays`。播放器报错、没有首帧或缺少要求的画面时，进程返回非零退出码。

```powershell
$video = (Resolve-Path -LiteralPath (Read-Host 'MP4 文件路径')).Path
$report = Join-Path $artifacts 'wallpaper-check.txt'
$exe = Join-Path $artifacts 'bin\Glimbar\release\Glimbar.exe'
& $exe --wallpaper-check $video $report 12 copy rest | Out-Null
Get-Content -LiteralPath $report
```

## 启动与调试

```powershell
& (Join-Path $artifacts 'bin\Glimbar\release\Glimbar.exe') --settings
```

`--settings` 会正常启动应用并打开设置页。已有实例占用单实例互斥量时，新进程会退出，调试前先从托盘退出已有实例。启动会初始化托盘和后台服务，并可能更新快捷方式和启动项。需要隔离主账户时，可在另一个 Windows 测试账户运行。

未打包版本使用 `%APPDATA%\Glimbar\settings.json` 和同目录的 `glimbar.log`。跟踪配置修改时，从 `AppSettings.Persistence.cs` 的 `SettingsStore` 和 `IslandController.Settings.cs` 的 `ApplySettings` 进入。

欢迎页和「设置 → 常规 → 语言」提供简体中文、English 和「与 Windows 相同」。默认跟随系统，中文地区使用简体中文，其他地区使用英文。配置只保存在 `%APPDATA%\Glimbar`，应用不会读取或改写其他应用的配置。单实例锁为 `Local\Glimbar.SingleInstance`。诊断和测试环境变量使用 `GLIMBAR_` 前缀。

## 应用图标与发布

应用、任务栏、托盘和欢迎页统一使用深紫「叠岛」图标。运行带 librsvg 的 ImageMagick 7 脚本，从[主母版](src/Glimbar/Assets/Branding/Glimbar.svg)和[小尺寸母版](src/Glimbar/Assets/Branding/tray/Glimbar.svg)导出图标。图标改动后重新构建。自包含包已包含 .NET 运行时，解压整个目录后启动 `Glimbar.exe`。

```powershell
.\docs\branding\Export-Icons.ps1 -OutputDirectory .\artifacts\branding
dotnet publish .\src\Glimbar\Glimbar.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o .\artifacts\Glimbar-0.1.0-dev-win-x64
```

## 工程结构

- `src/Glimbar.Core` 包含数据模型、规则、布局计算、格式化和协议。`src/Glimbar` 包含 WPF、Skia、Direct3D、任务栏和 Windows 服务。`tests/Glimbar.Tests` 是 xUnit 测试工程。
- 依赖版本统一放在 [Directory.Packages.props](Directory.Packages.props)，各项目通过 `PackageReference` 声明所需的包。Windows SDK 和 WinRT 由目标框架提供。SkiaSharp、HarfBuzz、WebView2 和 Everything SDK（`Everything64.dll`）随包自动复制。移动或分发编译结果时保留整个输出目录及其子目录。第三方字体及其许可位于 `src/Glimbar/Assets/Fonts`，Everything SDK 许可位于 `src/Glimbar/Assets/Everything/License.txt`。
- Deck 让手机充当电脑遥控器，配对后可以控制播放、触发快捷键或截图。开发版未提供授权签发服务，因此隐藏了配对入口；手机文件传输与剪贴板分享独立运行。Deck 协议使用请求头 `X-Glimbar` 和签名前缀 `glimbar-deck-cert:`。
- 监听 Windows 通知中心需要应用包身份和用户授权。未打包时，应用内通知和离屏预览仍可用。开发版不执行自动更新检查。

# Glimbar 开发导航

下文中的 `App/`、`Windowing/`、`Rendering/`、`Shell/`、`Platform/` 均位于 [src/Glimbar](../src/Glimbar/)。业务规则在 [src/Glimbar.Core](../src/Glimbar.Core/)，测试类在 [tests/Glimbar.Tests](../tests/Glimbar.Tests/)。构建、启动和离屏预览命令见[开发指南](DEVELOPMENT.zh-CN.md)（[English](DEVELOPMENT.md)）。

## 改一项设置

以通知显示时长 `NotificationSeconds` 为例。在解决方案中查找该属性的引用，可以同时定位默认值、配置规范化、设置页和实际显示位置。

1. 在 `App/AppSettings.cs` 修改默认值。新增持久化属性时，确保配置文件缺少该字段时能得到相同的默认值；发布后的 JSON 字段名应保持稳定。
2. 在 `App/AppSettings.Normalization.cs` 处理取值范围、空值和配置兼容。`App/AppSettings.Persistence.cs` 负责读写、备份、恢复以及提交快照。`App/AppJsonSerializerContext.cs` 声明 `System.Text.Json` 源生成入口，生成的元数据由编译器维护。
3. 在 `Windowing/IslandWindowHost.Settings.Panels.cs` 修改对应行。通用文本、数字和滑块输入位于 `IslandWindowHost.Settings.Editors.cs`。控件提交变更时通过页面提供的更新函数修改当前设置。
4. 欢迎页和设置页都通过 `App/IslandController.Settings.cs` 的 `QueueSettingsEdit` 排队提交单项修改。`DrainSettingsEdits` 按顺序合并编辑，保留同一帧内关闭再开启剪贴板历史时的清空请求。`ApplyPendingSettings` 排队保存最后的快照，`ApplySettings` 更新窗口和服务。`App/SettingsSaveQueue.cs` 后台写入，失败后自动重试，也可点击提示重试。退出时合并剩余编辑，等待正在进行的写入完成，再保存最后的快照。
5. 初次启动与热更新共用 `ApplyPanelAvailability` 设置面板开关。`App/IslandController.NotificationSources.cs` 读取通知时长，`IslandController.NotificationHud.cs` 处理通知浮层。
6. 运行下方测试。窗口测试使用 STA 线程和内存中的配置回调，可模拟编辑、失焦、重置以及跨页面联动。`IslandSettingsTests` 检查更新面板开关后是否保留选中项，调整通知时长是否触发窗口重建。

```powershell
dotnet test .\tests\Glimbar.Tests\Glimbar.Tests.csproj -c Release --filter 'FullyQualifiedName~SettingsNormalizationTests|FullyQualifiedName~SettingsPersistenceTests|FullyQualifiedName~SettingsWindowTests|FullyQualifiedName~IslandSettingsTests'
```

## 在设置中添加入口

`Windowing/IslandWindowHost.Settings.Navigation.cs` 的 `PageOrder` 控制侧栏顺序。扩展的名称、图标、说明和页面 ID 在 `IslandWindowHost.Settings.Extensions.cs` 定义，页面在 `IslandWindowHost.GeneralSettingsPage.cs` 中按需创建。同步更新 `IslandWindowHost.Settings.Index.cs` 和中英文资源，检查搜索结果、返回按钮和从托盘直接打开的路径。使用页面 ID 跳转，例如 `OpenSettingsSection("Web workspace", "Browser extensions")`。

捕获中心通过 `SettingsContext.RunCaptureAction` 连接主线程的 `BeginCapture`，与快捷键共享截图和录屏逻辑。联网组件的配置在 `App/IslandController.Settings.cs` 应用。行情轮询由 `Rendering/PriceTicker.cs` 调度，面板隐藏后仅保留已设预警，锁屏时暂停。网站与汇率的开关由 `App/IslandController.Widgets.cs` 根据组件和计算器状态决定。

## 改通知卡片

系统通知由 `Platform/Windows/NotificationListenerService.cs` 接收。`StartAsync` 需要包身份和用户许可。去重逻辑在 Core 的 `UiSupport/NotificationHistory.cs`，使用 `NotificationHistoryTests` 检查同文通知替换、保留时间和退出后的延迟回调。应用内通知、脚本和录屏结果从 `App/IslandController.NotificationSources.cs` 或 `IslandController.BackgroundServices.cs` 进入。消息分组与展开状态由 `App/NoticeGroupState.cs` 管理，指针命中和操作分发可从 `App/IslandController.Notifications.cs` 跟踪。

| 要改的内容 | 主要文件 | 相邻测试 |
| --- | --- | --- |
| 分组、移除、选中 | `App/NoticeGroupState.cs`、`App/IslandController.Notifications.cs` | `NoticeGroupTests`、`NoticeSelectionTests`、`NoticeQueueTests` |
| 卡片边距、图标、文字 | `Rendering/IslandRenderer.NoticeCard.cs`、`IslandRenderer.NoticeIcons.cs` | `NoticeRenderingTests` |
| 列表、滚动、详情 | `Rendering/IslandRenderer.NoticePanel.cs`、`IslandRenderer.NoticeScroll.cs`、`IslandRenderer.OpenNotice.cs` | `NoticeRenderingTests`、`IslandPanelClicksTests` |
| 顶部短时提示 | `Rendering/IslandRenderer.NotificationHud.cs` | `IslandRenderingBehaviorTests` |

绘制和命中区域应同步调整。检查离屏 PNG 后，同时检查点击、滚动和选中项。离屏图只能说明示例数据的排版，系统通知接入还需要 Windows 通知访问权限。

## 调整媒体标题与短时提示

想给歌名留更多空间，先看 `Rendering/IslandRenderer.CompactMedia.cs` 的 `DrawCompactMedia`。计时器运行时，右侧按实际文字宽度预留空间；其他时候，右侧显示波形。`DrawCompactTrackTitle` 先排歌名，只有歌名完整且剩余宽度足够时才绘制歌手。`DrawCompactVisualizer` 负责条形和像素布局，`GetVisualizerLevel` 计算两者共用的振幅。播放时打开“减少动态效果”会固定每列的高度。

展开后的歌名在 `Rendering/IslandRenderer.MediaPlayback.cs`。`TrackTransition` 决定切歌时的位移和淡入淡出，`DrawScrollingTrackTitle` 控制长标题的停留时间、速度和间隙。`MediaFrameTests` 检查播放时间线，`IslandRenderingBehaviorTests` 检查切歌动画。

音量、亮度和电量等短时提示从 `Rendering/IslandRenderer.Hud.cs` 的 `DrawHud` 分派。`DrawLevelHud` 和 `DrawSideLevelHud` 分别绘制横向和侧边进度条。通知切换在 `Rendering/IslandRenderer.NotificationHud.cs` 的 `AdvanceNotificationSlide`。同一条通知的重绘会延续当前动画，内容相同的新通知仍可触发切换。首次显示、透明度不超过一半或开启“减少动态效果”时，通知直接就位。

```powershell
dotnet test .\tests\Glimbar.Tests\Glimbar.Tests.csproj -c Release --filter 'FullyQualifiedName~IslandRenderingBehaviorTests|FullyQualifiedName~NoticeRenderingTests|FullyQualifiedName~MediaFrameTests'
```

## 从启动跟到一帧绘制

```text
Program.Main                              App/Program.cs
  IslandController.Run                    App/IslandController.Startup.cs
    CreateIslandWindows                   App/IslandController.DisplayLayout.cs
    RunRenderLoop                         App/IslandController.RenderLoop.cs
      IslandWindow.RenderFrame            App/IslandWindow.Rendering.cs
        D3D12CompositionRenderer.RenderFrame
          IslandRenderer.DrawFrame        Rendering/IslandRenderer.Frame.cs
```

`Program` 处理命令行和单实例。`IslandController` 编排服务与各显示器上的窗口。`IslandWindow` 管理单个岛屿的布局、输入和绘制生命周期。`IslandWindowHost` 主要负责设置、弹窗和辅助界面。扩展行为时从对应职责的分片进入，例如 `IslandController.CardWarmUp.cs`、`IslandController.LiveWallpaper.cs` 或 `IslandController.Shutdown.cs`。

`Platform/Graphics/D3D12GraphicsDevice.cs` 管理设备共享和资源释放。`D3D12FenceTimeline.cs` 记录已成功提交的信号，等待预算以毫秒计。`D3D12CompositionRenderer.Adapters.cs` 选择适配器，`.SwapChain.cs` 管尺寸与缓冲区，`.Frames.cs` 负责提交，`.Disposal.cs` 负责释放。`Core` 工程的 `UiSupport/GraphicsAdapterPolicy.cs` 和 `UiSupport/StallRescuePolicy.cs` 集中选择与恢复策略，时间参数使用秒。同步逻辑可单独运行 `GraphicsSynchronizationTests`，隐藏窗口呈现与恢复用 `GraphicsDeviceTests`。

桌面组件和各个岛窗口每轮按需共用一份 `PanelFrame`，定义见 `App/IslandController.PanelContent.cs`。`App/IslandController.WidgetRendering.cs` 按可见性、播放及计时状态调度下一次绘制。设置环境变量 `GLIMBAR_LOOP_DEBUG=1` 后，日志会分别记录组件定时器唤醒、绘制和图片提交次数。用 `DesktopWidgetSchedulingTests` 检查双屏遮挡与恢复，用 `WallpaperRecoveryTests` 检查首帧、黑帧和捕获重试。

`App/IslandController.LoopDiagnostics.cs` 的 `mem=` 使用 `GC.GetTotalMemory(false)`，表示托管内存；动态壁纸诊断另行报告进程私有内存、工作集和显存，CPU 按单核百分比计算。记录测量结果时同时记录功能开关、视频与适配器。诊断命令见[开发指南](DEVELOPMENT.zh-CN.md)。

## AI 智能体与 Hermes 配置

`Windowing/IslandWindowHost.Settings.Agents.cs` 当前创建 Claude Code、Codex、Antigravity 连接卡片，并支持按名称添加自定义智能体。Hermes 的枚举、解析器和 YAML 编辑器仍保留在源码中，当前设置页没有 Hermes 连接卡片。配置写入由 [AgentHookConfigurator.cs](../src/Glimbar/Shell/Taskbar/AgentHookConfigurator.cs) 处理；修改已有文件前会保留 `.glimbar-backup`，这些文件位于智能体自己的目录，并非都在 `%APPDATA%\Glimbar`。

| 智能体 | 配置路径 |
| --- | --- |
| Claude Code | `%USERPROFILE%\.claude\settings.json`，目录可由 `CLAUDE_CONFIG_DIR` 覆盖 |
| Codex | `%USERPROFILE%\.codex\hooks.json`，目录可由 `CODEX_HOME` 覆盖 |
| Antigravity | `%USERPROFILE%\.gemini\config\hooks.json` |
| Hermes（保留的配置代码） | `%LOCALAPPDATA%\hermes\config.yaml`，目录可由 `HERMES_HOME` 覆盖 |

[NotifyEndpointServer.cs](../src/Glimbar/Platform/Windows/NotifyEndpointServer.cs) 只监听 `127.0.0.1`，默认端口为 `47823`，可由 `AppSettings.NotifyPort` 修改。智能体事件进入 `/agent?source=claude|codex|antigravity|hermes|custom`，由 `App/IslandController.AgentEvents.cs` 更新会话；自定义智能体还需匹配已添加名称。Hermes YAML 的 `hooks.outbound` 编辑位于 Core 的 [Deck/Protocol/HermesConfigEditor.cs](../src/Glimbar.Core/Deck/Protocol/HermesConfigEditor.cs)。`AgentHookInstaller` 保留的 `UpsertAntigravityConfig` 等旧入口实际委托给这个编辑器。

## 其他常改模块

| 模块 | 从哪里开始 |
| --- | --- |
| 设置导航、搜索、状态同步 | `Windowing/IslandWindowHost.Settings.Navigation.cs`、`.Settings.Search.cs`、`.SettingsSynchronization.cs` |
| 开始菜单搜索与 Everything | `Windowing/IslandWindowHost.AppLauncherPanel.Search.cs` 合并应用、设置、最近文件、Everything、命令与网页/资源管理器搜索；`Platform/Interop/EverythingFileSearch.cs` 封装官方 SDK，`AppSettings.EverythingSearch` 控制开关并在「设置 → 扩展 → 工具」中显示 |
| 聊天颜色编辑器 | `Windowing/IslandWindowHost.Settings.ChatOverlay.cs` 创建预设色板，`IslandWindowHost.ColorHexEditor.cs` 统一处理回车、点击保存、失焦和离开页面时的提交 |
| 快捷键 | `Windowing/IslandWindowHost.Settings.Hotkeys.cs` 创建设置行，`IslandWindowHost.HotkeyBindingEditor.cs` 处理录入、取消和提交。动作列表在 `Services/Integrations/IslandActionCatalog.cs` |
| 便签和文字组件 | `App/IslandController.WidgetEditors.cs` 将修改排入设置队列。`Windowing/IslandWindowHost.WidgetTextEditor.cs` 负责延迟保存和关闭时提交 |
| 待办 | `Windowing/IslandWindowHost.TodoListEditor.cs` 处理录入与容量提示。`App/IslandController.WidgetEditors.cs` 中的 `ToggleTodoCompletion` 按显示顺序取待办 ID，再按 ID 修改最新列表 |
| 剪贴板片段 | `Windowing/IslandWindowHost.Settings.Snippets.cs` 创建编辑行，`IslandWindowHost.SnippetEditor.cs` 处理提交和删除。`SettingsWindowTests` 验证内容相同的两行能独立修改，删除后旧回调不再写回 |
| 欢迎页与引导 | `App/IslandController.Onboarding.cs` 在普通首次启动时打开欢迎页。`Windowing/IslandWindowHost.WelcomeTour.cs` 处理切页、语言和启动选项。单独的高亮引导从托盘触发，绘制和交互在 `IslandWindowHost.TourSteps.cs` 和 `IslandWindowHost.TourOverlay.cs` |
| 网页扩展设置 | `Windowing/IslandWindowHost.ExtensionSettingsSection.cs` 管理扩展列表和本地文件夹选择，`IslandWindowHost.ExtensionAddDialog.cs` 处理链接与重复添加提示。`Services/Integrations/ExtensionFileCleanup.cs` 等待 WebView 卸载后清理商店扩展，重新安装会取消上次清理 |
| 日期与时钟 | 组件选择使用 `Clock`，`AppSettings.ClockStyle` 选择 `world`、`analog` 或 `date`。`WidgetTypeRules` 解析款式，`Rendering/IslandRenderer.ClockWidgets.cs` 与 `IslandRenderer.DayClock.cs` 负责绘制，`DayClockStyle` 单独控制日期排版 |
| 媒体进度条 | `Rendering/IslandRenderer.MediaTimeline.cs` 计算拖动位置和进度，`IslandRenderer.ProgressStyles.cs` 和 `IslandRenderer.HeartProgress.cs` 绘制对应样式 |
| 性能浮层 | `Rendering/IslandRenderer.PerformanceOverlay.cs` 的 `GetOverlayReadout` 区分读数缺失与零负载，`DrawFrameGraph` 绘制帧耗时曲线 |
| 文件拖放 | `Windowing/OleDropRegistration.cs` 管理窗口注册和释放。`Widgets/TaskbarFileDropTarget.cs` 筛选可固定的程序，`Widgets/ShelfFileDragDrop.cs` 接收与拖出文件。用 `FileDropTests` 检查拖入、离开和放下 |
| 任务栏 | `App/IslandController.TaskbarScene.cs` 生成场景，`Shell/Taskbar/TaskbarOverlayRenderer.*.cs` 分别绘制布局、应用、托盘与状态，`TaskbarShellHost.*.cs` 处理系统事件 |
| 动态壁纸 | `App/IslandController.LiveWallpaper.cs` 编排启动，`Shell/Taskbar/LiveWallpaperPlayer.*.cs` 管理解码与呈现，`Windowing/WallpaperSafetyGuard.cs` 记录异常恢复状态 |
| 界面语言 | `Windowing/GlimbarLocalization.cs` 管理 `auto`、`en` 和 `zh-Hans`。英文原文是翻译键，资源为 `Glimbar.Localization.strings.en.json` 和 `Glimbar.Localization.strings.zh-Hans.json`。`App/IslandController.StartupSettings.cs` 处理 Windows 语言变化 |
| 图形资源 | `Rendering/IconPaths.cs`、`Rendering/ShaderSources.cs`、`Shell/Taskbar/VideoShaderBytecode.cs` |
| 手机传输和脚本磁贴 | `Platform/Windows/PhoneShareServer.cs`、Core 的 `UiSupport/PhonePageResources.cs`、`TilePayload.cs` 和 `TileBoard.cs` |

## 保持数据格式与原生结构稳定

`TwitchLine` 和 `TaskbarPointer` 各自在构造时给 `inputText` 赋初始值，之后该属性与业务属性独立变化。业务代码读取聊天行文本用 `TwitchLine.Text`，绘制任务栏提示用 `TaskbarPointer.Label`。

修改外部协议或持久化属性时，保持消息字段与配置文件字段名的含义稳定，并为新增字段提供默认值或转换。修改原生结构时，核对 x64 字段偏移；`WindowComponentTests` 包含原生结构布局与 WPF 控件行为示例。服务测试可参考 `WeatherServiceTests` 的内存响应，避免让测试依赖真实账户或在线服务。

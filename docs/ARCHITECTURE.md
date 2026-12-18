# Glimbar 开发导航

下文中的 `App/`、`Windowing/`、`Rendering/`、`Shell/`、`Platform/` 均位于 [src/Glimbar](../src/Glimbar/)。业务规则在 [src/Glimbar.Core](../src/Glimbar.Core/)。构建、启动和调试命令见[开发指南](DEVELOPMENT.zh-CN.md)（[English](DEVELOPMENT.md)）。

## 改一项设置

以“显示时刻”开关 `NoticeClockTime` 为例。在解决方案中查找该属性的引用，可以同时定位默认值、配置规范化、设置页和实际显示位置。

1. 在 `App/AppSettings.cs` 修改默认值。新增持久化属性时，确保配置文件缺少该字段时能得到相同的默认值；发布后的 JSON 字段名应保持稳定。
2. 在 `App/AppSettings.Normalization.cs` 处理取值范围、空值和配置兼容。`App/AppSettings.Persistence.cs` 负责读写、备份、恢复以及提交快照。`App/AppJsonSerializerContext.cs` 声明 `System.Text.Json` 源生成入口，生成的元数据由编译器维护。
3. 在 `Windowing/IslandWindowHost.Settings.Panels.cs` 修改对应行。通用文本、数字和滑块输入位于 `IslandWindowHost.Settings.Editors.cs`。控件提交变更时通过页面提供的更新函数修改当前设置。
4. 欢迎页和设置页都通过 `App/IslandController.Settings.cs` 的 `QueueSettingsEdit` 排队提交单项修改。`DrainSettingsEdits` 按顺序合并编辑，只保留最后的快照；剪贴板开关只控制是否捕获新内容，清空历史是设置页的独立确认操作。`ApplyPendingSettings` 排队保存最后的快照，`ApplySettings` 更新窗口和服务。`App/SettingsSaveQueue.cs` 后台写入，失败后自动重试，也可点击提示重试。退出时合并剩余编辑，等待正在进行的写入完成，再保存最后的快照。
5. 初次启动与热更新共用 `ApplyPanelAvailability` 设置面板开关。应用内通知与提示浮层由 `App/IslandController.NotificationSources.cs` 和 `IslandController.NotificationHud.cs` 处理。
6. 在应用内实际修改该项，确认即时生效、重启后保留，并检查相关面板和窗口重建行为。

## 在设置中添加入口

`Windowing/IslandWindowHost.Settings.Navigation.cs` 的 `PageOrder` 控制侧栏顺序。扩展的名称、图标、说明和页面 ID 在 `IslandWindowHost.Settings.Extensions.cs` 定义，页面在 `IslandWindowHost.GeneralSettingsPage.cs` 中按需创建。同步更新 `IslandWindowHost.Settings.Index.cs` 和中英文资源，检查搜索结果、返回按钮和从托盘直接打开的路径。使用页面 ID 跳转，例如 `OpenSettingsSection("Gaming", "Game performance")`。

捕获中心通过 `SettingsContext.RunCaptureAction` 连接主线程的 `BeginCapture`，与快捷键共享截图和录屏逻辑。联网组件的配置在 `App/IslandController.Settings.cs` 应用。行情轮询由 `Rendering/PriceTicker.cs` 调度，面板隐藏后仅保留已设预警，锁屏时暂停。网站与汇率的开关由 `App/IslandController.Widgets.cs` 根据组件和计算器状态决定。

## 改通知卡片

应用内通知、脚本和录屏结果从 `App/IslandController.NotificationSources.cs` 或 `IslandController.BackgroundServices.cs` 进入。消息分组与展开状态由 `App/NoticeGroupState.cs` 管理，指针命中和操作分发可从 `App/IslandController.Notifications.cs` 跟踪。Windows 通知中心镜像不在当前功能范围内。

| 要改的内容 | 主要文件 |
| --- | --- |
| 分组、移除、选中 | `App/NoticeGroupState.cs`、`App/IslandController.Notifications.cs` |
| 卡片边距、图标、文字 | `Rendering/IslandRenderer.NoticeCard.cs`、`IslandRenderer.NoticeIcons.cs` |
| 列表、滚动、详情 | `Rendering/IslandRenderer.NoticePanel.cs`、`IslandRenderer.NoticeScroll.cs`、`IslandRenderer.OpenNotice.cs` |
| 顶部短时提示 | `Rendering/IslandRenderer.NotificationHud.cs` |

绘制和命中区域应同步调整，并检查点击、滚动和选中项。

## 调整媒体标题与短时提示

想给歌名留更多空间，先看 `Rendering/IslandRenderer.CompactMedia.cs` 的 `DrawCompactMedia`。计时器运行时，右侧按实际文字宽度预留空间；其他时候，右侧显示波形。`DrawCompactTrackTitle` 先排歌名，只有歌名完整且剩余宽度足够时才绘制歌手。`DrawCompactVisualizer` 负责条形和像素布局，`GetVisualizerLevel` 计算两者共用的振幅。播放时打开“减少动态效果”会固定每列的高度。

展开后的歌名在 `Rendering/IslandRenderer.MediaPlayback.cs`。`TrackTransition` 决定切歌时的位移和淡入淡出，`DrawScrollingTrackTitle` 控制长标题的停留时间、速度和间隙。

音量、亮度和电量等短时提示从 `Rendering/IslandRenderer.Hud.cs` 的 `DrawHud` 分派。`DrawLevelHud` 和 `DrawSideLevelHud` 分别绘制横向和侧边进度条。通知切换在 `Rendering/IslandRenderer.NotificationHud.cs` 的 `AdvanceNotificationSlide`。同一条通知的重绘会延续当前动画，内容相同的新通知仍可触发切换。首次显示、透明度不超过一半或开启“减少动态效果”时，通知直接就位。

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

`Platform/Graphics/D3D12GraphicsDevice.cs` 管理设备共享和资源释放。`D3D12FenceTimeline.cs` 记录已成功提交的信号，等待预算以毫秒计。`D3D12CompositionRenderer.Adapters.cs` 选择适配器，`.SwapChain.cs` 管尺寸与缓冲区，`.Frames.cs` 负责提交，`.Disposal.cs` 负责释放。`Core` 工程的 `UiSupport/GraphicsAdapterPolicy.cs` 和 `UiSupport/StallRescuePolicy.cs` 集中选择与恢复策略，时间参数使用秒。

桌面组件和各个岛窗口每轮按需共用一份 `PanelFrame`，定义见 `App/IslandController.PanelContent.cs`。`App/IslandController.WidgetRendering.cs` 按可见性、播放及计时状态调度下一次绘制。设置环境变量 `GLIMBAR_LOOP_DEBUG=1` 后，日志会分别记录组件定时器唤醒、绘制和图片提交次数。

`App/IslandController.LoopDiagnostics.cs` 的 `mem=` 使用 `GC.GetTotalMemory(false)`，表示托管内存；动态壁纸诊断另行报告进程私有内存、工作集和显存，CPU 按单核百分比计算。记录测量结果时同时记录功能开关、视频与适配器。诊断命令见[开发指南](DEVELOPMENT.zh-CN.md)。

## AI 智能体配置

`Windowing/IslandWindowHost.Settings.Agents.cs` 当前创建 Claude Code、Codex、Antigravity、Gemini CLI、GitHub Copilot CLI、Oh My Pi、Pi、Kiki、Kimi Code、Qwen Code、DeepSeek Harness、OpenCode、ZCode 连接卡片，并支持按名称添加自定义智能体。配置写入由 [AgentHookConfigurator.cs](../src/Glimbar/Shell/Taskbar/AgentHookConfigurator.cs) 处理；修改已有配置文件前会保留 `.glimbar-backup`，这些文件位于智能体自己的目录，并非都在 `%APPDATA%\Glimbar`。

| 智能体 | 配置路径 |
| --- | --- |
| Claude Code | `%USERPROFILE%\.claude\settings.json`，目录可由 `CLAUDE_CONFIG_DIR` 覆盖 |
| Codex | `%USERPROFILE%\.codex\hooks.json`，目录可由 `CODEX_HOME` 覆盖 |
| Antigravity | `%USERPROFILE%\.gemini\config\hooks.json` |
| Gemini CLI | `%USERPROFILE%\.gemini\settings.json`，配置根可由 `GEMINI_CLI_HOME` 覆盖；在 `hooks` 中维护命名钩子并保留其他配置 |
| GitHub Copilot CLI | `%USERPROFILE%\.copilot\hooks\glimbar-agent.json`，根目录可由 `COPILOT_HOME` 覆盖；独立托管文件，不修改用户 `settings.json` |
| Oh My Pi | `%USERPROFILE%\.omp\agent\extensions\glimbar.js`；支持 `PI_CONFIG_DIR`、`PI_CODING_AGENT_DIR` 与 `OMP_PROFILE` / `PI_PROFILE` 命名配置 |
| Pi | `%USERPROFILE%\.pi\agent\extensions\glimbar.js`；支持 `PI_CODING_AGENT_DIR`（含 `~`），与 Oh My Pi 是独立接入 |
| Kiki | `%USERPROFILE%\.kiki\config.toml`，目录可由 `KIKI_HOME` 覆盖；在 legacy `[[hooks]]` 或 v2 `[[hooks.legacy]]` 中维护带标记的本地命令钩子 |
| Kimi Code | `%USERPROFILE%\.kimi-code\config.toml`，目录可由 `KIMI_CODE_HOME` 覆盖；在 legacy `[[hooks]]` 中维护带标记的本地命令钩子，不修改 v2 配置 |
| Qwen Code | `%USERPROFILE%\.qwen\settings.json`，目录可由 `QWEN_HOME` 覆盖；在 `hooks` 中以 `cmd.exe` exec 形式维护命名钩子并保留其他配置 |
| DeepSeek Harness | `$DSH_HOME\cordis.patch.yml` 的标记块，以及 `$DSH_HOME\glimbar\glimbar-agent.mjs` 本地 Cordis 插件（默认 `$DSH_HOME` 为 `%USERPROFILE%\.dsh`） |
| OpenCode | 配置根目录的 `plugins\glimbar-agent.js`；配置根目录依次取 `OPENCODE_CONFIG_DIR`、`XDG_CONFIG_HOME\opencode` 或 `%USERPROFILE%\.config\opencode` |
| ZCode | `%USERPROFILE%\.zcode\cli\config.json` |

[NotifyEndpointServer.cs](../src/Glimbar/Platform/Windows/NotifyEndpointServer.cs) 只监听 `127.0.0.1`，默认端口为 `47823`，可由 `AppSettings.NotifyPort` 修改。智能体事件进入 `/agent?source=claude|codex|antigravity|omp|deepseek|opencode|zcode|pi|kiki|gemini|copilot|qwen|kimicode|custom`，由 `App/IslandController.AgentEvents.cs` 更新会话；自定义智能体还需匹配已添加名称。Claude Code、Codex、Antigravity、ZCode、Kiki、Gemini CLI、Copilot、Qwen Code 与 Kimi Code 使用各自的配置文件钩子；Oh My Pi、OpenCode 与 Pi 写入独立托管的本地 JS 扩展/插件，Copilot 写入独立托管的 hooks 文件，DeepSeek Harness 在全局 YAML 补丁中维护标记块并加载本地插件。桥接只上报状态，不替用户批准工具调用，也不提供打字控制；Oh My Pi、Pi、Kiki、Kimi Code、Gemini CLI、Copilot、Qwen Code、DeepSeek Harness、OpenCode 与 ZCode 的桥接没有可依赖的 transcript 路径，因此不生成对话预览。Pi 使用 `agent_settled` 判断最终完成，并用 `ui_prompt_start/end` 上报等待用户输入的阶段；Kiki、Gemini CLI、Copilot、Qwen Code 与 Kimi Code 通过本地命令钩子转发标准事件，并在 Glimbar 不可达时仍以 0 退出，避免影响智能体的提示、工具或停止流程。Gemini CLI 使用 PowerShell 转发；Qwen Code 与 Copilot 使用 `cmd.exe` 的 exec 形式避免 Windows shell 差异；Copilot 的 camelCase 载荷通过 `event` 查询参数标识事件，`toolArgs` 同时兼容对象和 JSON 字符串；Kimi Code 只接受 legacy `[[hooks]]` 配置。

## 其他常改模块

| 模块 | 从哪里开始 |
| --- | --- |
| 设置导航、搜索、状态同步 | `Windowing/IslandWindowHost.Settings.Navigation.cs`、`.Settings.Search.cs`、`.SettingsSynchronization.cs` |
| 开始菜单搜索与 Everything | `Windowing/IslandWindowHost.AppLauncherPanel.Search.cs` 合并应用、设置、最近文件、Everything、命令与资源管理器搜索；`Platform/Interop/EverythingFileSearch.cs` 封装官方 SDK，`AppSettings.EverythingSearch` 控制开关并在「设置 → 扩展 → 工具」中显示 |
| 快捷键 | `Windowing/IslandWindowHost.Settings.Hotkeys.cs` 创建设置行，`IslandWindowHost.HotkeyBindingEditor.cs` 处理录入、取消和提交。动作列表在 `Services/Integrations/IslandActionCatalog.cs` |
| 便签和文字组件 | `App/IslandController.WidgetEditors.cs` 将修改排入设置队列。`Windowing/IslandWindowHost.WidgetTextEditor.cs` 负责延迟保存和关闭时提交 |
| 待办 | `Windowing/IslandWindowHost.TodoListEditor.cs` 处理录入与容量提示。`App/IslandController.WidgetEditors.cs` 中的 `ToggleTodoCompletion` 按显示顺序取待办 ID，再按 ID 修改最新列表 |
| 剪贴板片段 | `Windowing/IslandWindowHost.Settings.Snippets.cs` 创建编辑行，`IslandWindowHost.SnippetEditor.cs` 处理提交和删除，内容相同的两行需能独立修改，删除后旧回调不再写回 |
| 欢迎页与引导 | `App/IslandController.Onboarding.cs` 在普通首次启动时打开欢迎页。`Windowing/IslandWindowHost.WelcomeTour.cs` 处理切页、语言和启动选项。单独的高亮引导从托盘触发，绘制和交互在 `IslandWindowHost.TourSteps.cs` 和 `IslandWindowHost.TourOverlay.cs` |
| 日期与时钟 | 组件选择使用 `Clock`，`AppSettings.ClockStyle` 选择 `world`、`analog` 或 `date`。`WidgetTypeRules` 解析款式，`Rendering/IslandRenderer.ClockWidgets.cs` 与 `IslandRenderer.DayClock.cs` 负责绘制，`DayClockStyle` 单独控制日期排版 |
| 媒体进度条 | `Rendering/IslandRenderer.MediaTimeline.cs` 计算拖动位置和进度，`IslandRenderer.ProgressStyles.cs` 和 `IslandRenderer.HeartProgress.cs` 绘制对应样式 |
| 性能浮层 | `Rendering/IslandRenderer.PerformanceOverlay.cs` 的 `GetOverlayReadout` 区分读数缺失与零负载，`DrawFrameGraph` 绘制帧耗时曲线 |
| 文件拖放 | `Windowing/OleDropRegistration.cs` 管理窗口注册和释放。`Widgets/TaskbarFileDropTarget.cs` 筛选可固定的程序，`Widgets/ShelfFileDragDrop.cs` 接收与拖出文件，并处理拖入、离开和放下 |
| 任务栏 | `App/IslandController.TaskbarScene.cs` 生成场景，`Shell/Taskbar/TaskbarOverlayRenderer.*.cs` 分别绘制布局、应用、托盘与状态，`TaskbarShellHost.*.cs` 处理系统事件 |
| 动态壁纸 | `App/IslandController.LiveWallpaper.cs` 编排启动，`Shell/Taskbar/LiveWallpaperPlayer.*.cs` 管理解码与呈现，`Windowing/WallpaperSafetyGuard.cs` 记录异常恢复状态 |
| 界面语言 | `Windowing/GlimbarLocalization.cs` 管理 `auto`、`en` 和 `zh-Hans`。英文原文是翻译键，资源为 `Glimbar.Localization.strings.en.json` 和 `Glimbar.Localization.strings.zh-Hans.json`。`App/IslandController.StartupSettings.cs` 处理 Windows 语言变化 |
| 图形资源 | `Rendering/IconPaths.cs`、`Rendering/ShaderSources.cs`、`Shell/Taskbar/VideoShaderBytecode.cs` |
| 手机传输和脚本磁贴 | `Platform/Windows/PhoneShareServer.cs`、Core 的 `UiSupport/PhonePageResources.cs`、`TilePayload.cs` 和 `TileBoard.cs` |

## 保持数据格式与原生结构稳定

`TaskbarPointer` 在构造时给 `inputText` 赋初始值，之后该属性与业务属性独立变化。绘制任务栏提示用 `TaskbarPointer.Label`。

修改外部协议或持久化属性时，保持消息字段与配置文件字段名的含义稳定，并为新增字段提供默认值或转换。修改原生结构时，核对 x64 字段偏移。服务接入应避免在验证时依赖真实账户或在线服务。

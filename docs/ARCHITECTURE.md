# Glimbar 开发导航

项目保持三个编译边界：

- [Glimbar.Core](../src/Glimbar.Core/)：纯模型、规则、布局、协议和状态机，不依赖 WPF、SkiaSharp 或 Win32。
- [Glimbar.Platform](../src/Glimbar.Platform/)：Win32/COM、图形、录屏、系统集成和平台日志，只依赖 Core。
- [Glimbar](../src/Glimbar/)：WPF 外壳、组合根、功能协调器、窗口服务和绘制器。

应用启动由 `IslandController` 转发到 `App/Runtime/IslandRuntimeComposition.cs`。它按依赖顺序创建各功能协调器，并在需要的地方通过显式的 `Attach...` 方法完成延迟绑定。具体功能由 `App/Features/` 下协调器拥有，窗口由 `Windowing/` 服务拥有，绘制由 `Rendering/Painters/` 的独立 painter 拥有。

## 改一项设置

以“显示时刻”开关 `NoticeClockTime` 为例：

1. 在 [AppSettings.cs](../src/Glimbar/App/AppSettings.cs) 修改默认值，确保旧配置文件缺少该字段时得到相同默认值，并保持发布后的 JSON 字段名稳定。
2. 在 [AppSettings.Normalization.cs](../src/Glimbar/App/AppSettings.Normalization.cs) 处理取值范围、空值和兼容转换；[AppSettings.Persistence.cs](../src/Glimbar/App/AppSettings.Persistence.cs) 与 [AppJsonSerializerContext.cs](../src/Glimbar/App/AppJsonSerializerContext.cs) 负责读写和源生成入口。
3. 设置行位于 `Windowing/SettingsWindowService.Settings.*.cs`；通用文本、数字和滑块编辑器在 [SettingsWindowService.Settings.Editors.cs](../src/Glimbar/Windowing/SettingsWindowService.Settings.Editors.cs)。页面通过 `SettingsContext` 提交单项更新。
4. [SettingsCoordinator.cs](../src/Glimbar/App/Features/Settings/SettingsCoordinator.cs) 的 `QueueSettingsEdit` 把修改交给 `RuntimeSettingsStore`；[SettingsPreferencesCoordinator.cs](../src/Glimbar/App/Features/Settings/SettingsPreferencesCoordinator.cs) 的 `ApplyPendingSettings` / `ApplySettings` 把最新快照应用到窗口与服务，再把快照推回设置页。
5. 持久化由 `RuntimeSettingsStore` 和 [SettingsSaveQueue.cs](../src/Glimbar/App/SettingsSaveQueue.cs) 负责：后台写入失败会重试并显示通知；退出时合并剩余修改、等待正在进行的写入完成。
6. 面板可用性由 [SettingsPreferencesCoordinator.cs](../src/Glimbar/App/Features/Settings/SettingsPreferencesCoordinator.cs) 的 `ApplyPanelAvailability` 统一处理，覆盖首次启动和设置热更新。

## 添加设置页或入口

页面分组和顺序在 [SettingsWindowService.Settings.Navigation.cs](../src/Glimbar/Windowing/SettingsWindowService.Settings.Navigation.cs) 的 `NavigationGroups` / `PageOrder` 中定义。页面由 [SettingsWindowService.GeneralSettingsPage.cs](../src/Glimbar/Windowing/SettingsWindowService.GeneralSettingsPage.cs) 按 ID 创建，具体内容位于相邻的 `Settings.*.cs`。同步更新：

- [SettingsWindowService.Settings.Index.cs](../src/Glimbar/Windowing/SettingsWindowService.Settings.Index.cs) 的搜索索引；
- [SettingsWindowService.Settings.Search.cs](../src/Glimbar/Windowing/SettingsWindowService.Settings.Search.cs) 的搜索行为；
- [SettingsWindowService.Settings.Labels.cs](../src/Glimbar/Windowing/SettingsWindowService.Settings.Labels.cs) 与中英文资源；
- 托盘或协调器中的跳转入口，统一调用 `SettingsCoordinator.OpenSettingsSection(section, item)`。

捕获中心通过 [SettingsContext.cs](../src/Glimbar/Windowing/SettingsContext.cs) 的 `RunCaptureAction` 回到主线程，由 `SettingsCoordinator` 分派到 `CaptureCoordinator`。行情轮询由 [PriceTicker.cs](../src/Glimbar/Rendering/PriceTicker.cs) 调度；网站与汇率组件的开关由 `WidgetCoordinator` 根据设置和计算器状态决定。

## 改通知卡片

通知入队、分组、展开和操作分发由 [NotificationCoordinator.cs](../src/Glimbar/App/Features/Notifications/NotificationCoordinator.cs) 与 [NoticeGroupState.cs](../src/Glimbar/App/NoticeGroupState.cs) 负责。Windows 通知中心镜像不在当前功能范围内。

| 要改的内容 | 主要文件 |
| --- | --- |
| 分组、移除、选中、HUD 队列 | `App/Features/Notifications/NotificationCoordinator.cs`、`App/NoticeGroupState.cs` |
| 卡片边距、图标、文字 | `Rendering/Painters/NotificationPainter.Cards.cs`、`NotificationPainter.cs` |
| 列表、滚动、详情、操作 | `NotificationPainter.Panel.cs`、`NotificationPainter.Scroll.cs`、`NotificationPainter.Actions.cs` |

绘制和命中区域应同步调整，并检查点击、滚动和选中项。

## 调整媒体标题与短时提示

紧凑媒体的布局、歌名和频谱在 [MediaPainter.CompactMedia.cs](../src/Glimbar/Rendering/Painters/MediaPainter.CompactMedia.cs)。计时器运行时，右侧按文字宽度预留空间；其他时候显示波形。播放时开启“减少动态效果”会固定频谱列高。

展开歌词与切歌过渡在 [MediaPainter.Playback.cs](../src/Glimbar/Rendering/Painters/MediaPainter.Playback.cs)；时间轴和音量等控制在 `MediaPainter.Timeline.cs`、`MediaPainter.Controls.cs`。音量、亮度和电量等短时提示由 [HudPainter.cs](../src/Glimbar/Rendering/Painters/HudPainter.cs) 绘制，通知切换动画由 [NotificationPainter.cs](../src/Glimbar/Rendering/Painters/NotificationPainter.cs) 的 `AdvanceNotificationSlide` 处理。

媒体状态、播放控制、歌词和来源过滤由 [MediaCoordinator.cs](../src/Glimbar/App/Features/Media/MediaCoordinator.cs) 及其 partial 负责。

## 从启动跟到一帧绘制

```text
Program.Main                              App/Program.cs
  IslandController.Run                    App/IslandController.cs
    IslandRuntimeComposition.Create       App/Runtime/IslandRuntimeComposition.cs
    LifecycleCoordinator.Run              App/Features/Lifecycle/LifecycleCoordinator.cs
      DisplayCoordinator.CreateIslandWindows
                                          App/Features/Display/DisplayCoordinator.cs
      FrameLoopCoordinator.Run            App/Features/Loop/FrameLoopCoordinator.cs
        PanelFrame.Present                App/Features/Panel/PanelFrame.cs
          IslandWindow.RenderFrame        App/IslandWindow.Rendering.cs
            D3D12CompositionRenderer.RenderFrame
              IslandRenderer.DrawFrame    Rendering/IslandRenderer.Frame.cs
```

`Program` 处理命令行和单实例；`IslandController` 只是运行时组合的薄入口。`LifecycleCoordinator` 管理启动、恢复和退出顺序；`FrameLoopCoordinator` 管理主循环、输入采样、按需同步与帧调度；`IslandWindow` 管理单个显示器的布局、输入和绘制生命周期。

主循环的等待延迟规则在 [FrameScheduling.cs](../src/Glimbar.Core/Common/FrameScheduling.cs)，任务栏可见性规则在 [TaskbarOverlayVisibility.cs](../src/Glimbar.Core/Common/TaskbarOverlayVisibility.cs)。新增功能应增加协调器或 painter，并在组合根显式接线，不要重新引入全局静态状态或向旧的大类追加 partial。跨显示器共享的 `PanelContent` 每帧只构建一份，见 [PanelFrame.cs](../src/Glimbar/App/Features/Panel/PanelFrame.cs)。

桌面组件由 [DesktopWidgetCoordinator.cs](../src/Glimbar/App/Features/Widgets/DesktopWidgetCoordinator.cs) 负责渲染与调度；放置、拖放落点、缩放和排列由 [DesktopWidgetPlacementCoordinator.cs](../src/Glimbar/App/Features/Widgets/DesktopWidgetPlacementCoordinator.cs) 管理，动态壁纸背景帧、区域请求与图片释放由 [DesktopWidgetBackdropCache.cs](../src/Glimbar/App/Features/Widgets/DesktopWidgetBackdropCache.cs) 独占。布局与刷新状态在 [DesktopWidgetState.cs](../src/Glimbar/App/Features/Widgets/DesktopWidgetState.cs)，刷新策略在 [DesktopWidgetPolicy.cs](../src/Glimbar/App/Features/Widgets/DesktopWidgetPolicy.cs)，拖放定位规则在 [WidgetPlacementEngine.cs](../src/Glimbar.Core/Widgets/Data/WidgetPlacementEngine.cs)。设置环境变量 `GLIMBAR_LOOP_DEBUG=1` 后，日志会记录组件定时器唤醒、绘制和图片提交次数。

## 职责所有权

拆分以状态所有权为边界，不按行数横向切：

- 录屏：[ScreenCaptureService.cs](../src/Glimbar.Platform/Platform/Graphics/ScreenCaptureService.cs) 只保留采集线程与调度；[DesktopDuplicationOutput.cs](../src/Glimbar.Platform/Platform/Graphics/DesktopDuplicationOutput.cs) 持有 D3D 输出与帧引用，[DesktopDuplicationCoordinator.cs](../src/Glimbar.Platform/Platform/Graphics/DesktopDuplicationCoordinator.cs) 管理共享输出表、单屏复制/恢复与崩溃计数，[GdiScreenCapture.cs](../src/Glimbar.Platform/Platform/Graphics/GdiScreenCapture.cs) 是 GDI 回退，[BlackFrameHold.cs](../src/Glimbar.Platform/Platform/Graphics/BlackFrameHold.cs) 管理黑帧保持计时。
- 灯饰与雪堆：[LightGarlandPainter.cs](../src/Glimbar.Platform/Platform/Rendering/LightGarlandPainter.cs) 保持静态门面；`LightGarlandPainter.Bulbs.cs` / `.BulbAtlas.cs` 管理灯泡、光晕与图集缓存，`.WireAndLayout.cs` / `.Holly.cs` 管理灯线与冬青，`.SnowDriftGeometry.cs` / `.CornerSnowBankGeometry.cs` / `.SnowDrawing.cs` 管理雪堆几何、缓存和雪花。
- 卡片面板：[CardPanelController.cs](../src/Glimbar/Rendering/CardPanelController.cs) 仍独占模式切换与整体动画推进；[CardPanelModeState.cs](../src/Glimbar/Rendering/CardPanelModeState.cs) / [CardPanelModeRules.cs](../src/Glimbar/Rendering/CardPanelModeRules.cs) 独立模式规则，[CaptureSelectionController.cs](../src/Glimbar/Rendering/CaptureSelectionController.cs) 独占截图选择与滚动弹簧，[CardPanelSpringTargets.cs](../src/Glimbar/Rendering/CardPanelSpringTargets.cs) 只做目标计算。
- 剪贴板历史：[ClipboardHistoryStore.cs](../src/Glimbar/Services/Integrations/ClipboardHistoryStore.cs) 保留捕获状态机与 UI 回调；[ClipboardWin32Bridge.cs](../src/Glimbar/Services/Integrations/ClipboardWin32Bridge.cs) 管 Win32 消息/锁/重试，[ClipboardHistoryPersistence.cs](../src/Glimbar/Services/Integrations/ClipboardHistoryPersistence.cs) 管 DPAPI 与防抖保存，[ClipboardImageCodec.cs](../src/Glimbar/Services/Integrations/ClipboardImageCodec.cs) 管图片编解码；纯规则在 [ClipboardHistoryPolicy.cs](../src/Glimbar.Core/Clipboard/ClipboardHistoryPolicy.cs) 和 [ClipboardPngSize.cs](../src/Glimbar.Core/Clipboard/ClipboardPngSize.cs)。
- 导览：[TourStageRenderer.cs](../src/Glimbar/Windowing/TourStageRenderer.cs) 保留字段所有权、步骤切换与卡片定位；`.Scene.cs`、`.Typography.cs`、`.DemoData.cs`、`.Window.cs` 分别承载场景绘制/命中、字体排版、演示数据和窗口输入生命周期。
- 任务栏：[TaskbarOverlayHost.cs](../src/Glimbar/App/Features/Taskbar/TaskbarOverlayHost.cs) 独占主/副任务栏、TaskbarShellHost、重建与销毁；[TaskbarOverlayCoordinator.cs](../src/Glimbar/App/Features/Taskbar/TaskbarOverlayCoordinator.cs) 只负责帧驱动、可见性、场景刷新和提示渲染。
- 主循环：[FrameLoopCoordinator.cs](../src/Glimbar/App/Features/Loop/FrameLoopCoordinator.cs) 保持单一有序编排器；等待时间规则只在 [FrameScheduling.cs](../src/Glimbar.Core/Common/FrameScheduling.cs)。

循环计时、慢帧和内存诊断由 [PerformanceDiagnosticsCoordinator.cs](../src/Glimbar/App/Features/Diagnostics/PerformanceDiagnosticsCoordinator.cs) 与 `MemoryCoordinator` 记录；动态壁纸诊断另行报告进程私有内存、工作集和显存。诊断命令见[开发指南](DEVELOPMENT.zh-CN.md)。

## AI 智能体

连接卡片位于 [SettingsWindowService.Settings.Agents.cs](../src/Glimbar/Windowing/SettingsWindowService.Settings.Agents.cs)，支持 Claude Code、Codex、Antigravity、Gemini CLI、GitHub Copilot CLI、Oh My Pi、Pi、Kiki、Kimi Code、Qwen Code、DeepSeek Harness、OpenCode、ZCode 和自定义智能体。配置写入统一由 [AgentHookInstaller.cs](../src/Glimbar.Core/Protocol/AgentHookInstaller.cs) 门面处理，协议实现按标准 JSON、TOML、DeepSeek 插件、Copilot、ZCode 和托管 JS bridge 分文件；修改已有配置前保留 `.glimbar-backup`。

[NotifyEndpointServer.cs](../src/Glimbar.Platform/Platform/Windows/NotifyEndpointServer.cs) 只监听 `127.0.0.1`，默认端口 `47823`，可由 `AppSettings.NotifyPort` 修改。[AgentsCoordinator.cs](../src/Glimbar/App/Features/Agents/AgentsCoordinator.cs) 通过 `Wire` 订阅事件，在渲染线程的 `Tick` 中处理待处理信号；会话和 transcript 的纯规则位于 Glimbar.Core 的 `Agents/`。桥接只上报状态，不替用户批准工具调用，也不提供打字控制。

## 其他常改模块

| 模块 | 从哪里开始 |
| --- | --- |
| 设置导航、搜索、状态同步 | `Windowing/SettingsWindowService.Settings.Navigation.cs`、`.Search.cs`、`.Index.cs`、`.Labels.cs` |
| 设置页窗口动画与生命周期 | `Windowing/SettingsWindowService.Settings.WindowAnimation.cs`、`.Lifecycle.cs` |
| 开始菜单搜索与 Everything | `Windowing/AppLauncherPanel.Search.cs`、`AppLauncherPanel.HomeAndFolders.cs`；官方 SDK 封装在 `Glimbar.Platform/Platform/Interop/EverythingFileSearch.cs` |
| 快捷键 | `Windowing/SettingsWindowService.Settings.Hotkeys.cs` 与 `SettingsWindowService.HotkeyBindingEditor.cs`；动作列表在 `Services/Integrations/IslandActionCatalog.cs` |
| 便签和文字组件 | `Windowing/TextEditorService.cs` 负责编辑与延迟保存；`App/Features/Widgets/WidgetCoordinator.cs` 处理设置队列和点击 |
| 待办 | `Windowing/TodoEditorService.cs` 处理录入、排序和容量；`WidgetCoordinator` 负责交互 |
| 剪贴板片段 | `Windowing/SettingsWindowService.Settings.Snippets.cs` 与 `SettingsWindowService.SnippetEditor.cs` |
| 剪贴板历史 | `Services/Integrations/ClipboardHistoryStore.cs` 编排；`ClipboardWin32Bridge.cs`、`ClipboardHistoryPersistence.cs`、`ClipboardImageCodec.cs` 分职责；纯规则在 Core 的 `Clipboard/` |
| 欢迎页与引导 | `App/Features/Onboarding/OnboardingCoordinator.cs` 启动引导；`Windowing/WelcomeTourService.cs`、`WelcomeTourWindow.cs`、`TourStageRenderer.cs`、`TourStep.cs` 负责页面和舞台 |
| 日期与时钟 | `Core/Formatting/WidgetTypeRules.cs` 解析款式；`Rendering/Painters/ClockWidgetPainter.cs` 绘制，`DatePartFormatter` 处理日期排版 |
| 媒体进度条 | `Rendering/Painters/MediaPainter.Timeline.cs`、`MediaPainter.Controls.cs` |
| 性能浮层 | `Rendering/Painters/PerformanceOverlayPainter.cs` 的 `GetOverlayReadout` 与 `DrawFrameGraph` |
| 文件拖放 | `Windowing/OleDropRegistration.cs`；任务栏文件拖放规则在 `Core/Taskbar/` |
| 任务栏 | `App/Features/Taskbar/TaskbarOverlayHost.cs` 管理 overlay 与 ShellHost 生命周期；`TaskbarOverlayCoordinator.cs` 驱动帧与场景刷新，`TaskbarSceneCoordinator.cs` 生成场景；`Shell/Taskbar/TaskbarOverlayRenderer.*.cs` 绘制，`TaskbarShellHost.*.cs` 处理系统事件 |
| 托盘 | `App/Features/Tray/TrayCoordinator.cs` 与 `Shell/Taskbar/TaskbarShellHost.*.cs`；图标提取和恢复规则在 `Core/Taskbar/` |
| 动态壁纸 | `App/Features/Wallpaper/WallpaperCoordinator.cs` 编排；`Shell/Taskbar/LiveWallpaperPlayer.*.cs` 解码与呈现，`Windowing/WallpaperSafetyGuard.cs` 记录异常恢复状态 |
| 界面语言 | `Glimbar.Platform/Platform/Localization/GlimbarLocalization.cs` 与 `Glimbar.Platform/Localization/*.json`；`SettingsPreferencesCoordinator.RefreshLanguageFonts` 刷新字体 |
| 图形资源 | `Rendering/IconPaths.cs`、`Rendering/ShaderSources.cs`、`Shell/Taskbar/VideoShaderBytecode.cs` |
| 录屏与屏幕捕获 | `Glimbar.Platform/Platform/Graphics/ScreenCaptureService.cs` 调度采集；`DesktopDuplicationCoordinator.cs`、`DesktopDuplicationOutput.cs`、`GdiScreenCapture.cs`、`BlackFrameHold.cs` 分责 |
| 节日装饰与雪堆 | `Glimbar.Platform/Platform/Rendering/LightGarlandPainter.*.cs`；静态门面保持 `LightGarlandPainter` 入口，灯泡/灯线/冬青/雪堆几何各自独立 |
| 手机传输和脚本磁贴 | `Glimbar.Platform/Platform/Windows/PhoneShareServer.cs`、Core 的 `UiSupport/PhonePageResources.cs`、`TilePayload.cs`、`TileBoard.cs` |

## 保持数据格式与原生结构稳定

`TaskbarPointer` 在构造时给 `inputText` 赋初始值，之后该属性与业务属性独立变化；绘制任务栏提示使用 `TaskbarPointer.Label`。修改外部协议或持久化属性时，保持消息字段和配置文件字段名的含义稳定，并为新增字段提供默认值或转换。修改原生结构时核对 x64 字段偏移。服务接入应避免在验证时依赖真实账户或在线服务。

架构边界由 [StructureGuardTests.cs](../tests/Glimbar.Core.Tests/StructureGuardTests.cs) 保护：旧的 `IslandWindowHost` / `IslandController` / `IslandRenderer` 入口不能新增 partial 或增长规模，Core 与 Platform 不得反向依赖 UI，平台层不得引用应用层。新增行为优先放进 `App/Features/`、`Windowing/` 或 `Rendering/Painters/` 的明确所有者中。

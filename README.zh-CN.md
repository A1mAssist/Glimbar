<p align="center">
  <img src="src/Glimbar/Assets/Branding/Glimbar.svg" width="112" height="112" alt="Glimbar 深紫叠岛标志">
</p>

<h1 align="center">Glimbar</h1>

<p align="center">把音乐、通知、文件与日常操作，收进 Windows 桌面上的一座岛。</p>

<p align="center">
  <a href="LICENSE"><img alt="许可证：AGPL-3.0-only" src="https://img.shields.io/badge/license-AGPL--3.0--only-8B5CF6?style=flat-square"></a>
  <img alt="Windows 10 22H2 / Windows 11 x64" src="https://img.shields.io/badge/Windows-10%2022H2%20%2F%20Windows%2011%20x64-0078D4?style=flat-square">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4?style=flat-square">
  <img alt="版本 1.4.5" src="https://img.shields.io/badge/version-1.4.5-8B5CF6?style=flat-square">
</p>

<p align="center">简体中文 · <a href="README.md">English</a></p>

Glimbar（简体中文界面显示为「Glimbar 浮光」）在屏幕顶部提供一个可以展开的灵动岛：看正在播放的音乐、查看通知和实时活动，也能随手调节日常控制。按需开启任务栏、应用启动器、桌面组件和扩展，把常用工具放到顺手的位置。

**当前版本：`1.4.5`。** 从 [GitHub Releases](https://github.com/A1mAssist/Glimbar/releases/latest) 或 [Gitee 镜像](https://gitee.com/A1mAssist/Glimbar/releases) 下载 Windows x64 安装程序或便携包，或按下方说明从源码构建。安装版和便携版使用 [Velopack](https://velopack.io/) 检查更新，并可在 **设置 → 关于 → 更新** 中下载并重启安装。

<p align="center">
  <a href="#主要功能">主要功能</a> ·
  <a href="#界面预览">界面预览</a> ·
  <a href="#下载与安装">下载与安装</a> ·
  <a href="#构建与运行">构建与运行</a> ·
  <a href="docs/DEVELOPMENT.zh-CN.md">开发文档</a> ·
  <a href="CHANGELOG.md">更新日志</a> ·
  <a href="PRIVACY.zh-CN.md">隐私说明</a>
</p>

## 主要功能

| 功能 | 可以做什么 |
|---|---|
| **桌面灵动岛** | 在胶囊中显示媒体、Glimbar 自身及本地集成通知、实时活动，以及音量、亮度和电池反馈；展开后使用完整控制与小组件。 |
| **休息宠物** | 在休息中的灵动岛上选择猫、狗、兔子、狐狸或熊猫，搭配七种毛色并可起名字。宠物会坐着、走动、张望、打盹，也会响应点击、悬停和通知；设置页可实时预览。 |
| **任务栏与开始菜单** | 可选的自定义任务栏，支持窗口分组、预览、托盘和应用启动器。选择 **精简 Dock** 可将托盘图标收进一个按钮；媒体控制、时钟显秒均有独立开关。 |
| **菜单栏** | 在 **设置 → 菜单栏** 独立启用。搭配 Windows 任务栏时，**智能共存** 临时自动隐藏任务栏，指针移到屏幕底部即可呼出；**精简共存** 让菜单栏右侧只保留控制中心；**自定义** 可选择状态图标和时钟。开启 **透明菜单栏** 可隐藏顶栏底色和模糊效果，下拉菜单外观不变。部分应用图标可能只在 Windows 系统托盘中显示。搭配 Glimbar 任务栏时，Dock 只保留应用。 |
| **启动台** | 按 `Ctrl+Alt+Space` 全屏浏览应用，无需开启自定义任务栏。输入名称或拼音首字母即可搜索，把一个应用拖到另一个上就能创建文件夹。在 **设置 → 启动台** 可直接打开启动台、显示任务栏按钮，或设置快捷键和手势。 |
| **任务视图与手势** | 按屏幕查看窗口，自定义精确式触摸板的三指、四指操作。在 **设置 → 窗口与手势 → 任务视图与手势** 中可分别开启手势和 Win+Tab 接管。 |
| **应用与文件搜索** | 查找应用、Windows 设置、最近文件和命令。可选的 [Everything](https://www.voidtools.com/) 集成增加索引文件结果，同时保留原有搜索。 |
| **文件与剪贴板** | 暂存文件、使用剪贴板历史；手机通过同一网络下的浏览器收发文件，无需安装配套 App。 |
| **小组件** | 时钟、天气、计时器、系统状态、便笺、待办和代理控制，可选择放在岛内或桌面。 |
| **功能扩展** | 按需开启捕获中心、性能监控、桌面视觉、联网组件与 AI 智能体活动。 |

灵动岛可以只在鼠标悬停时显示。窗口最大化时，可选择继续显示、收成细条，或隐藏到指针靠近边缘再出现。也可另外开启「播放音乐时保持显示」。界面默认跟随 Windows 语言，设置中可选择简体中文或 English。

### 常用操作

在设置中按 `Ctrl+F`，可以用中文、英文或混合关键词查找选项。按回车跳到对应位置。下面加粗的设置名都可以直接搜索。

- **CPU 温度**（性能监控 → 硬件监控，默认关闭）：按提示安装 [PawnIO](https://pawnio.eu/)。使用 Windows 管理员账户时，可选「每次询问」，或选「自动」一次授权，之后随 Glimbar 启动不再弹窗。「自动」模式下，助手断开后会在需要显示温度时尝试重连，不再请求授权。读不到温度时隐藏数值。
- **应用独立音量**（任务栏与 Dock，默认关闭）：在发声应用的图标上滚动调音量，点击扬声器静音。控制中心静音按钮旁的箭头可打开混音器。不接管任务栏也能用混音器。**滚轮切换窗口**可单独开启；两者都开时，按住 Shift 滚动切窗。
- **自动切换到耳机**（实时活动，默认关闭）：接入耳机时切换输出，断开时尝试恢复原设备。手动换设备后不再自动恢复。控制中心蓝牙列表支持查看电量，驱动不支持直接连接时可转到 Windows 设置。
- **活动管理器**：有两项或更多活动时，展开灵动岛即可切换、固定或暂时隐藏活动。**智能场景**默认关闭；自动模式按全屏幻灯片、游戏、通话、专注计时的顺序选择场景。会议时隐藏 Windows 通知正文，演示时收起岛和桌面组件，退出后恢复原偏好。
- **智能选择通知屏幕**和**退出全屏时显示未读摘要**默认关闭。开启 Windows 通知镜像后，可选择在空闲副屏提示，或在全屏结束后查看错过的未读通知。右击铃铛可让岛静音 15 分钟、1 小时或直到当前应用退出。
- **外观预设**：分别保存日间和夜间外观后可按本地时间切换。任务栏的大小、图标占比和自动隐藏也可以按屏幕单独设置。**应用进度**只显示应用实际向 Windows 上报的状态。
- **重启后保留已固定的文件**默认关闭。在搁架中用图钉固定文件；在启动台文件夹中点“全部启动”可打开整组应用。拖动桌面小组件时会吸附对齐并提示等距位置，按住 Alt 暂时取消吸附。休息宠物会跟随指针，也会对设备插拔和任务完成做出反应。
- **导出设置**和**导入设置**可迁移外观、辅助功能等偏好，应用前先预览差异。**性能诊断**默认关闭；开启后可手动导出最近 600 帧的分段耗时报告。

### 把常用工具接进来

- **音乐：** 控制当前 Windows 媒体会话，按需联网获取歌词。Windows 未显示网易云音乐的曲目时，Glimbar 也可从桌面客户端的本地日志和队列读取播放信息。歌曲信息与封面的获取方式见[网络请求](PRIVACY.zh-CN.md#网络请求)。
- **捕获中心：** 截图、录屏并浏览保存内容，默认快捷键分别为 `Ctrl+Alt+S` 和 `Ctrl+Alt+Shift+R`。
- **AI 智能体：** 连接 Claude Code、Codex、Antigravity、Gemini CLI、GitHub Copilot CLI、Oh My Pi、Pi、Kiki、Kimi Code、Qwen Code、DeepSeek Harness、OpenCode 或 ZCode，也可添加自定义智能体来显示本机活动。连接会在所选工具的配置中安装 Glimbar 托管的 Hook、本地扩展或插件，详见[隐私说明](PRIVACY.zh-CN.md#智能体与本机集成)。
- **代理控制：** 在岛内卡片或桌面小组件中查看 Clash Verge Rev、Clash Party、Clash Nyanpasu 和 FlClash 的连接状态、流量、模式，并切换节点。
- **手机分享：** 用手机浏览器打开生成的链接或扫描二维码；文件传输和剪贴板分享分别控制，剪贴板分享默认关闭。

**通知：** 在 Windows 设置中允许 Glimbar 访问通知后，可选择把 Windows 通知镜像到灵动岛。每条通知保留自己的身份，支持原位更新与撤回，并可在展开卡片中打开、标记已读、稍后 10 分钟提醒或移除。专注助手、锁屏、全屏应用和隐藏窗口期间保持安静；可开启隐藏正文，也可按应用屏蔽。还可开启**接管 Windows 通知**：镜像期间保持 Windows 的请勿打扰开启，由灵动岛展示通知后从 Windows 通知中心移除该条；关闭接管或退出 Glimbar 时恢复原来的请勿打扰状态。受支持的聊天应用（微信、QQ、企业微信、飞书、钉钉、WhatsApp、Telegram、Discord、Slack、Signal、Messenger、Microsoft Teams、LINE、Viber、Zalo、KakaoTalk、Element）因新消息闪动任务栏按钮时，灵动岛用应用真实图标显示不含正文的“有新消息”提示，不读取聊天内容；如果同一应用也发来了 Windows 通知，则以真实通知为准，不再重复显示闪动提醒。点击微信或 QQ 提醒可切回正在运行的客户端。无法确定对应窗口或托盘图标时，不会另开一个客户端。

**系统与设备：** 插拔电源、蓝牙外设与手柄低电、USB 设备接入和输入法切换改为事件驱动并显示短提示；亮度键和锁定键显示当前档位；外接屏跟随 DDC 亮度；性能统计新增显存、磁盘读写、逐进程排行、GPU 功耗与风扇转速，以及可选的逐播放器音频可视化（失败时自动回退系统混音）。

**灵动岛行为：** 可在设置里选择上、左、右，或任务栏上方的底部停靠。开启**所有显示器**后，每块屏可以跟随全局布局，也可以保留自己的位置和停靠边。另有始终极简细条、OLED 像素偏移、可细分的悬停延迟、事件驱动的置顶恢复，以及自动避让窗口和浏览器标签页关闭按钮。

**应用规则：** 除进程名外，还可按可执行文件路径、发布者、窗口类和显示器匹配；条件最具体的规则优先。

## 界面预览

以下预览由当前应用代码使用示例数据与示例桌面壁纸离屏渲染，展示简体中文界面。桌面视图同时展示展开后的灵动岛、桌面小组件与 Glimbar 任务栏；设置页视图展示休息宠物的实时预览与外观选项。点击图片可打开高清 PNG 原图。

<p align="center">
  <a href="docs/images/desktop-preview-zh-CN.png"><img src="docs/images/desktop-preview-zh-CN.png" width="960" alt="Glimbar 桌面预览：顶部展开的灵动岛、桌面小组件，以及带托盘图标和媒体控制的底部任务栏"></a>
</p>

<p align="center">
  <a href="docs/images/settings-zh-CN.png"><img src="docs/images/settings-zh-CN.png" width="880" alt="Glimbar 简体中文设置页和休息宠物实时预览"></a>
</p>

## 下载与安装

### 推荐：使用安装程序

从 [GitHub Releases](https://github.com/A1mAssist/Glimbar/releases/latest) 或 [Gitee 镜像](https://gitee.com/A1mAssist/Glimbar/releases) 下载 `Glimbar-1.4.5-win-Setup.exe`。它会把 Glimbar 安装到当前 Windows 用户，并创建桌面和开始菜单快捷方式。缺少 .NET 10 Desktop Runtime 时，安装程序会先安装运行时。最低与推荐验证基线为 **Windows 10 22H2（build 19045）** 或 **Windows 11 x64**。更旧的 Windows 10 构建（包括 `19041` 目标框架基线）尚未完成全量验证。

当前构建尚未签名，首次运行时 Windows SmartScreen 可能提示确认。

### 便携版

从任一发布源下载 `Glimbar-1.4.5-win-Portable.zip`，解压到一个独立的空文件夹（例如 `D:\Apps\Glimbar`），再运行其中的 `Glimbar.exe`。请保留目录内的全部文件与子文件夹。便携版是框架依赖构建，需要预先安装 .NET 10 Desktop Runtime；缺少运行时请先安装，或改用安装程序。

### 更新

Glimbar 会在启动后及每隔几小时通过 Velopack 检查更新，发现新版本时会在灵动岛上显示通知。打开 **设置 → 关于 → 更新** 可选择更新源——**自动**（默认）、**GitHub** 或 **Gitee**——并检查、下载、重启到新版本。自动模式会并行查询 Gitee 与 GitHub，选择版本更高者（版本相同时优先 Gitee），下载失败时切换另一个源。GitHub 直接读取公开 release feed，不依赖限额较低的 GitHub REST API；Gitee 镜像的是经校验的 GitHub 正式版产物，不会重新构建。关闭**自动检查更新**后仍可手动检查；开启**自动更新**后，新版本会在后台下载并在退出 Glimbar 时安装，否则只有点击 **下载更新** 后才会下载，只有点击 **重启并更新** 后才会重启安装。每个 Release 附带安装程序、便携包、更新包、更新源和校验和列表。详见 [1.4.5 发布说明](docs/release-notes/1.4.5.md)。

**升级到 1.4.5：** 打开 **设置 → 关于 → 更新**，或点击灵动岛的更新通知。如果旧版关闭后仍占用安装目录，请重启 Windows，再运行 `Glimbar-1.4.5-win-Setup.exe`。原有设置保存在 `%APPDATA%\Glimbar`。

从 1.1.5 或更早版本升级且已启用 Agents 时，首次启动会刷新托管钩子，包括旧版 Codex curl 钩子。请重启或重新加载 Codex、DeepSeek Harness 等受影响的智能体宿主。若 1.0.8 在退出时未能安装更新，请手动运行一次安装程序。1.0.6 和 1.0.7 仍使用旧版 GitHub 更新器，从 1.0.8 起才支持选择更新源和双源自动回退。

### 任务视图与触控板手势

拖动窗口预览到另一块屏幕或底部的六种分屏布局。右上角的“保存工作区”和“恢复工作区”只调整仍在运行的原窗口，不会重新启动已经关闭的应用；原屏幕断开时会回退到主屏。

在 **设置 → 窗口与手势 → 任务视图与手势** 中，Win+Tab 和触控板手势可以独立开启，默认均关闭。想保留系统 Win+Tab，可以在 **快捷键** 中单独绑定 **打开 Glimbar 任务视图**。每块屏幕显示自己的窗口，点击预览切换，点击 × 关闭窗口，按 Esc 返回。兼容的 Windows 11 版本还支持新建、重命名、切换和删除虚拟桌面，以及将窗口拖到其他桌面。右上角始终保留 Windows 任务视图入口。

使用精确式触摸板时，开启 **触控板手势**，选择三指或四指，再打开 Windows 触摸板设置。只把希望交给 Glimbar 的那一组 **滑动** 或 **点击** 设为 **无**，仅关闭一个方向无效。设置页会显示每组由谁处理。Glimbar 不改写系统配置；要交回 Windows，在系统设置中恢复对应动作即可。

默认上滑打开任务视图，下滑退出任务视图或显示桌面。三指左右滑切换窗口，四指左右滑切换桌面。三指轻点打开搜索，四指轻点打开通知。十个动作均可自定义，滑动中回撤再松手可取消。

### Windows 10 22H2 支持与限制

Windows 10 支持以 **Windows 10 22H2（build 19045）** 为验证基线。桌面项目目标框架为 `net10.0-windows10.0.19041.0`，但包括 build 19041 在内的更旧 Windows 10 构建尚未完成全量验证。在 Windows 10 上，Glimbar 采用以下降级行为并存在这些已知限制：

- **Acrylic：** 隐藏 Acrylic 外观选项，已保存的 Acrylic 选择会回退到 **Black**。Glimbar 不会改用旧版 AccentPolicy 模糊作为替代。
- **Glass 捕获与录制：** Windows 10 禁用窗口级无边框捕获，因为系统会在被捕获窗口周围绘制边框。为渲染 Glass 背后的画面，Glimbar 改用普通屏幕捕获（优先 DXGI Desktop Duplication，不可用时回退到 GDI 屏幕复制）而不再逐窗口捕获；屏幕捕获不可用时，主题会回退到纯色底。录制、截图、串流和屏幕共享中的 Glass 与 Candy glass 效果可能与 Windows 11 不同。
- **系统托盘：** Windows 10 的托盘可见性从旧版 `TrayNotify\IconStreams` 历史记录读取。该历史记录不包含可用的图标位图或经过验证的点击目标，因此 Glimbar 保留 ManagedShell 的托盘顺序，不会从旧版历史记录重建缺失的托盘图标。
- **Windows 通知：** 镜像使用 Windows 通知监听，在 Windows 10 22H2 与 Windows 11 上获得通知访问授权后均可用。启动后的首次快照只作基线，不会重放旧通知。受支持聊天应用的任务栏闪动提示通过闪动窗口及其所属进程识别来源，不读取聊天内容，也不需要通知访问权限。
- **多屏开始菜单：** 在 Windows 10 多屏自定义任务栏中，默认使用 Glimbar Start，使其在点击的任务栏位置打开。关闭 Glimbar Start 后会回退到原生 Windows 开始菜单，由系统决定位置（通常是主屏）；Windows 10 不支持将原生 Windows 开始菜单固定到副屏显示。

## 构建与运行

在 **Windows 10 22H2（build 19045）或 Windows 11 x64** 上准备 **[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)**。这两项是最低与推荐验证基线；更旧的 Windows 10 构建（包括 `19041` 目标框架基线）尚未完成全量验证。首次恢复依赖需要联网。

在 PowerShell 中执行：

```powershell
git clone https://github.com/A1mAssist/Glimbar.git
Set-Location Glimbar
$artifacts = Join-Path $env:TEMP 'Glimbar-build'
dotnet build ./Glimbar.sln -c Release --artifacts-path $artifacts
& (Join-Path $artifacts 'bin/Glimbar/release/Glimbar.exe') --settings
```

运行与分发时请保留完整输出目录，原生库、字体与其他资源需要和程序一起保留。普通源码构建需要 .NET 10 Desktop Runtime，开发机安装 SDK 后已具备；发布打包流程见[开发指南](docs/DEVELOPMENT.zh-CN.md)。

### 第一次打开

1. 完成欢迎页，再从 Windows 时钟旁的叠岛托盘图标打开设置。
2. 选择灵动岛外观和小组件，按需开启自定义任务栏与扩展。
3. 需要 Everything 文件结果时，安装并运行 Everything。开关位于「设置 → 工具 → 文件搜索」；不使用 Everything 也能继续使用其他搜索。

配置、日志和功能数据主要保存在本机 `%APPDATA%\Glimbar`。部分功能启用后会请求外部服务，或在局域网开放分享会话；请求去向、数据位置与控制方式见[隐私说明](PRIVACY.zh-CN.md)。

### 卸载

- **安装版：** 先从托盘退出 Glimbar，再打开 **Windows 设置 → 应用 → 已安装的应用** 卸载 Glimbar。卸载会移除程序文件、Velopack 创建的快捷方式以及匹配的开机启动项。
- **便携版：** 如果开启过「开机自启动」，先关闭它，再从托盘退出 Glimbar，最后删除解压目录。

两种方式卸载后，偏好和功能数据仍保留在 `%APPDATA%\Glimbar`；需要清除时再单独删除。截图、录屏、手机接收文件、导出的报告和智能体配置需分别处理，见[数据移除说明](PRIVACY.zh-CN.md#移除数据)。

## 参与开发

项目使用 **C# 14、.NET 10、WPF、SkiaSharp/HarfBuzz、Direct3D 12 与 DirectComposition**。任务栏与托盘集成使用 ManagedShell；依赖版本统一放在 [Directory.Packages.props](Directory.Packages.props)。

| 文档 | 内容 |
|---|---|
| [开发指南](docs/DEVELOPMENT.zh-CN.md) | 构建、渲染检查、日志、图标导出与发布。 |
| [架构导航](docs/ARCHITECTURE.md) | 源码职责、渲染与状态流、设置入口和系统集成边界。 |
| [更新日志](CHANGELOG.md) | 按版本整理、基于项目提交记录的发布历史。 |
| [隐私说明](PRIVACY.zh-CN.md) | 本地数据、可选网络请求、手机分享与智能体 Hook。 |

`src/Glimbar.Core` 放数据模型与通用逻辑，`src/Glimbar` 是 Windows 应用。

## 许可证

Glimbar 使用 **[GNU Affero General Public License v3.0](LICENSE)，`AGPL-3.0-only`**。Copyright (c) 2026 A1mAssist。提交的贡献采用相同许可证。

随附组件保留各自许可：[Sora](src/Glimbar/Assets/Fonts/OFL-Sora.txt)、[IBM Plex Mono](src/Glimbar/Assets/Fonts/OFL-IBMPlexMono.txt)、[Remix Icon](src/Glimbar/Assets/Fonts/RemixIcon-License.txt) 与 [Everything SDK](src/Glimbar/Assets/Everything/License.txt)。发布包还附带 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) 和 [licenses](licenses) 目录，涵盖 ManagedShell（Apache-2.0）、Velopack、NAudio、QRCoder、SkiaSharp、HarfBuzzSharp 等 MIT 依赖，以及 .NET 运行时的许可声明。

<p align="center">Made with ❤ in C# by <a href="https://github.com/A1mAssist">A1mAssist</a>.</p>

## AI 用量

<p align="center">
  <img src="docs/images/ai-usage-dark.svg" width="560" alt="AI usage: $2,425.01* (* if billed at full API rate)">
</p>

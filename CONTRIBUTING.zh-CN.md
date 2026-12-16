# 参与 Glimbar 开发

简体中文 · [English](CONTRIBUTING.md)

Glimbar 把媒体、通知、文件与桌面控制集中到灵动岛和可选任务栏。贡献应当让这些日常操作更清楚、更快或更可靠。

## 反馈问题

请使用[问题反馈表单](https://github.com/A1mAssist/Glimbar/issues/new?template=bug_report.yml)，提供：

- Glimbar 版本或提交、Windows 版本、显示缩放与显示器数量；
- 复现步骤、预期行为和实际结果；
- 受影响的功能及相关设置；托盘问题请附上对方应用的版本；
- 涉及外观时，附裁剪后的截图或录屏。

「设置 → 高级 → 保存报告」会把诊断 ZIP 写到桌面。分享前先检查内容，日志可能含有本机路径、窗口标题和错误上下文。导出操作不会上传报告，详见[隐私说明](PRIVACY.zh-CN.md)。

## 提交改动

先看[开发指南](docs/DEVELOPMENT.zh-CN.md)中的命令，再按[架构导航](docs/ARCHITECTURE.md)找到入口。新集成和大幅行为调整建议先用[功能建议表单](https://github.com/A1mAssist/Glimbar/issues/new?template=feature_request.yml)说明方案；小修复和文档改善可以直接提交 Pull Request。

- 一项改动围绕一个实际使用结果，在 PR 中说明触发条件、改后行为和验证结果。
- 通用模型与逻辑放在 `src/Glimbar.Core`，Windows UI、渲染和平台集成放在 `src/Glimbar`。
- 用户可见文案同时维护 `Glimbar.Localization.strings.en.json` 和 `Glimbar.Localization.strings.zh-Hans.json`，复用现有本地化访问方式。
- 保持减少动画设置、DPI 缩放、键盘操作和中英文布局可用。
- 托盘、任务栏和窗口改动，需要用受影响类型的外部应用检查焦点、菜单收起与退出行为。
- 新增联网请求、持久化数据或监听端口时，同步更新隐私说明，写清控制它的设置。

## 验证受影响的行为

使用 Release 构建，再运行最小范围的相关测试。视觉改动要看实际渲染图，并操作受影响的交互。[开发指南](docs/DEVELOPMENT.zh-CN.md)列出了离屏预览、可选桌面图形检查和网页脚本测试。

提交前执行：

```powershell
git diff --check
git status --short
```

PR 中附上测试命令和结果；相关检查无法运行时，说明缺少的环境。避免夹带无关格式化或生成文件。

## 文件与视觉资源

提交源码、项目配置、测试、文档、产品素材及必要许可文件。构建产物、压缩包、缓存、日志、报告、录屏、凭据和个人配置不进入 Git。仓库已有的 Everything SDK 库是运行依赖，不代表其他构建二进制也应提交。

产品标志以 [Glimbar.svg](src/Glimbar/Assets/Branding/Glimbar.svg) 为母版，托盘使用[小尺寸母版](src/Glimbar/Assets/Branding/tray/Glimbar.svg)。README 预览放在 `docs/images/`，有界面文字的图片使用语言后缀，加入前移除私人内容；示例数据渲染图需标明为预览。

中英文 README 保持信息一致。新增或替换字体、图标及其他资源时，附上许可并更新相关说明。

## 许可证

Glimbar 使用 [AGPL-3.0-only](LICENSE)。提交贡献即表示同意按此许可提供这些贡献。第三方组件保留自身许可证，所需声明和署名随组件一同保留。

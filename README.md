# TSKHook-Plus

基于 [TSKModding/TSKHook](https://github.com/TSKModding/TSKHook) 的文本与常驻 UI 图片汉化插件。

## 插件与翻译工作台

本仓只维护游戏集成、配置、捕获、字体兼容和翻译包更新。原文、译文、术语、批量工具及独立 Windows 工作台已迁至 [TSKHook-UITranslations](https://github.com/Azure-Sora/TSKHook-UITranslations)。常驻 UI 图片的运行时覆盖也由本插件提供；图片资源和可选调试桥在翻译仓维护。

## 安装与配置

保留游戏已有的 BepInEx 6 / IL2CPP 安装。将发行包的 `TSKHook.dll` 放入 `BepInEx/plugins`。从旧双 DLL 版升级时，关闭游戏后覆盖主 DLL，并移除旧的 `TSKHook.Translation.Core.dll`；保留已有配置、字体、捕获和译文目录。安装 [anosu/ConfigurationManager 的 IL2CPP 发行版](https://github.com/anosu/BepInEx.ConfigurationManager/releases)，其中 `ConfigurationManager.dll` 和 `BepInEx.KeyboardShortcut.dll` 必须一起安装。不要用构建依赖替换游戏 BepInEx 核心程序集。

安装并成功加载 ConfigurationManager 时，按 **F1** 打开设置；未加载管理器时，F1 回退为重新读取并应用配置。首次运行将旧 `plugins/config.json` 导入 BepInEx 配置，旧文件保留但不再作为配置源。所有设置和 F11 使用同一份配置。需要重新读取磁盘配置时，在 **Maintenance / 执行操作** 中选择“重新读取并应用配置”；操作执行后自动恢复“无操作”。

界面中有设置生效时机说明。ConfigurationManager 未安装时仍可在关闭游戏后编辑 `BepInEx/config/` 中的插件配置。安装兼容性、字体和游戏内输入仍需要按本游戏验证。

## UI 汉化与更新

**[下载插件 1.8.0](https://github.com/Azure-Sora/TSKHook-Plus/releases/tag/v1.8.0)** · [配套文字包](https://github.com/Azure-Sora/TSKHook-UITranslations/releases/tag/translations-2026.12.23.1) · [图片包](https://github.com/Azure-Sora/TSKHook-UITranslations/releases/tag/images-2026.12.23.14) · [可选工作台 0.6.0](https://github.com/Azure-Sora/TSKHook-UITranslations/releases/tag/workbench-v0.6.0)

请先升级插件，再更新资源。两个新资源包均要求插件 1.8.0 或更高版本。关闭游戏替换 DLL 后重新启动，使用公共自动更新的玩家无需安装工作台。常用按钮从标题页开始在空闲帧预载，首次遇到的陌生素材需要校验，期间保留原图。按 **F1 → Translation** 可分别关闭图片、预载或横幅说明。简繁转换作用于文字，图片沿用资源包字形。详见 [1.8.0 使用与验证说明](Extensions/docs/ui-refresh-1.8.0.md)。

**本地资源** 在 **F1 → Updates** 启用“本地预览模式”。工作台“预览与发布”可独立安装文字、图片和剧情人名，或用“本地修词…”修改自己屏幕上的用词。游戏约每两秒检查变动，**F10** 可立即请求重载。实时更新适用于已跟踪的组件，缓存了旧数据的页面需重新打开。损坏的热更新保留上一份可用译文。

**公共资源** 关闭本地预览后，插件默认在启动约 15 秒后检查一次文字包和图片包。两个渠道各自更新、回退，失败时继续使用已有资源。维护操作和进度提示见 [资源更新与简繁配置](Extensions/docs/resource-updates-and-script.md)。本地预览期间暂停公共 UI 包更新，剧情社区词典仍有独立的缓存和刷新逻辑。

维护者启用捕获后，插件将新原文增量写入 `plugins/TSKHook/ui_capture/ui_texts_v2.jsonl`。工作台可导入、翻译、审校并编译。游戏没有加载的素材仍可能缺译。保留“挑戦回数”和战斗结果中的消耗字段，详见 [控制标识保护](Extensions/docs/challenge-count-hotfix-2026-10-15.md)。

未进入捕获的静态文字可按原文或数字、日期模板在渲染时替换。可选的 [UI Inspector 开发工具](https://github.com/Azure-Sora/TSKHook-UITranslations/blob/main/tools/UiInspector/README.md) 用于核对场景与图片，正式运行无需安装。

## 开发

fork 新增的实现和维护文件集中在 `Extensions/`：根层是游戏集成与配置，`Core/` 是工作台共用的纯托管协议库，`Tests/` 是隔离验证，`docs/` 和 `release/` 分别保存说明与发布资产。上游原有源码保持原路径。

- [实施方案](Extensions/docs/ui-translation-modernization.md)
- [翻译包协议](Extensions/docs/translation-package-format.md)
- [交付与验证记录](Extensions/docs/verification.md)
- 构建：`dotnet build -c Release -p:GamePath=游戏目录`
- 发布前：`./Extensions/Stage-Release.ps1 -GamePath 游戏目录`，审阅并提交 `Extensions/release/TSKHook.dll`，再创建插件版本标签。
- 纯托管验证入口位于 `Extensions/Tests/`；这些测试不代表游戏内验证。

以下保留上游功能介绍；配置入口以本页说明为准。

## [中文](README_TC.md)

Twinkle Star Knights mod for DMM Game Player version

## Feature

1. Game speed (more fun if Ready Go is faster, is not?^^)
   ![3x speed](./img/3x.gif)
2. In-game Screenshot
3. FPS setting
4. [Translation](Translation.md) (configurable Chinese script)
5. Game window size setting
6. Picture Book zoom ratio

## Requirement

1. Windows 10 or newer
2. Twinkle Star Knights DMM Game Player version

## Installation

Download and extract [Release](https://github.com/TSKModding/TSKHook/releases) zip to your Twinkle Star Knights install
location `C:\Users\<username>\Twinkle_StarKnightsX`

## Config

Press F1 to open ConfigurationManager. Legacy JSON settings are imported once; use the generated BepInEx configuration afterward.

| Name      | Default Value | Description                                                  |
|-----------|---------------|--------------------------------------------------------------|
| speed     | 0.5           | Increase/Decrease game speed each step (per click)           | 
| fps       | 60            | Override FPS setting, take effects when value bigger than 60 |
| translate | true          | Enable/Disable translation feature                           |
| width     | 1280          | Game window width                                            |
| height    | 720           | Game window height                                           |
| zoom      | 1.0           | Character standing zoom in/out ratio                         |

## Key binding

| Key  | Type        | Description                                                                   |
|------|-------------|-------------------------------------------------------------------------------|
| F1   | Settings    | Open ConfigurationManager if loaded; otherwise reload configuration |
| F5   | Freeze      | Freeze game, mean set game speed to 0x                                        |
| F6   | Reset       | Reset game speed to 1x/normal                                                 | 
| F7   | Decrease    | Decrease game speed (2-0.5 etc), depends on your `speed` config               | 
| F8   | Increase    | Increase game speed (1+0.5 etc), depends on your `speed` config               |
| F10  | Translation | Reload UI text, images and story dictionaries                                  |
| F11  | Translation | Enable/Disable translation feature                                            |
| F12  | Screenshot  | Screenshot current frame and save to Pictures(`C:\Users\<username>\Pictures`) |
| Ctrl | Skip text   | Skip text via Ctrl button, just like Galgame control system                   |

## Contributing

You're free to contribute to TSKHook as long as the features are useful, such as battle stats log, 360 stamina alert or
something else, except modifying battle data.

## Disclaimer

Using TSKHook violates Twinkle Star Knights and DMM's terms of service.

I will NOT be held responsible for any bans!

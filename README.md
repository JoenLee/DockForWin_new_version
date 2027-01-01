# DockForWin 2.0.0

原生 Windows 液态玻璃程序坞，集 **实时折射程序坞**、**启动台（Launchpad）**、**桌面文件抽屉**、**液态玻璃通知堆叠**、**音乐律动歌词**、**奶蛙主题皮肤** 与 **53 款节日限定主题** 于一体。基于 C# / WPF / .NET 10 开发。

[下载最新版本（Releases）](https://github.com/JoenLee/DockForWin_new_version/releases) · [详细使用说明](docs/USAGE.md) · [更新记录](CHANGELOG.md)

---

## 核心特性

- **实时液态玻璃与高斯磨砂材质**：自定义 HLSL 折射着色器 + 动态背景实时采集，支持圆润程度（最高 100% 胶囊弧度）、折射强度、边缘扭曲、高斯磨砂、白雾提亮、上下高光与悬浮阴影独立调节，并随背景明暗平滑自适应。
- **程序坞与波浪交互**：支持屏幕底/左/右/顶四边停靠、鼠标悬停波浪放大与上浮、图标拖拽重排、多窗口缩略图预览、原生液态玻璃右键气泡菜单以及全屏/普通窗口自动隐藏策略。
- **程序坞音乐播放器 & 实时律动歌词**：内置频谱波形、三波段弥散星尘光晕与逐字/逐行发光圆体歌词，支持切歌过渡、音量滚轮调节，并随背景明暗平滑提亮光晕浓度。
- **系统通知液态玻璃堆叠与侧边收起**：支持按应用自动分组堆叠、展开/收起、5 分钟自动收起到屏幕侧边磨砂拉栏、自定义通知玻璃/磨砂材质、图标未读红点与数字角标、全局隐私隐藏内容及勿扰模式。
- **启动台（Launchpad）**：全屏压暗聚焦背景、多页平滑滑动与滚轮翻页、即时搜索、预设与自定义分类管理、网格/列表双视图切换。
- **桌面文件抽屉**：程序坞旁悬浮玻璃圆球入口，支持将桌面散落文件一键收纳进抽屉（退出程序自动完整恢复回桌面），保持桌面清爽整洁。
- **奶蛙主题 & 53 款节日彩蛋**：内置温馨可爱的奶蛙主题皮肤（默认启用）与 53 款中国传统节日、二十四节气、法定节假日及西方节日限定装饰与限定主题色。
- **低占用与原生刷新率动效**：按需加载贴图资源与自动工作集压缩，待机资源占用轻量化，各类切换、弹跳、滑块与翻页均匹配显示器原生刷新率。

---

## 下载与快速上手

1. 前往本仓库 [**Releases**](https://github.com/JoenLee/DockForWin_new_version/releases) 下载 `DockForWin-2.0.0-x64.zip`。
2. **完整解压**压缩包到任意文件夹（请保持 `DockForWindows.exe` 与同级 `Assets/`、`Package/` 目录在一起），双击 `DockForWindows.exe` 即可运行。
3. 发行版已内置 .NET 10 运行环境，无需额外安装 .NET，也无需管理员权限即可体验主要功能。
4. 程序入口位于 **系统托盘**：**左键**点击托盘图标打开设置窗口，**右键**可快捷退出或切换常用项。

### 首次启动默认配置说明

为确保开箱即用，新用户首次启动会自动应用作者调校好的干净默认配置：

- **界面与皮肤**：简体中文界面（可在“通用设置”随时切换 English）、浅色窗口、默认开启 **奶蛙主题** 与 **节日彩蛋**。
- **程序坞材质**：液态玻璃、圆润程度 `100%`、折射 `100%`、边缘扭曲 `100%`、高斯磨砂 `75.5%`、白雾提亮 `20%`、上下高光 `45%`、悬浮阴影 `30%`。
- **功能开关**：默认开启程序坞歌词显示、通知液态玻璃卡片（右上角中号）、隐藏任务栏应用图标、启动时自动收纳桌面文件。
- **隐私干净**：仅固定系统通用入口（文件资源管理器、记事本、下载、回收站），**不包含**任何作者个人应用快捷方式、账号、显示器路径；默认**不开启**开机自启。

---

## 常用操作一览

| 功能 | 操作方式 |
| --- | --- |
| 固定 / 取消固定应用或文件 | 将 EXE、快捷方式、文件或文件夹直接拖入 Dock；右键图标可取消固定 |
| 启动 / 切换 / 最小化窗口 | 左键点击 Dock 图标；鼠标悬停多窗口应用可查看实时窗口预览 |
| 调整图标顺序 | 在 Dock 上直接按住图标左右（或上下）拖动 |
| 打开设置面板 | 左键点击系统托盘图标，或右键 Dock 空白/图标 →「程序坞设置…」 |
| 打开启动台（Launchpad） | 点击 Dock 内的启动台图标，支持搜索、滚轮/拖拽翻页与自定义分组 |
| 使用桌面文件抽屉 | 点击 Dock 旁的悬浮玻璃圆球，或将文件直接拖到圆球上收纳 |
| 管理通知卡片 | 悬停单条卡片可关闭；点击顶部 `>` 可收起到屏幕侧边，点击侧边拉栏可随时拉出 |
| 控制音乐与音量 | 鼠标悬停程序坞音乐卡片显示切歌/播放按钮，滚动鼠标滚轮调节该播放器音量 |
| 切换语言（中 / En） | 设置 → 通用设置 → 语言，选择「简体中文」或「English」即时生效 |

更多进阶说明（包括通知中心稀疏包身份注册、命令行参数、数据备份等）请阅读 [详细使用说明（docs/USAGE.md）](docs/USAGE.md)。

---

## 告示：功能现状与兼容性说明（Notice & Disclaimer）

感谢您体验 DockForWin！在使用前，有几项现状与说明希望提前告知您：

### 部分功能仍在完善中
- **音乐播放器与歌词适配**：目前主要针对支持 Windows 系统媒体控制（SMTC）的常见播放器（如网易云音乐、QQ 音乐、酷狗音乐、Apple Music 等）进行了适配；部分其他第三方或小众音乐软件暂未接入，受限于各客户端自身的接口机制，后续也可能无法完整实现歌词或进度同步，敬请见谅。
- **系统级交互特性**：系统通知接管（需开启开发者模式并注册稀疏包身份）、桌面抽屉文件收纳以及任务栏应用图标隐藏等功能依赖 Windows 系统权限与系统组件，在不同 Windows 版本下的实际表现可能略有差异。

### 兼容性与免责说明
- 本软件目前主要在开发者本机环境（Windows 11 x64）中完成开发与测试，尚未能覆盖全部电脑硬件、显卡驱动、高分屏多屏缩放与系统配置。
- 如在您的设备上偶发动画卡顿、画面异常、短暂黑屏或意外闪退等情况，还望您多多包涵；您可随时在设置中适当降低玻璃效果、切换为磨砂材质，或通过系统托盘退出程序。
- 本软件为个人免费作品并按现状提供（provided "as is"），因设备环境差异造成的使用异常及相关问题，恳请理解开发者暂无法承担相应责任。

> **English Summary:** DockForWin is primarily developed and tested on the author's own Windows 11 x64 machine. Some third-party music apps are not yet integrated (and may not support full lyrics/timeline sync due to player-side API restrictions), and Windows notification/taskbar/drawer integrations may vary across system builds. If you encounter stuttering, visual glitches, a brief black screen, or crashes on your setup, you can adjust glass effects in Settings or exit via the tray icon at any time. This software is provided free of charge "as is," and the author cannot assume liability for issues arising from differences in device environments.

---

## 配置目录与隐私

- 便携版 / 正式版用户数据默认保存在：`%LOCALAPPDATA%\DockForWindows`（含 `settings.json` 与诊断日志 `dock.log`）。
- 所有设置与本地记录均保存在您的电脑本地，无任何广告或行为追踪；歌词查询仅在开启歌词且播放歌曲时向歌词接口发送曲名/歌手/时长。
- Git 源码仓库与 Release 发行包均不包含任何个人 `data/` 目录。

---

## 从源码构建

需要 Windows（x64）与 `global.json` 指定的 .NET 10 SDK：

```powershell
# 1. 安装项目本地 .NET SDK（不污染系统 PATH）
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\dotnet-install.ps1 -Version 10.0.403 -InstallDir .\tools\dotnet

# 2. 编译（自动编译 HLSL 着色器）
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\Build.ps1 -Configuration Release

# 3. 运行自动化测试套件
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\Test.ps1

# 4. 打包便携发行 ZIP 与 SHA256 校验文件
powershell -NoProfile -ExecutionPolicy Bypass -File .\packaging\Build-Installer.ps1 -PortableOnly
```

第三方字体与开源许可随发行包附于 `Licenses/` 目录。架构说明参见 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)。

# Mainithm 主程序可视化工程

如果你从 GitHub 下载了源码，请先按 [README](README.md) 在本目录准备字体并运行 build.ps1，生成 out 中的两个插件和版本文件。下文中的预编译资源指 Studio 压缩包。

这个工程用 Visual Studio 的 Windows 窗体设计器调整启动器。打开源码，拖动控件，生成自己的 `Mainithm.exe`。工程自带当前版的两个机台插件、联机曲表、内置别名、三套游戏字体、界面圆体和手机网页，设计窗口和编译时不需要游戏目录。

## 首次打开

1. 从 [微软官网下载 Visual Studio Community](https://visualstudio.microsoft.com/zh-hans/vs/community/)。在安装器里勾选「.NET 桌面开发」，并确认安装了 .NET Framework 4.8 SDK 和目标包。如果打开项目提示缺少目标框架，可以安装 [4.8 开发人员包](https://dotnet.microsoft.com/zh-cn/download/dotnet-framework/net48)。
2. 把 ZIP 完整解压到可写目录，双击 `Mainithm.sln`。保留 `out` 文件夹，里面的版本信息和两份 DLL 是生成主程序的输入。
3. 先选「生成 → 生成解决方案」。在「解决方案资源管理器」展开 `launcher`，右键 `Main.cs`，选择「查看设计器」。也可以选中文件后按 Shift + F7。
4. 设计器顶部的选项卡对应「机台管理」「本地曲库」「联机曲库」「手机点歌」「系统设置」。运行时这些页面由左侧导航切换。按 F4 打开「属性」，使用「工具箱」添加控件。保存后按 Ctrl + F5 运行，先检查窗口大小、明暗模式和页面切换。

## 先试一个小改动

在「机台管理」页点选标题，调整 `Text`、`Font` 和 `Size`。把窗口拉宽时，需要让控件跟着拉伸，就把 `Anchor` 设为左、上、右。希望控件贴在右上角时，只选上、右。已有控件的 `Name` 用来绑定功能，`Tag` 用来选择样式，移动控件时请保留两项。网络栏会在运行时重新分配宽度。本地曲库的列表、清空筛选与随机一首在 Dashboard.Local.cs 创建。联机曲库的 catalogGrid 是设计占位控件，运行时由 SongGrid 替换。标题和可折叠的更新目录在 PrepareLibrary 内排版。

| 想改的地方 | 在哪里改 |
|---|---|
| 实机诊断 | `launcher/Dashboard.Diagnostics.cs` 创建开发选项内的卡片。`launcher/Diagnostics.cs` 管理内存队列和脱敏导出 |
| 界面字体 | `skins/UiFamily.cs` 读取 Mainithm-Round.ttf 和 Mainithm-Round-Bold.ttf。网页使用对应的两份 .woff2 子集。字体许可见 fonts/OFL-Round.txt |
| 标题、固定文案、边距、字号、控件位置 | `launcher/Main.cs` 的设计视图。布局保存在 `Dashboard.Designer.cs` |
| 首页三张卡片、拖入路径、角色分段选择和配对信息 | `launcher/Dashboard.Home.cs`，运行时由 PrepareHome 和 LayoutHome 布局 |
| 明暗配色、卡片和按钮绘制 | `launcher/Dashboard.Theme.cs` 的 `Theme`、`ApplyColors`，`night` 为真时用深色值 |
| DPI、窗口拉伸、更新目录布局 | `launcher/Dashboard.Layout.cs` |
| 动态提示、连接、启动、事件处理 | `launcher/Main.cs` |
| 下拉选项、管理菜单、补偿微调 | `launcher/Dashboard.Controls.cs`，与主题和 DPI 布局联动 |
| 页面和日志滚动条 | `launcher/Dashboard.Scroll.cs`，保留日志的文本选择和复制 |
| 联机曲库表格 | `launcher/Dashboard.Grid.cs`，可见行、列宽、命中测试、键盘操作和状态标签 |
| 帧调度、惯性和回弹 | `launcher/Dashboard.Frames.cs`，多个视图共用合成时钟 |
| 按钮与导航动效 | `launcher/Dashboard.Motion.cs`。设置页双栏布局在 `Dashboard.Layout.cs` 的 `FitSettings` |
| 本地曲库、定数排序与轮播 | `launcher/Dashboard.Local.cs`，曲绘读取在 `launcher/Jacket.cs` |
| 联机曲库、重新扫描、手机点歌 | `launcher/Dashboard.Features.cs` |
| 内置别名 | 根目录的 `aliases.builtin.tsv` 嵌入为 `Mainithm.Aliases.tsv`，按游戏和曲名匹配。完整项目的 tools/import_aliases.py 可从 clients 更新后重新生成 |
| 自定义别名 | 在生成的 EXE 同目录添加 UTF-8 的 `aliases.tsv`。每行使用制表符分隔游戏、歌曲 ID 和别名。游戏写 `mai` 或 `chu`。同一首可写多个别名，用竖线分隔。下次扫描后生效 |
| 桌面管理、锁定和票卡打印 | launcher/Dashboard.Admin.cs、launcher/AdminSettings.cs |
| 管理接口和配对曲绘 | launcher/PhoneAdmin.cs、launcher/PeerService.cs、launcher/PhoneHost.cs |
| 手机端页面 | `web/index.html` 和 `web/admin.html`。修改后重新生成，网页会随 EXE 更新 |
| 程序图标 | 替换 `launcher/Mainithm.ico`，建议保留多个分辨率。Windows 有图标缓存，第一次验证时可将新 EXE 复制到另一目录 |
| 游戏内联机卡片 | 日常调整用同版本的 Mainithm 元素编辑器。修改内置模板时看 `skins/Templates.cs`，保持页面和图层 ID 稳定 |

设计器显示标准控件和基础排版。主题色、自绘样式、实时状态以及侧栏导航由程序运行时应用，最终效果请在运行窗口检查。添加功能时可在「属性」的事件页为按钮绑定 `Click`。手写逻辑放在 `Main.cs` 或单独的 `partial class MainWindow` 文件中，避免设计器重新生成布局时覆盖。

## 生成与测试

- 选择 `Release` 和 `Any CPU`，执行「生成 → 重新生成解决方案」，新程序位于 `bin/Release/Mainithm.exe`。调试版位于 `bin/Debug/Mainithm.exe`。
- 开发版沿用正式版的本机设置，默认随程序启动手机助手。更换玩家码会影响已经打印的贴纸。运行前关掉原启动器，避免重复占用端口。先检查主界面和手机页，再在测试机上验证连接。只改启动器布局或文案时，两个插件仍是包内的同版文件。
- 这个工程只生成主程序。两个游戏插件以编译好的嵌入资源提供，元素编辑器另行发布。更改联机协议、插件接口或元素包格式时，需要同步维护对应工程和版本。
- 保留嵌入资源的文件路径和逻辑名。两份 DLL 的 WithCulture 必须为 false，避免 MSBuild 把 Mai 和 Chu 识别为语言代码，导致主程序缺少插件。发布自己的版本前，请核对字体和资源的分发许可，并保留 `fonts/OFL-NotoSansSC.txt` 和 `fonts/OFL-Round.txt`。


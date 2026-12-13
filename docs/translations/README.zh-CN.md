<p align="center">
  <img src="../assets/winscreen.png" width="96" alt="WinScreen 图标">
</p>

<h1 align="center">WinScreen</h1>

<p align="center">
  <img src="https://img.shields.io/badge/status-stable-brightgreen" alt="状态：稳定版">
  <a href="https://github.com/DarkLian/WinScreen/actions/workflows/build.yml"><img src="https://github.com/DarkLian/WinScreen/actions/workflows/build.yml/badge.svg" alt="构建"></a>
  <a href="https://github.com/DarkLian/WinScreen/releases"><img src="https://img.shields.io/github/v/release/DarkLian/WinScreen?label=release" alt="最新版本"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6" alt="Windows 10 和 11">
  <img src="https://img.shields.io/badge/arch-x64-4c8bf5" alt="x64">
  <a href="../../LICENSE"><img src="https://img.shields.io/github/license/DarkLian/WinScreen" alt="MIT 许可证"></a>
</p>

<p align="center">
  <a href="../../README.md">English</a> · <a href="README.zh-CN.md">简体中文</a> · <a href="README.zh-TW.md">繁體中文</a> · <a href="README.ja.md">日本語</a> · <a href="README.ko.md">한국어</a> · <a href="README.de.md">Deutsch</a> · <a href="README.fr.md">Français</a> · <a href="README.es.md">Español</a> · <a href="README.pt-BR.md">Português (Brasil)</a> · <a href="README.ru.md">Русский</a> · <a href="README.uk.md">Українська</a>
</p>

## 实际效果

<p align="center">
  <a href="https://www.youtube.com/watch?v=e7Cy8dLCOQk"><img src="../assets/demos/video-thumbnail.png" width="640" alt="在 YouTube 上观看 3 分钟演示"></a>
</p>

<p align="center"><a href="https://www.youtube.com/watch?v=e7Cy8dLCOQk"><strong>在 YouTube 上观看 3 分钟演示</strong></a></p>

同时打开两个实时画中画：一个只裁剪出视频画面，另一个可以直接在画中画内滚动网页；切换虚拟桌面时，它们也会自动跟随。

<p align="center">
  <img src="../assets/demos/views.gif" width="880" alt="同时打开两个实时画中画：一个只裁剪出视频画面，另一个可以直接在画中画内滚动网页；切换虚拟桌面时，它们也会自动跟随。">
</p>

随时冻结画面、在旁边保留冻结副本、录制片段，或遮盖敏感区域。

<p align="center">
  <img src="../assets/demos/picture-tools.gif" width="880" alt="随时冻结画面、在旁边保留冻结副本、录制片段，或遮盖敏感区域。">
</p>

为任意应用添加图片或视频背景，并支持自动轮播。视频支持原声播放，每个背景都能单独调节播放速度与亮度。

<p align="center">
  <img src="../assets/demos/backgrounds.gif" width="880" alt="为任意应用添加图片或视频背景，并支持自动轮播。视频支持原声播放，每个背景都能单独调节播放速度与亮度。">
</p>

玻璃效果仅淡化窗口背景。调节透明强度、文字颜色与阴影，效果实时可见。

<p align="center">
  <img src="../assets/demos/glass-setup.gif" width="880" alt="玻璃效果仅淡化窗口背景。调节透明强度、文字颜色与阴影，效果实时可见。">
</p>

开启深色模式或玻璃效果时，照片与视频依然能保持原本色彩。

<p align="center">
  <img src="../assets/demos/keep-areas.gif" width="880" alt="开启深色模式或玻璃效果时，照片与视频依然能保持原本色彩。">
</p>

在任意虚拟桌面点击浮动锚点，即可一键唤回对应窗口。鼠标悬停可实时预览窗口，还能直接把文件拖到浮动锚点上投递进窗口。

<p align="center">
  <img src="../assets/demos/anchors.gif" width="880" alt="在任意虚拟桌面点击浮动锚点，即可一键唤回对应窗口。鼠标悬停可实时预览窗口，还能直接把文件拖到浮动锚点上投递进窗口。">
</p>

窗口标题栏工具栏：一键置顶、贴靠角落、调节半透明或开启鼠标穿透，按住 Alt 拖动即可随手移动窗口。

<p align="center">
  <img src="../assets/demos/toolbar.gif" width="880" alt="窗口标题栏工具栏：一键置顶、贴靠角落、调节半透明或开启鼠标穿透，按住 Alt 拖动即可随手移动窗口。">
</p>

## 在小画中画里直接操作应用

选中窗口后按下 **Ctrl+Alt+P**，即可打开一个始终置顶的迷你实时画中画。在画中画菜单中开启**交互**后，就能直接在画中画里操作原应用——点击、打字、滚动、选取文字、打开菜单全都不在话下。在 Chrome、Edge、Brave、Vivaldi、Firefox、Electron 应用和文件资源管理器中效果最佳，其他大多数应用也能使用。原窗口会自动隐藏在后台不占地方，让你边工作边在屏幕角落随时看视频、回消息或查资料。

**增强悬停**可在浏览器及 VS Code、Discord 等应用中保留完整的鼠标悬停效果。对于游戏这类不太适合在画中画内直接操作的应用，也可以设为点击画中画时切回原窗口，切走后再自动隐藏。详细支持列表请见[功能兼容性](../FEATURE_COMPATIBILITY.md)（英文）。

## 给任意应用换上图片或视频背景

为窗口开启玻璃模式（**Ctrl+Alt+G**），即可在文字底层显示静态图片、GIF 动图或动态视频。在 **设置 → 效果** 中，你可以设置全局通用背景，也能为单个应用单独定制。视频支持同步播放声音，并在窗口最小化或切到其他桌面时自动暂停；支持多素材轮播，也可以直接填入网络链接加载在线图片或视频。

## 功能一览

**窗口增强**
- 置顶，支持自定义彩色边框
- 窗口半透明：可设默认不透明度、指针处按 Ctrl+Alt+滚轮微调，鼠标悬停时自动恢复不透明
- 鼠标穿透
- 无边框、填满显示器、深色标题栏
- 按窗口标题或类名记住程序配置，支持仅生效一次或每次回到前台自动应用

**画中画**
- 支持捕获单个窗口、整个显示器或自定义屏幕区域作为实时画中画
- 支持裁剪、缩放、自由调整大小、预设尺寸、预设布局及已保存的来源
- 支持 90° 旋转或水平/垂直翻转画中画，且翻转后依然可以正常交互
- 隐藏原窗口的同时保持画中画实时更新
- 直接在画中画中一键将原程序静音
- 冻结画面、截取或复制文字、保留冻结副本、录制视频，以及遮盖敏感部分
- 独立调节画中画的亮度、对比度和深色模式，不影响原窗口显示
- 画面变化通知：画面发生变化或停止更新时自动通知
- 显示多个区域：将同一窗口的多个局部并排显示在同一个画中画里
- 回放缓存：常驻保留最近 30 秒（最长 10 分钟）画面，精彩瞬间随时保存
- 隐私防录屏：在屏幕共享和截图中隐藏任意画中画，或按需允许屏幕捕获画中画显示
- 双向拖放：将文件、图片或文字拖入画中画即可传给原应用，也可从画中画直接拖出文件或链接
- 通过画中画使用应用：支持 Chrome、Edge、Brave、Vivaldi、Firefox、Electron 应用、文件资源管理器以及大多数其他应用，并提供增强悬停和中键滚动
- 每个画中画均可独立设置帧率上限、不透明度、锁定位置和鼠标穿透
- 最小化画中画到任务栏、悬停预览以及阅读放大镜
- 自动避让：画中画可自动避开屏幕上的文字和图像

**浮动锚点**
- 桌面悬浮按钮，单击即可一键唤回对应窗口
- 支持拖放文件直达原窗口，鼠标悬停即可实时预览
- 窗口被完全遮挡时自动出现，重新可见时自动移除
- 将窗口直接最小化为浮动锚点
- 可将已添加浮动锚点的窗口从任务栏移除，或一键暂时隐藏所有浮动锚点
- 支持在所有虚拟桌面上显示，或仅保留在原窗口所在的桌面

**排列窗口**
- 屏幕九宫格定位、快速移至下一台显示器、精确位置和大小设定、一键回到之前的位置
- 按住 Alt 或 Win 拖动即可随时移动和调整窗口大小，并支持边缘贴靠
- 窗口卷起到标题栏、一键置于底层

**效果**
- 适用于任何应用的深色模式，完整保留原有色相
- 自由调节深色模式下的页面亮度、文字亮度和保留颜色比例（支持全局或按应用单独设置）
- 玻璃效果：仅淡化窗口背景，不影响前景内容
- 支持按应用或单个窗口独立调节玻璃强度
- 玻璃模式支持切换浅色或深色文字，并可微调文字阴影的浓度和宽度
- 选择要保留的区域：将窗口中的视频或图片区域排除在玻璃和深色模式之外，且随页面滚动自动跟随
- 裁剪窗口（支持点击选定局部并在缩放窗口时保持裁剪比例），或缩小为实时小图块

**背景**
- 配合玻璃效果，在窗口文字底层呈现图片、GIF 动图或视频
- 支持所有应用共用一个背景，也可为单个应用定制专属背景或单独关闭
- 多图/多视频自动轮播，每一项都可单独设置显示方式、声音、速度、亮度和独立玻璃强度
- 支持直接通过网络链接加载图片与视频
- 填充、适应、拉伸、平铺、居中五种缩放模式
- 大尺寸预览区：点击浏览文件，或直接将文件拖入即可生效
- 独立视频音量控制，仅在最近使用的目标窗口位于最前面时播放声音
- 智能暂停：当窗口最小化、位于其他虚拟桌面或被游戏或全屏应用遮挡时自动暂停视频，也可设为在 Windows 节电时暂停

**日常使用**
- 标题栏工具栏、Ctrl+右键窗口菜单以及完整的托盘菜单
- 支持自定义全部快捷键，并提供可搜索的全部操作列表
- 提供命令行接口（CLI），方便编写自动化脚本
- 设置界面与菜单全面支持纯键盘操作
- 原生 Windows 11 风格设置界面，自适应浅色与深色主题
- 忽略/生效程序列表：可排除指定程序，或设置仅对选定程序生效
- 可设为在游戏及全屏应用运行时自动暂停，不打扰使用
- 需要时以管理员身份运行，轻松接管任务管理器等高权限窗口
- 按下 Ctrl+Alt+R 一键还原所有窗口；即便 WinScreen 意外停止，所有窗口也会自动恢复正常
- 支持自动更新，设置文件可轻松导出并迁移到另一台电脑
- 内置界面语言：English、简体中文、繁體中文

## 安装

可以直接从 [Microsoft Store](https://apps.microsoft.com/detail/9phn2rwh95rg) 安装（商店中的名称为 **Win Screen**），之后由 Microsoft Store 自动更新。也可以使用安装包：

前往 [Releases](https://github.com/DarkLian/WinScreen/releases) 下载 **WinScreen-…-x64-Setup.exe** 并直接运行即可。支持 64 位 Intel / AMD（x64）处理器上的 Windows 10（2004 及以上版本）和 Windows 11。其他环境支持情况及各功能限制详见[功能兼容性](../FEATURE_COMPATIBILITY.md)（英文）。

无需安装额外运行库，也不需要管理员权限。启动后，WinScreen 会在系统托盘中安静运行。

由于安装包目前尚未进行代码签名，Windows SmartScreen 可能会弹出安全提示，点击**更多信息** → **仍要运行**即可继续。如需卸载，请在 Windows 的**设置 → 应用 → 已安装的应用**中移除。

如果你使用 [Scoop](https://scoop.sh)，只需两行命令即可安装便携版（后续更新由 Scoop 自动管理）：

```
scoop bucket add winscreen https://github.com/DarkLian/WinScreen
scoop install winscreen
```

## 快速上手

1. 点击你想要调整的窗口。
2. 按 **Ctrl+Alt+T** 置顶窗口，按 **Ctrl+Alt+P** 打开实时画中画，或按 **Ctrl+Alt+A** 添加浮动锚点。
3. 左键点击托盘图标打开设置，右键点击查看全部功能菜单。
4. 随时按 **Ctrl+Alt+R**，即可将所有窗口恢复如初。

| 操作 | 快捷键 |
| --- | --- |
| 置顶或取消置顶 | Ctrl+Alt+T |
| 打开或关闭实时画中画 | Ctrl+Alt+P |
| 添加或移除浮动锚点 | Ctrl+Alt+A |
| 更不透明 / 更透明 | Ctrl+Alt+Up / Down |
| 开关默认透明度 | Ctrl+Alt+O |
| 开关鼠标穿透 | Ctrl+Alt+C |
| 开关深色模式 | Ctrl+Alt+D |
| 开关玻璃模式 | Ctrl+Alt+G |
| 缩小为实时小图块 | Ctrl+Alt+W |
| 裁剪或取消裁剪 | Ctrl+Alt+X |
| 记住或忘记此程序的配置 | Ctrl+Alt+Shift+S |
| 还原此窗口 | Ctrl+Alt+U |
| 还原所有窗口 | Ctrl+Alt+R |
| 查看你的快捷键 | 按住 Ctrl+Alt |

完整功能说明请查阅 **[用户指南](USER_GUIDE.zh-CN.md)**。

## 常见问题

### 软件稳定可靠吗？

WinScreen 源于个人兴趣，最初是为了解决我自己在日常使用 Windows 时遇到的痛点，开发过程中也大量借助了 AI 编程助手的协助——这一点我更愿意坦诚说明。

我能保证的是认真把好每一关：所有改动都会在 Windows 10 和 Windows 11 上实测，收到 Bug 反馈也会及时排查修复，不会置之不理。但单靠我一个人很难覆盖所有的 Windows 版本、硬件环境和第三方软件。这正是社区反馈最宝贵的地方：如果你遇到任何异常，欢迎随时[提交 Issue](https://github.com/DarkLian/WinScreen/issues)。

### 为什么不直接用 PowerToys？

PowerToys 是一套非常优秀的通用 Windows 效率工具集，而 WinScreen 专注的是另一类场景：交互式画中画、应用动态背景、浮动锚点以及更深度的窗口自定义。

WinScreen 旨在补充 Windows 效率工具生态，而不是取代 PowerToys；同时这些功能的实现复杂度也过高，并不适合以 PR 的形式合并进 PowerToys。

### WinScreen 和 WindowTop 有什么不同？

WindowTop 是 WinScreen 的重要灵感来源。两者最大的区别在于：WindowTop 是闭源付费软件，而 WinScreen 基于 MIT 许可证完全免费且开源。

此外，WinScreen 也在不断打磨自己的特色功能，尤其是交互式画中画、动态应用背景以及更顺手的窗口工作流。

### 这个项目会长期维护吗？

WinScreen 是一个凭热爱驱动的非营利开源项目。我计划持续打磨和迭代它，社区的测试、问题反馈和代码贡献都是推动项目前进的重要动力。

同时，得益于 MIT 许可证，任何人都可以随时 Fork 本项目并继续开发。

### 安全吗？

WinScreen 100% 开源，任何人都可以审阅源码、核对每一次提交，或自行从源码编译。

软件不收集也不上传任何个人隐私数据。联网行为仅限于检查更新，以及在你主动填写网络链接时下载对应的背景图片或视频。本地诊断日志只会保存在你的电脑上，除非你主动分享，否则绝不会上传。

## 更新

你可以在 **设置 → 常规 → 版本更新** 中自由选择发现新版本时的处理方式：关闭（默认）、有新版本时提醒我，或在关闭 WinScreen 时自动为你安装。便携版不支持自动更新，检测到新版本时会弹窗提示并为你打开下载页。若需手动更新，只需先退出 WinScreen，再运行新版安装包即可，原有配置会自动保留。

## 反馈与支持

WinScreen 由 DarkLian 在 AI 助手的协助下开发维护。你能给予的最大帮助，就是告诉我们它的实际使用体验。无论是新点子、Bug 反馈，还是哪怕一点点不顺手的细节，都欢迎[提交 Issue](https://github.com/DarkLian/WinScreen/issues)。想了解什么样的反馈最有帮助，可以看看 **[参与贡献](../../CONTRIBUTING.md)**（英文）。

如果 WinScreen 确实帮到了你，也可以在 [Ko-fi](https://ko-fi.com/darklian) 上请作者喝杯咖啡。

## 从源码构建

构建需要 `global.json` 中指定版本的 .NET 10 SDK（如需一并编译可选的增强悬停辅助组件，还需安装 MSVC C++ 生成工具，或通过 `WINSCREEN_ZIG` 指定 Zig）。运行 `.\build.ps1 -SkipInteractive`，生成的安装包会输出到 `dist\local` 目录。

若想了解各功能在不同类型窗口上的具体表现及源码中的判定逻辑，请参阅[功能兼容性](../FEATURE_COMPATIBILITY.md)（英文）。

## 代码签名政策

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

WinScreen 已提交免费代码签名申请，目前仍在等待批准：SignPath Foundation 希望项目先积累更多用户。在此之前，发布版本均保持未签名状态。获批后，安装包及 WinScreen 自身的程序文件将由 GitHub Actions 直接从本仓库构建，且仅在 SignPath 后台经人工审批后才会执行签名。

- **提交者与审查者：**[DarkLian](https://github.com/DarkLian) 在 AI 助手的协助下负责 WinScreen 的代码编写与审查。所有外部贡献均须经 DarkLian 审核后方可合并，其他人无权修改代码或发布版本。
- **审批者：**[DarkLian](https://github.com/DarkLian) 负责逐一审批每次签名请求与版本发布。
- **隐私承诺：**WinScreen 绝不会向外部发送任何关于你或你电脑的信息。仅在你开启更新提醒、自动更新或手动点击**检查更新**时才会联网，且只向 GitHub 查询最新版本号（参见 [GitHub 隐私声明](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement)）。当你为玻璃背景指定网络链接时，程序会直接向该地址拉取素材，目标网站看到的仅是与普通浏览器一致的访问请求。本地保留的简短排查日志绝不会离开你的电脑，除非你主动发送。

## 许可证

[MIT](../../LICENSE)

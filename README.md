# 随手投屏 · SuiShouMirror

**简体中文**　·　[English](README.en.md)

[GitHub 仓库](https://github.com/PurpleScorpion/SuiShouMirror)　·　[CNB 仓库](https://cnb.cool/purplescorpion-2026/SuiShouMirror)　·　[Gitee 仓库](https://gitee.com/fishsweet/SuiShouMirror)

**最新版本 [v1.20.4](https://github.com/PurpleScorpion/SuiShouMirror/releases/tag/v1.20.4)**　·　Windows 10 / 11 x64　·　Android 11 及以上

在 Windows 上无线查看和操作 Android 手机。用鼠标点击和拖动、用键盘翻页，也可以同时投屏多台手机，或在电脑与手机之间拖拽传输文件和文件夹。内置配对向导、兼容性检测和 scrcpy。支持[简体中文和英文](#切换语言)。[更新说明](#如何检查更新)也会跟随界面语言切换。

**v1.20.4 更新**　[首次准备 ADB](#首次准备-adb) 时优先从 Google 中国区下载，失败后自动切换到国际区。安装版可在安装时下载，便携版可在首次启动时选择下载或导入 ZIP。要给离线电脑准备文件，可以在「使用帮助 → 连接手机」保存 ADB 离线包。

## 下载 v1.20.4

| 版本 | 适合场景 | CNB 国内下载 | GitHub | Gitee |
| --- | --- | --- | --- | --- |
| **安装版** | 日常使用，支持保留配置并自动覆盖升级 | [下载安装程序](https://cnb.cool/purplescorpion-2026/SuiShouMirror/-/releases/download/v1.20.4/SuiShouMirror-v1.20.4-win-x64-setup.exe) | [下载安装程序](https://github.com/PurpleScorpion/SuiShouMirror/releases/download/v1.20.4/SuiShouMirror-v1.20.4-win-x64-setup.exe) | [下载安装程序](https://gitee.com/fishsweet/SuiShouMirror/releases/download/v1.20.4/SuiShouMirror-v1.20.4-win-x64-setup.exe) |
| **便携版** | 免安装，解压后即可运行 | [下载 ZIP](https://cnb.cool/purplescorpion-2026/SuiShouMirror/-/releases/download/v1.20.4/SuiShouMirror-v1.20.4-win-x64.zip) | [下载 ZIP](https://github.com/PurpleScorpion/SuiShouMirror/releases/download/v1.20.4/SuiShouMirror-v1.20.4-win-x64.zip) | [下载 ZIP](https://gitee.com/fishsweet/SuiShouMirror/releases/download/v1.20.4/SuiShouMirror-v1.20.4-win-x64.zip) |
| **第三方源码** | FFmpeg、libusb 等库的源码和构建脚本 | [源码 ZIP](https://cnb.cool/purplescorpion-2026/SuiShouMirror/-/releases/download/v1.20.4/SuiShouMirror-v1.20.4-third-party-sources.zip) | [源码 ZIP](https://github.com/PurpleScorpion/SuiShouMirror/releases/download/v1.20.4/SuiShouMirror-v1.20.4-third-party-sources.zip) | [源码 ZIP](https://gitee.com/fishsweet/SuiShouMirror/releases/download/v1.20.4/SuiShouMirror-v1.20.4-third-party-sources.zip) |

随手投屏使用 FFmpeg 9.1 和 libusb 1.0.30，均按 LGPL 2.1 或更高版本分发。上表第三行提供[对应源码和兼容库替换说明](docs/third-party-sources.md)。日常使用只需选择安装版或便携版。Gitee 下载大文件可能需要登录，国内可优先选择 CNB。

**请用上表的 Releases 附件安装或运行。** 安装版选 `-setup.exe`，便携版选 `-win-x64.zip`。仓库首页的「下载 ZIP」和发行页的「Source code」用于获取源码。

> 启动时看到蓝色的「Windows 已保护你的电脑」？请先看[疑难解答](#疑难解答)，也可以[下载源码自行编译](#从源码构建)。

[安装说明与 SHA-256 校验值](./docs/installation.md)　·　[使用说明](./使用说明.md)　·　[历史版本](https://github.com/PurpleScorpion/SuiShouMirror/releases)

![随手投屏 v1.20.4 首页](docs/screenshots/home.png)

## 切换语言

点击首页「文件管理」左边的地球按钮，选择 **简体中文** 或 **English**。首次配对和安装时也可切换。选择会随配置保存，下次打开继续使用。

首次启动按电脑时区选择语言。中国大陆、香港、澳门和台湾对应的时区使用简体中文，其他时区和未识别的时区使用英文。选「跟随电脑时区」可以恢复自动选择。

![点击首页的地球按钮，选择简体中文、English 或跟随电脑时区](docs/screenshots/language.png)

## 双向文件管理与断点续传

**大文件传到一半掉线了？** 保留原文件和接收端的临时文件。原手机重新连上后，随手投屏会核对已传内容，从中断的位置继续传。电脑和手机之间双向传输都支持续传。

手机连接后，点击首页 **文件管理**，无需先投屏。左侧是电脑，右侧是选中手机的共享存储。先在接收端打开目标目录，再把文件或文件夹拖到另一栏的列表中即可复制。按 Ctrl 或 Shift 可多选。

![双向文件管理，电脑与手机两栏之间可直接拖拽文件和文件夹](docs/screenshots/files.png)

- **电脑传到手机**　可以直接从 Windows 资源管理器拖到右侧手机栏，例如先点右侧「下载」，再把整个文件夹拖进去。
- **手机传回电脑**　可以拖到左栏，也可以拖到资源管理器。后者会在电脑上准备临时副本，传大文件时建议直接拖到左栏。
- **查看磁盘**　点击左栏「磁盘」查看本机可访问的硬盘和移动盘。光驱、网络映射盘、隐藏盘和未就绪的设备不列出。插拔移动盘后也可以按 F5 刷新。
- **返回上级**　点击 ↑ 或按鼠标后退键，两栏分别恢复上一次的滚动位置和选中项。
- **重名和删除**　同名默认保留两份，也可选跳过或覆盖。删除需确认，确认后不经过回收站。

### 传输列表

默认 **依次传输**。选 **同时传输** 时最多一起传 3 个文件，其余排队。切回依次传输时，已开始的任务会继续传完。点击「返回文件」可继续浏览或追加文件。可逐个暂停、继续或取消，也可以一次暂停全部任务。

![传输列表示例，10 项中有 3 项正在传输、7 项等待](docs/screenshots/transfers.png)

底栏把已传大小、总大小、速度和预计剩余时间分列显示，数字位数变化时各列保持对齐。

### 如何看校验进度

**绿条看传输，蓝条看校验。** 传输大文件时，如果已传大小暂时不变，可以看右侧「状态」栏的百分比。下图中三个文件分别在校验原文件、核对续传位置和校验接收文件。

![三个校验阶段各自显示蓝色进度条和百分比，底部的传输统计固定对齐](docs/screenshots/checking.png)

「核对续传位置」会检查接收端的临时文件和原文件的对应部分，百分比合并计算。校验完成后才会继续写入。所有任务都在校验时，速度和预计剩余时间显示为「—」。

### 暂停、续传和校验

下图中，视频 01 已传完并通过校验。视频 02 已传 3 GB，等原手机连回后会自动继续。视频 03 是手动暂停的，要点「继续」才会恢复。

![连接中断后，传输列表分别显示已校验、等待手机连接和已暂停](docs/screenshots/resume.png)

- **重启后继续**　重新打开随手投屏，确认原手机已连接同一网络并开启无线调试。手动暂停的任务仍会保持暂停。
- **文件校验**　接收端在 SHA-256 校验通过后才会使用正式文件名。校验大文件需要一些时间。若内容有变，请确认源文件后再点「从头传」。
- **查看记录**　在「传输列表 → 历史记录」查看此前最多 100 条已结束记录。未完成的任务和记录按手机分别保存，由当前 Windows 账户加密。

图中使用模拟设备和示例数据，文件大小和速度仅用于展示界面。更多操作见[双向文件管理说明](使用说明.md#双向文件管理)。

## 安装与升级

### 卸载后重新安装

卸载结果会在屏幕中央弹出，任务栏也会显示随手投屏图标。看到「已卸载随手投屏」时，即使还没点「完成」，也可以直接重新安装。

普通成功提示会在 10 秒后自动关闭。如果有保留的文件路径需要核对，或者卸载失败，窗口会等你手动关闭。

![卸载完成后可直接重装，提示会在 10 秒后关闭](docs/screenshots/removed.png)

### 如何升级到 v1.20.4

**升级无需卸载。** 已安装 v1.16.0 或更高版本时，打开「使用帮助 → 检查更新」，选择检查和下载来源，再点「立即更新」。使用更早的版本时，可沿用旧版的更新流程，或从托盘退出后运行新版安装包。

| 版本 | 点击「立即更新」后 |
| --- | --- |
| 安装版 | 下载安装包并校验，自动退出、原位安装并重启。保留配对、键位和配置位置。 |
| 便携版 | 下载并校验 ZIP，在原程序旁保存新版 EXE。点「退出并启动新版」切换，保留旧文件。 |

新版初始化完成后才会切换现有快捷方式和 Windows 卸载登记，并清理本次替换的旧程序和临时安装包。如果安装或初始化失败，程序会尝试重新打开原版。

**正在投屏时可以先下载。** 选择「后台下载」或关闭下载窗口后，软件会继续下载。结束投屏后，打开「使用帮助 → 检查更新」，点「安装并重启」。

<details>
<summary>查看安装版更新和稍后重启界面（v1.20.5 为演示版本）</summary>

![安装版在 v1.20.4 选择下载来源并自动覆盖升级](docs/screenshots/upgrade.png)

![后台下载完成后可选稍后安装或安装并重启](docs/screenshots/restart.png)

</details>

## 卸载与配置保留

> **默认勾选「同时删除本机配置和键位」，也会删除这台电脑上便携版的设置和键位。** 如需保留，请取消勾选，再点「保留配置并卸载」。直接升级无需卸载旧版。

结束投屏和下载后，在 **使用帮助 → 卸载** 或 Windows **控制面板 → 程序和功能** 中卸载安装版。确认窗口会列出涉及的目录，点击「取消」可继续使用。

![彻底卸载默认勾选删除配置和键位](docs/screenshots/uninstall.png)

<details>
<summary>查看保留配置的卸载方式</summary>

![取消勾选后按钮变为保留配置并卸载](docs/screenshots/keep.png)

</details>

两种方式都会移除安装程序创建的快捷方式、卸载登记、已安装的程序、投屏组件和更新缓存。彻底卸载还会删除可识别的配置文件，并移除清空后的安装目录和默认数据目录。自选目录、个人备份、其他文件及共享 ADB 密钥会保留。临时卸载副本由 Windows PowerShell 在程序退出后清理，详见[卸载说明](使用说明.md#彻底卸载)。

## 安装与配置

### 安装向导

先从托盘退出正在运行的随手投屏，再打开安装程序。选择可写的安装目录，分别勾选需要的快捷方式，点「安装」。安装版默认把配置放在程序旁边。首次安装到空目录时会复制本机便携版的键位和设置，保留原件。之后两套配置独立保存。

![安装向导第一步，选择安装目录](docs/screenshots/location.png)

![安装向导第二步，独立选择桌面和开始菜单快捷方式](docs/screenshots/shortcuts.png)

### 配置与备份

![使用帮助底部的配置文件夹与清理旧版按钮](docs/screenshots/guide.png)

点 **使用帮助 → 配置文件夹** 打开当前目录，备份键位、老板键和鼠标设置等文件。安装版默认把配置放在程序旁边，便携版默认使用 %LOCALAPPDATA%\SuiShouMirror。

要迁移配置，点 **使用帮助 → 配置与清理 → 更改位置**，选择文件夹后点「保存位置」。原文件会保留。若目标已有同名配置，确认后会先备份。

![配置与清理页面中的配置路径和更改位置按钮](docs/screenshots/backup.png)

### 清理旧版

在 **使用帮助 → 清理旧版** 中核对版本、路径和大小。列表默认不勾选，只有选中并确认的旧版程序、安装包和便携压缩包才会移至回收站。可手动添加其他文件夹检查。安装版自动升级只会清理本次替换的旧程序，手动下载的安装包可在这里清理。

![清理旧版窗口，示例中保留了一个未勾选的旧程序](docs/screenshots/cleanup.png)

<details>
<summary>查看小窗口和键鼠快捷键示例</summary>

![小窗口中的细滚动条和底部操作区](docs/screenshots/compact.png)

![使用帮助中的键鼠映射和快捷键](docs/screenshots/help.png)

</details>

## 如何检查更新

**更新说明会跟随界面语言切换。** 在首页切换语言后，点击版本号即可用新语言查看已发现的更新。未分段的旧版说明或缺少翻译的内容会显示原文。三个平台的发行页都保留中英文全文。

从 v1.20.0 升级时，旧客户端仍会同时显示两种语言。从 v1.20.1 起，客户端会按当前语言显示更新说明。

**检查版本和下载文件可以分别选仓库。** 例如，可以在 GitHub 检查版本，再从 CNB 下载同一版本。程序会用检查来源提供的 SHA-256 校验所选版本的安装包或便携 ZIP。

1. 点「使用帮助 → 检查更新」，或右键托盘图标选择「检查更新」。选好 **检查来源**，点 **开始检查**。
2. 无论是手动检查还是启动时自动发现新版，都可以选 **下载来源**，再点 **立即更新**。想重新查询另一平台的版本，可点「换源检查」。

| 选择 | 检查版本 | 下载文件 |
| --- | --- | --- |
| 自动 | 优先检查 GitHub，失败时尝试 Gitee | 依次尝试 CNB、GitHub、Gitee |
| CNB | 仅提供下载 | 只从 CNB 下载 |
| GitHub | 只检查 GitHub | 只从 GitHub 下载 |
| Gitee | 只检查 Gitee | 只从 Gitee 下载 |

手动选择只对本次操作生效。启动时仍按默认规则每天最多自动检查一次，投屏期间只显示更新标记。可在「高级设置」关闭自动检查。

![随手投屏 v1.20.4 手动检查更新，检查来源选择 GitHub](docs/screenshots/check.png)

![随手投屏 v1.20.4 以简体中文显示更新说明，下载来源选中 CNB](docs/screenshots/download.png)

截图使用模拟设备和示例路径，v1.20.5 仅用于演示更新提示。使用 v1.14.0 或 v1.14.1 时，点击首页左上角的版本号即可检查更新。更早版本请直接下载本页的便携版。

## 首次准备 ADB

随手投屏会复用校验通过的 ADB，保留已有配对。缺少组件时，先阅读 [Android SDK 条款](https://developer.android.com/studio/terms)。

**从 v1.20.4 起**，安装版和便携版优先从 Google 中国区下载。连接超时、下载中断或校验失败时，会自动切换到 Google 国际区。两次都失败时可重试或离线导入。主动取消不会触发切换。

- **安装版**　在确认安装时保留「安装时从 Google 自动下载 ADB」，同意条款后点「同意并安装」。也可选择「离线导入 ZIP」，或取消勾选，在首次启动时准备。
- **便携版**　首次启动时选择「直接下载」或「离线导入 ZIP」。
- **离线使用**　在联网电脑上点「使用帮助 → 连接手机 → 保存 ADB 离线包」，或下载 Windows Platform Tools 37.0.4 原包（[中国区](https://googledownloads.cn/android/repository/platform-tools_r37.0.4-win.zip) / [国际区](https://dl.google.com/android/repository/platform-tools_r37.0.4-win.zip)）。把 ZIP 复制到目标电脑，选择「离线导入 ZIP」，无需解压。也支持 [scrcpy 5.1 Windows x64 原包](https://github.com/Genymobile/scrcpy/releases/download/v5.1/scrcpy-win64-v5.1.zip)。

在线和离线都会校验整个原包及三个 ADB 文件。请使用指定版本，保留 ZIP 原样。

![便携版首次启动时可直接下载 ADB 或离线导入 ZIP](docs/screenshots/tools.png)

<details>
<summary>查看安装版下载和离线导入选项</summary>

![安装向导确认页提供自动下载 ADB、离线导入和稍后设置](docs/screenshots/adb-setup.png)

</details>

## 快速开始

适用于 Windows 10 / 11 x64，建议使用 .NET Framework 4.8。手机需运行 Android 11 及以上版本并提供 ADB 无线调试。华为暂不支持，荣耀单独识别。

1. 安装版按向导安装后启动。便携版解压下载的 `SuiShouMirror-v1.20.4-win-x64.zip`，双击 **`便携版\随手投屏 v1.20.4.exe`**。如看到「准备手机连接工具」，请按[首次准备 ADB](#首次准备-adb)完成一次设置。
2. 让手机和电脑连到同一可信局域网，点击 **配对新手机**，选择品牌后按向导开启开发者选项和无线调试。
3. 在手机 **开发者选项 → 无线调试** 中点 **扫描二维码配对设备**。请使用这里的扫码器，相机或微信无法完成配对。也可在电脑选择「用配对码」。
4. 配对成功后选择 **手机投屏** 或 **仅看画面**。下方快捷入口会检测番茄小说、抖音、红果短剧、哔哩哔哩和原神，点已安装的应用即可投屏。下次打开无线调试后，软件会自动查找已配对的手机。

> 无线调试会授权电脑调试手机。请只配对自己信任的电脑，不要分享二维码或配对码。使用结束可关闭无线调试。在借用的电脑上使用后，请在手机的「已配对的设备」中取消配对。

## 键鼠映射

先打开 **手机投屏** 或快捷应用，等画面出现后再从首页进入 **键鼠映射**，选择布局并点 **启用映射**。横竖屏均可使用。仅连接手机或选择「仅看画面」时，只能编辑布局。临时试用不会改写磁盘上的布局。需要保留改动时点 **保存布局**。小米可能需要开启「USB 调试（安全设置）」并重启。

- **番茄小说**　开启点击翻页后，按 ← 点书页左侧，按 → 或空格点书页右侧。可按阅读设置调整位置。
- **原神预设**　内置 18 个键位，摇杆半径 12%，视角速度 70%。「载入原神预设」会保留已有的自定义布局。
- **原神和 DNF**　截取当前画面，拖动按键对准游戏按钮。点「添加按键」后直接按键盘，也可点击屏幕键盘。双击换键，滚轮调整单个按键的大小，方向键微调触点中心。
- **快捷键**　F8 显示或隐藏键位。Esc 触发安卓返回。按 F9 进入视角控制，再按 F9 停用映射。没有视角的布局按一次 F9 即可停用。按住 Alt 暂时释放鼠标。
- **分享**　复制、导出或导入独立的 JSON 布局。同名导入会新增副本，不包含底图或设备信息。新版能读取旧布局，分享新版布局时请使用 v1.13.1 或更新版本。

![原神横屏布局，含 M、B、C、J、V 在内的 18 个键位](docs/screenshots/layouts.png)

![番茄小说竖屏布局](docs/screenshots/reading.png)

<details>
<summary>查看按键录入面板</summary>

![直接按键盘或点击按键录入，已占用按键会变灰](docs/screenshots/assign.png)

</details>

[查看键鼠映射使用说明](使用说明.md#键鼠映射)

## 多台手机同时投屏

两台或更多手机在线时，首页会显示横向卡片。选中手机，再选择投屏方式。每台手机都有独立窗口，可以同时阅读、操作或只看画面。点 **并排显示** 排列窗口，点 **查看窗口** 找回指定画面。老板键可以一起隐藏或恢复所有投屏。

![随手投屏 v1.20.4 多机投屏，三台模拟设备同时投屏](docs/screenshots/multi.png)

## 品牌与兼容性

向导提供小米 / Redmi、OPPO / 一加、vivo / iQOO、真我、三星、荣耀、Google Pixel 和其他安卓的设置路径。已实测 Xiaomi 14 Pro。向导覆盖的品牌不代表每款机型均已验证。

连接后点击 **连接详情**，可查看 Android 版本和虚拟输入接口状态。启动可控投屏后还会检查手机是否识别到虚拟触屏或鼠标。若接口缺失或受限，软件会在本次投屏尝试普通点击，保留原来的偏好。

[查看兼容性表和反馈方式](兼容性.md) · [查看连接详情示例](docs/screenshots/compatibility.png)

![按手机品牌选择设置路径](docs/screenshots/brands.png)

## 鼠标和窗口

| 功能 | 用法 |
| --- | --- |
| 虚拟鼠标 | 默认使用本地光标。左键点按，按住拖动翻页，滚轮上下滑动，鼠标可直接移出窗口。 |
| 兼容模式 | 若点击无响应或定位不准，在「高级设置」切换模式并调整 DPI。轻按左 Alt 释放或重新捕获鼠标。 |
| 普通点击 | 进入「高级设置 → 普通点击」查看当前品牌的操作提示。 |
| 手机息屏 | 投屏时打开首页的「手机息屏」开关，手机屏幕变黑，电脑继续投屏。再点一次恢复亮屏。仅可控制的投屏支持此功能。 |
| 投屏置顶 | 在首页「高级设置」左侧点击「投屏置顶」，按钮显示「已置顶」即生效。再点一次取消。只影响当前手机，退出软件后重置。 |
| 老板键 | 默认 Alt+Q，按一次隐藏窗口，再按恢复。全局快捷键可能与浏览器等应用冲突，可在「使用帮助 → 老板键设置」中修改或停用。 |
| 托盘 | 关闭主窗口会收进托盘。右键选择「退出随手投屏」可结束投屏并关闭本程序的 ADB 服务。 |

![高级设置中的鼠标模式和自动检查更新选项](docs/screenshots/preferences.png)

## 疑难解答

### 为什么打开安装包或便携版时，Windows 提示「已保护你的电脑」？

随手投屏的安装程序和主程序目前都没有 Windows 代码签名，所以 Windows 会显示「发布者未知」。[Microsoft Defender SmartScreen](https://learn.microsoft.com/zh-cn/windows/apps/package-and-deploy/smartscreen-reputation) 还会参考下载文件的信誉。新版本尚未积累足够信誉时，可能出现下图中的蓝色提示。

![SmartScreen 提示「Windows 已保护你的电脑」，以 v1.15.2 为例](docs/troubleshooting/windows-smartscreen.png)

**不确定文件是否可信时，请先选「不运行」。** 这条提示本身不能证明文件有害或安全。

- **核对下载文件**　从本页列出的项目发行版下载，用 PowerShell 的 `Get-FileHash -Algorithm SHA256 -LiteralPath "文件路径"` 计算校验值，与[同版本的校验表](./docs/installation.md#sha-256)对照。安装包、便携 ZIP 和解压后的主程序各有一行。校验值不符时请勿运行。
- **自行编译**　如果对预编译程序有疑虑，可以下载对应版本的源代码，检查代码和构建脚本，再按下方的[构建步骤](#从源码构建)生成自己的程序。

<details>
<summary>为什么暂时没有代码签名？查看 SignPath Foundation 审核回复（已脱敏）</summary>

项目曾申请 SignPath Foundation 的免费开源签名服务。基金会认为项目目前的社区使用情况和独立公开评价还不足以支持申请，欢迎在获得更广泛认可后再次申请。

![SignPath Foundation 审核回复及申请回执，双方姓名均已遮挡](docs/troubleshooting/signpath-decision.png)

</details>

## 从源码构建

[下载主分支源码 ZIP](https://github.com/PurpleScorpion/SuiShouMirror/archive/refs/heads/main.zip)，解压后打开包含 `build.ps1` 的目录。如需编译特定版本，请在[发行页](https://github.com/PurpleScorpion/SuiShouMirror/releases)选择相应版本的 **Source code (zip)**。旧标签的源码包可能包含预编译文件，自行构建时请使用下方命令生成的程序。

需要 Windows x64、.NET Framework 4.8、PowerShell 7、Windows tar 以及 x64 MinGW 工具链。开发环境使用 TDM-GCC-64。确认 `gcc.exe`、`windres.exe`、`objdump.exe` 在 PATH 中。

在仓库根目录运行以下命令。

```powershell
pwsh -File .\build.ps1
```

第一次构建会下载并校验依赖，编译定制的 scrcpy 客户端，生成根目录下带版本号的随手投屏 EXE。构建缓存位于 `.build`。修改 C 代码后使用 `pwsh -File .\build.ps1 -RebuildMouse`。加上 `-Package` 会在构建缓存目录生成便携 ZIP、安装版 EXE 和第三方源码 ZIP，打包时需在 PATH 中提供 Python 3.9+ 的 `python` 命令。版本号来自 Wizard.cs 的程序集版本。

```powershell
pwsh -File .\build.ps1 -Test
& .\.build\Check.exe
```

本版复用了 v1.10.1 的定制投屏客户端。已有该版本的构建缓存时可加 `-UseArchivedClient`，脚本会先校验客户端的 SHA-256，校验失败将停止构建。

每次构建都会运行 `check-languages.ps1`，检查[中文](languages/zh-CN.tsv)与[英文](languages/en.tsv)资源、格式占位符及界面中遗留的固定文案。运行 `& .\.build\Check.exe languages` 可用模拟设备检查时区选择、语言切换、界面漏译和布局。

运行 `& .\.build\Check.exe files` 可用临时目录和本机模拟设备测试双向传输、目录回退和传输列表。

运行 `& .\.build\Check.exe distribution` 验证双源切换、离线导入、组件隔离和库替换。请先把上面的 Platform Tools 37.0.4 原包按原文件名放到 `.build`，或在同意条款后运行 `& .\.build\Check.exe distribution live` 下载测试用原包并验证在线请求。

运行 `& .\.build\Check.exe adb-exit` 可启动两套独立的 ADB 服务，验证关闭主窗口、托盘退出和另一套服务继续响应的行为。此测试无需连接手机。

默认测试使用模拟设备数据，无需连接手机。运行 `& .\.build\Check.exe layouts` 验证布局管理、多指协议、键位提示与隐藏时的触点释放。运行 `& .\.build\Check.exe multi` 可以用独立测试进程验证卡片、窗口排列、手机息屏与亮屏、老板键和单独关闭，测试使用模拟的 ADB 和投屏客户端。原生输入测试在编译定制客户端时运行。已配对且只连接一台测试手机时，可使用 `& .\.build\Check.exe live` 验证实际投屏和触屏设备识别。该测试会短暂打开投屏窗口，并验证快捷应用检测。请勿上传整个测试输出目录。

运行 `& .\.build\Check.exe updates` 测试版本比较、更新界面和文件校验。`& .\.build\Check.exe dual-live` 会模拟 GitHub 连接失败，实际访问两个公开仓库并下载验证。运行 `& .\.build\Check.exe source-live` 可验证从 GitHub 检查后用 Gitee 下载，以及反向操作。运行 `& .\.build\Check.exe cnb-live`，可用 GitHub 的文件摘要验证 CNB 的两种安装包。这些测试不会运行下载的 EXE。

维护者发布正式版时，请参照[三平台发布说明](发布说明.md)，将同一份安装包和便携 ZIP 同步到三个平台。

## 项目与许可

在「使用帮助 → 开源许可」选择组件，即可阅读许可原文。点「查看完整声明」，按 `Ctrl+F` 可在全部声明中查找，按 `Enter` 或 `F3` 查看下一处。安装版和便携版都能离线使用，界面和说明跟随语言设置，许可原文保持不变。

![随手投屏 v1.20.4 的开源许可与第三方声明页面](docs/screenshots/licenses.png)

打开「库源码与替换」可以从三个平台获取同一份版本对应的源码包。[使用兼容 DLL](docs/third-party-sources.md) 时，带 `--use-local-libraries` 启动可使用独立目录。普通启动仍会校验并修复默认组件。

![从开源许可页获取库源码并查看替换方法](docs/screenshots/sources.png)

- 本项目自写代码采用 [MIT 许可证](LICENSE)。项目为独立开发，与各手机厂商、番茄小说及 scrcpy 官方无隶属关系。
- [scrcpy 5.1](https://github.com/Genymobile/scrcpy/tree/v5.1) 采用 [Apache 2.0](licenses/scrcpy-Apache-2.0.txt)，提供投屏和控制功能。定制客户端的修改见 [构建脚本](build-mouse.ps1)、[本地触屏](local-touch.h) 和 [兼容模式输入](motion.h)。
- [QRCoder 1.7.0](https://www.nuget.org/packages/QRCoder/1.7.0) 采用 [MIT 许可](licenses/QRCoder-MIT.txt)，用于生成配对二维码。应用入口图示和设置示意图由项目绘制，第三方组件及商标的权利由各自权利人保留，详见 [许可与第三方声明](./packaging/许可与第三方声明.txt)。

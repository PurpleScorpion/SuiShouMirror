# 随手投屏 v1.20.4 安装版

从 [CNB](https://cnb.cool/purplescorpion-2026/SuiShouMirror/-/releases/download/v1.20.4/SuiShouMirror-v1.20.4-win-x64-setup.exe)、[GitHub](https://github.com/PurpleScorpion/SuiShouMirror/releases/download/v1.20.4/SuiShouMirror-v1.20.4-win-x64-setup.exe) 或 [Gitee](https://gitee.com/fishsweet/SuiShouMirror/releases/download/v1.20.4/SuiShouMirror-v1.20.4-win-x64-setup.exe) 下载安装包，退出正在运行的随手投屏，再按向导选择安装位置和快捷方式。安装只针对当前 Windows 用户。

可在安装向导中选择简体中文或 English。安装后，点击首页「文件管理」左侧的地球按钮即可更改语言。

如遇「Windows 已保护你的电脑」，请先看[疑难解答](../README.md#疑难解答)。本页下方列出了安装包、便携 ZIP、主程序和第三方源码包的 SHA-256 校验值。

从 v1.16.0 开始，安装版点「立即更新」即可下载安装包、校验文件并在原目录升级。选择后台下载时，结束投屏后点「安装并重启」。从 v1.15.x 或更早版本升级仍沿用原流程，无需卸载。

首次安装到空目录时会复制便携版配置，保留原文件。配置默认保存在安装目录中，可在「使用帮助 → 配置与清理」更改。

本机会自动复用校验通过的 ADB。从 v1.20.4 起，若缺少 ADB，可以在确认安装时下载，选择「离线导入 ZIP」，或取消自动下载并在首次启动时准备。在线获取先尝试 Google 中国区，失败后自动切换到国际区。详见[首次准备 ADB](../README.md#首次准备-adb)。

**第三方源码 ZIP** 供查阅、构建和替换 FFmpeg 与 libusb 等库使用，详见[库源码与替换](third-party-sources.md)。日常安装不需要下载源码包。

在「使用帮助 → 卸载」或 Windows「控制面板 → 程序和功能」中卸载。**彻底卸载默认会删除本机的配置和键位，包括便携版的设置。** 想保留时，请取消勾选「同时删除本机配置和键位」，再点「保留配置并卸载」。详见[使用说明](../使用说明.md)。

卸载结果会显示在前台和任务栏。看到「已卸载随手投屏」后即可重新安装，无需先关闭提示。

## SHA-256

| 文件 | 校验值 |
| --- | --- |
| 安装版 EXE | 623A8AAEDE474B23E1F28ACE47FADCA3D12BB7D194BA12E2EB35972F79895CD6 |
| 便携版 ZIP | 35B62872C194A972ADF7882EC986F0DF1B1F9B79C059447EC7DE6C1F0BA3FE2B |
| 两个版本的主程序 | C0E954937F7C94FFC20F7E5435F05E8291172652A71FB05B020804E8DE5C4C97 |
| 第三方源码 ZIP | 305E3D17FF5EAAAE8A56C3CF0D8EA2FE7101288095C6D71B868A5AAE6B757D59 |

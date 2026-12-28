# SuiShouMirror · 随手投屏

[简体中文](README.md) · **English**   |   [GitHub](https://github.com/PurpleScorpion/SuiShouMirror) · [CNB](https://cnb.cool/purplescorpion-2026/SuiShouMirror) · [Gitee](https://gitee.com/fishsweet/SuiShouMirror)

Mirror and control Android phones from Windows over your local network. Use your mouse to turn pages, map keys to touch controls, show several phones side by side, or drag files between your PC and a phone. The app includes a pairing wizard and scrcpy. On a new PC, it helps you obtain ADB.

**Windows 10 or 11 x64** · **Android 11 or later with Wireless debugging** · .NET Framework 4.8 recommended

**Latest release [v1.21.11](https://github.com/PurpleScorpion/SuiShouMirror/releases/tag/v1.21.11)** · [Switch between English and Simplified Chinese](#choose-a-language)

**New in v1.21.11** · [Key mapping](#map-keys-to-touch-controls) now supports **Dynamic stick** for games where the stick appears under your finger. Hold W, press A to move diagonally, then release A to go straight again.

## Download v1.21.11

| Edition | Best for | GitHub | CNB |
| --- | --- | --- | --- |
| Installer | Shortcuts and in-place upgrades | [Setup](https://github.com/PurpleScorpion/SuiShouMirror/releases/download/v1.21.11/SuiShouMirror-v1.21.11-win-x64-setup.exe) | [Setup](https://cnb.cool/purplescorpion-2026/SuiShouMirror/-/releases/download/v1.21.11/SuiShouMirror-v1.21.11-win-x64-setup.exe) |
| Portable | Running without installation | [ZIP](https://github.com/PurpleScorpion/SuiShouMirror/releases/download/v1.21.11/SuiShouMirror-v1.21.11-win-x64.zip) | [ZIP](https://cnb.cool/purplescorpion-2026/SuiShouMirror/-/releases/download/v1.21.11/SuiShouMirror-v1.21.11-win-x64.zip) |
| Library sources | FFmpeg, libusb, dependencies and build scripts | [Sources](https://github.com/PurpleScorpion/SuiShouMirror/releases/download/v1.21.11/SuiShouMirror-v1.21.11-third-party-sources.zip) | [Sources](https://cnb.cool/purplescorpion-2026/SuiShouMirror/-/releases/download/v1.21.11/SuiShouMirror-v1.21.11-third-party-sources.zip) |

Choose a release asset ending in `-setup.exe` or `-win-x64.zip`. The repository’s **Download ZIP** and **Source code** links contain source files. [Check the published SHA-256 hashes](docs/installation.md#sha-256) before running a download.

SuiShouMirror uses FFmpeg 9.1 and libusb 1.0.30 under LGPL 2.1 or later. The third download row provides their corresponding sources. See [build and replacement instructions](docs/third-party-sources.md). Only the installer or portable ZIP is needed to run the app.

- **Installer** — Quit any running copy from the system tray. Choose a writable folder and the shortcuts you want, then click **Install**. Installation applies to your Windows account.
- **Portable** — Extract the archive and run `随手投屏 v1.21.11.exe`. The executable keeps its Chinese filename in both languages.

<details>
<summary>See the installation folder and language options</summary>

![Setup wizard with the language selector and a sample installation folder](docs/screenshots/en/setup.png)

</details>

### First-time ADB setup

The app reuses verified ADB files and keeps existing pairings. If ADB is missing, review the [Android SDK terms](https://developer.android.com/studio/terms).

Choose a source during installation, on first launch or when saving an offline ZIP. **Auto** tries Google’s China server first, then Global if the download or verification fails. **China** and **Global** use only the server you select.

The app shows the active server, progress and download speed. If the connection is slow, select another source to stop the current request and restart from zero. Canceling a download also stops automatic retries.

- **Installer** · Leave the ADB download option checked and choose **Agree and install** if you accept the terms. You can also choose **Import ZIP**, or clear the checkbox to set up ADB on first launch.
- **Portable** · Choose **Download now** or **Import ZIP** at first launch.
- **Offline** · On a connected PC, select **Help → Connect → Save offline ADB ZIP**, or download the original Windows Platform Tools 37.0.4 ZIP from Google ([China](https://googledownloads.cn/android/repository/platform-tools_r37.0.4-win.zip) / [global](https://dl.google.com/android/repository/platform-tools_r37.0.4-win.zip)). Copy it to the other PC and choose **Import ZIP** without extracting it. The [original scrcpy 5.1 Windows x64 ZIP](https://github.com/Genymobile/scrcpy/releases/download/v5.1/scrcpy-win64-v5.1.zip) also works.

Both methods verify the complete archive and the three required ADB files. Keep the ZIP intact and use the specified version.

![Download ADB or import an original ZIP at first launch of the portable edition](docs/screenshots/en/tools.png)

<details>
<summary>See the ADB options during installation</summary>

![Download ADB during setup, import a ZIP or defer setup until first launch](docs/screenshots/en/adb-setup.png)

</details>

![Home screen with the language selector to the left of Files](docs/screenshots/en/home.png)

## Choose a language

Click the globe marked **中文** or **EN** next to **Files**. Choose **English** or **简体中文**. You can also change the language on the first pairing screen or in the installer. The app saves your choice with your settings.

On first use, the app checks the PC’s time zone. It selects Simplified Chinese for the time zones used in mainland China, Hong Kong, Macao and Taiwan. All other zones, including unknown zones, use English. Select **Follow PC time zone** to return to automatic selection on startup. The app uses the zone identifier, so another region with the same UTC offset can still default to English.

![Choose English, Simplified Chinese or Follow PC time zone](docs/screenshots/en/language.png)

## Pair your phone

1. Connect both devices to the same trusted local network. The PC can use Ethernet. Keep the phone unlocked. No USB cable or Bluetooth connection is required.
2. Choose **Pair phone**, pick the brand and follow the wizard to enable **Developer options → Wireless debugging**. Open the Wireless debugging page on the phone.
3. Tap **Pair device with QR code** on that page and scan the code on the PC. A regular camera or messaging app cannot pair the phone.
4. If scanning fails, choose **Use pairing code** on the PC. On your phone, open the pairing-code dialog and use the address, port and six-digit code shown together. Keep the dialog open while pairing.
5. Choose **Mirror & control** to interact with the phone or **View only** to watch. **Files** works as soon as the phone connects.

![The Wireless debugging step in the Xiaomi and Redmi guide](docs/screenshots/en/wireless.png)

**Already paired?** Enable Wireless debugging again on the same network. The app looks for the phone automatically. For **Connect manually**, use the current IP address and port on the main Wireless debugging page. The temporary pairing port serves a different purpose and can change.

**Access and privacy.** Pairing gives the PC debugging access. Keep the QR code and pairing code private. Turn off Wireless debugging when finished. On a borrowed PC, also remove the PC under **Wireless debugging → Paired devices** on the phone.

## Mirror and control

- The local cursor lets you click, drag, scroll and move outside the mirror window. Use **Advanced** to change control mode or pointer speed. In captured mouse mode, tap **Left Alt** to release or recapture the pointer.
- Choose **··· → Screen off** in a regular mirror with control enabled. Click **Wake phone screen** to restore it. Detached apps, view-only sessions and audio forwarding have no screen power controls. The mirror shortcuts are **Left Alt + O** and **Left Alt + Shift + O**. This requires control mode and does not lock the phone.
- Select a phone card to act on that device. Start a separate mirror for each phone, use **Tile windows** to arrange them and **Keep on top** to pin the selected mirror.
- **Quick launch** checks for Fanqie Reader, Douyin, Hongguo, Bilibili and Genshin Impact. Click **Check again** after installing or removing an app. If both Genshin editions are available, the Chinese edition takes priority.
- **Alt + Q** (default) hides or restores the windows together. Change the shortcut in **Help → Keyboard shortcuts**. Closing the main window leaves the app in the system tray. Right-click the tray icon and choose **Quit SuiShouMirror** to close its mirrors and its private ADB service. Other apps’ ADB services and your phone pairings remain available.

### App windows and audio

- **Detach the active app.** Open an app full screen on your phone. When its name appears under **On phone**, select **Detach to PC**. Repeat for other apps. Reopening one on your phone closes its own PC window. Quick launch still opens apps on the phone. Some Android builds and apps block the move or reload the page.
- **Restrictions.** WeChat, Alipay, their system clones, and banking or bank card apps cannot be detached. Regular phone mirroring remains available. Only exact package IDs approved in the [built-in app list](assets/app-names.tsv) are eligible. If a detached window switches to a blocked or unlisted app, that window closes upon detection. Other mirrors stay active.
- **Protected screens.** If Android reports protected content in a detached window, a notice appears in its title bar. If the screen goes blank, use Back or close the window and continue on your phone.
- **Audio.** Choose phone, PC, or both. Audio works without video and covers the device, including other apps. Dual playback needs Android 13+ and apps may block capture. Closing the video window leaves audio running. Use the tray menu to stop it.
- **Window controls.** A regular mirror has Recents, Home and Back at the bottom. Detached apps have Back at the top left. View-only sessions and key mapping hide the bottom bar. Click the title bar pin to keep that window on top. Open **···** to change the theme.
- **Immersive mode.** Press **F11** by default or choose **··· → Enter immersive mode**. Hover at the top to reveal the title bar, or at the bottom to reveal navigation if enabled. Press the shortcut again or select **··· → Exit immersive mode**.

![The highlighted pin keeps this window on top](docs/screenshots/en/pin.png)

### Audio modes and lip sync

Connect your phone, choose **Audio → PC only**, pick a mode and click **Apply**. For shows, start audio before opening a mirror or detaching the app. You can listen to music without opening a video window.

| Mode | Audio buffer | Added video delay | Best for |
| --- | ---: | ---: | --- |
| Low latency | 65 ms | 0 ms | Games and interactive control |
| Balanced (default) | 120 ms | 55 ms | Everyday mirroring |
| Video | 200 ms to 3 s, six levels | 135–2980 ms, paired with audio | Movies and shows with dialogue |
| Music | 500 ms to 5 s, six levels | 0 ms | Music without a video window |
| Custom | 30–5000 ms | 0–5000 ms | Fine adjustments for your setup |

**Watching a show?** Choose **Video** and pick 200 ms, 500 ms, 1 s, 1.5 s, 2 s or 3 s. The 1 s level pairs a 1000 ms audio buffer with 980 ms of video delay. If you still hear gaps, try 1.5 s. Video delay changes to 1480 ms. A longer video buffer uses more memory and makes controls feel slower.

![Video mode in v1.21.11 with a 1 s buffer and 980 ms of video delay](docs/screenshots/en/audio.png)

**Just listening?** Choose **Music** and pick 500 ms, 1 s, 1.5 s, 2 s, 3 s or 5 s. Only the sound is delayed. With a longer buffer, you will hear changes later when you pause or skip a track.

<details>
<summary>See the six Music levels</summary>

![Music mode with a 3 s buffer and no additional video delay](docs/screenshots/en/music.png)

</details>

- **Already watching?** Audio changes apply immediately. Choose **Apply and reopen** to update the video delay on a regular mirror when available. **Apply** alone keeps the current window. For a detached app, close its window and detach the app again. New windows have no added delay when forwarding is off.
- **Adjust lip sync.** Actual latency depends on the phone, network and audio device. In Custom, choose **Suggest** for a starting value. If sound arrives late, increase video delay. If sound arrives early, reduce it. The buttons adjust it in 10 ms steps.
- **Check for dropouts.** Audio shows buffer gaps reported in the last 15 seconds and their total duration for the current stream. Repeated gaps trigger a warning on Home. The app keeps your chosen settings and windows open. The monitor only measures the player's buffer. It cannot diagnose the source audio or the speaker.
- **On reconnect.** The app remembers your mode, the last level for Video and Music separately, and your custom values. Turn forwarding on manually each time. Audio is never recorded and the counters reset when you stop forwarding.

### Keyboard shortcuts

Open **Help → Keyboard shortcuts**, or right-click the tray icon and select **Keyboard shortcuts**. Click a shortcut, press a key or combination, then choose **Save**. You can turn either shortcut off or choose **Restore defaults** and save.

| Action | Default | Scope |
| --- | --- | --- |
| Hide windows | Alt+Q | Hide or restore SuiShouMirror windows from any app |
| Immersive mode | F11 | Toggle only the active mirror or detached app |

A single letter assigned to Hide windows can interrupt typing in other apps. Choose a function key or a combination instead. The two active shortcuts must differ. F8 and F9 control key mapping. Left Alt+O and Left Alt+Shift+O turn the phone screen off and on during a regular control session.

![Customize both keyboard shortcuts](docs/screenshots/en/keyboard-shortcuts.png)

## Map keys to touch controls

Open **Key mapping** during a mirror session. Choose Genshin Impact, DNF, Fanqie Reader or a custom layout. Start mapping directly, or use **Save layout** to keep edits. Layouts support portrait and landscape.

| Action | Control |
| --- | --- |
| Show or hide key labels | F8 |
| Use a stick that appears under your finger | Select the **WASD** stick on the canvas and turn on **Dynamic stick** next to **Stick radius**. |
| Enter camera control, then stop mapping | F9, then F9 again. A layout without camera control stops on the first press. |
| Temporarily release the pointer in camera mode | Hold Alt. Release Alt to resume. |
| Send Android Back | Esc |
| Turn pages in Fanqie Reader | Enable tap-to-turn on the phone. Use ← for the previous page and → or Space for the next. |

![Key mapping editor with the built-in Genshin Impact layout](docs/screenshots/en/layouts.png)

Capture a screen for alignment. Drag a control onto its target, use the arrow keys for fine adjustments and scroll to resize it. Double-click to rebind a key. Touches use each control’s center. Duplicate a layout to keep variants. Export and import JSON to share one. A name conflict creates a copy. The background image stays on your PC.

**Dynamic stick** is off by default and saved per layout. Place the center inside the game's movement area. Pressing a direction key starts a short drag from the center. Changing direction keeps the same touch active. Releasing the last direction key lifts it immediately. Very short taps may end before the game detects movement. When sharing with an older app, turn off Dynamic stick before exporting.

On some Xiaomi phones, simulated touch requires **USB debugging (Security settings)** and a reboot. Check the guide in **Advanced** if Android rejects input. The default virtual mouse can work without that setting.

## Transfer files in either direction

Select a connected phone and open **Files**. The left pane shows the PC and the right pane shows the phone’s shared storage. Open a destination folder, then drag files or entire folders into the opposite pane. Hold Ctrl or Shift to select more than one item.

- Drag from Windows File Explorer directly to the phone pane. Dragging back to File Explorer prepares a temporary copy on the PC. For large transfers, drag to the left pane to save temporary space.
- Go up with **↑** or the mouse Back button. Each pane remembers its selection and scroll position. Press F5 to refresh available local and removable drives.
- Name conflicts default to **Keep both**. **Skip** leaves the destination untouched. **Replace** overwrites it. **Confirmed deletions bypass the Recycle Bin.**
- Open **Transfers** for individual progress. Choose **One at a time** or **Up to 3 at once**. Switching back to one at a time lets active transfers finish. You can return to the files and add more work.

![Drag files between a PC on the left and a phone on the right](docs/screenshots/en/files.png)

### Pause, reconnect and verify

Keep the original file, destination folder and `.ssm-r-*.part` files intact. If the connection drops, reconnect the same phone. After a restart, reopen the app. Interrupted transfers resume after the app checks the partial copy. Manually paused transfers wait for you to click **Resume**.

Green bars show bytes transferred. Blue bars track verification of the source, the resume position and the received file. The final filename is assigned after SHA-256 verification. If the source changes, check it before restarting the transfer from the beginning.

![Transfer queue showing source file verification progress](docs/screenshots/en/transfers.png)

The screenshots use simulated devices and sample files.

Windows protects each phone’s unfinished jobs and up to 100 completed entries using your account. If a drag to File Explorer ends early, use the folder link after the resumed transfer finishes.

Select **Clear history** next to **Transfers** or above the transfer list. Confirm the count to remove finished entries for this phone. Files on both devices and resume progress are kept.

<details>
<summary>Preview the Clear history confirmation</summary>

![Confirm the number of finished transfer records to remove](docs/screenshots/en/clear-history.png)

</details>

## Updates, backups and removal

**Release notes follow the app language.** After switching languages, click the version number on the home screen to read the same update in your new language. Older notes without language sections and notes without a translation appear in their original form. All three release pages include both languages.

If you’re upgrading from v1.20.0, you’ll still see both languages in that update window. Starting with v1.20.1, the app shows release notes in your selected language. The screenshot shows a simulated update to v1.21.12.

![SuiShouMirror v1.21.11 showing English release notes and download sources](docs/screenshots/en/download.png)

**Update window won’t open in an older version?** Finish any file transfers, then quit SuiShouMirror from the system tray. Run the installer above in the same folder or extract the new portable ZIP and run the new executable. You can keep your transfer history.

- **Help → Check for updates** lets you choose where to check and where to download separately. Automatic checks try GitHub, then Gitee. Automatic downloads try CNB first and switch to GitHub if needed. A manual choice applies to that operation. The app verifies the download using the SHA-256 digest from the source you checked.
- Starting with v1.21.9, you can check for updates with your phone connected and your transfer history intact. If a file transfer is running, wait for it to finish and try again.
- By default the app checks at startup at most once per day. Turn this off in **Advanced**. You can download while mirroring and finish the upgrade afterward.
- **Upgrading from v1.20.4 or earlier** · If checking on Gitee shows an update without an **Update now** button, check again on GitHub or use the download links above.
- **Installed copies** from v1.16.0 onward upgrade in place. Choose **Install and restart** when ready. If initialization fails, the updater tries to reopen the previous version. **Portable copies** keep the original executable and settings. Existing shortcuts still point to the old file.

![Update message shown during a file transfer](docs/screenshots/en/transfer-busy.png)

- **Help → Config folder** opens the folder for backup. Installed copies default to the program folder. Portable copies use `%LOCALAPPDATA%\SuiShouMirror`. A first installation in an empty folder can copy the portable settings. The two copies then store their preferences independently.
- Use **Help → Settings & cleanup → Change location** to move settings. The original files remain available. **Help → Clean up** lists old builds and packages. Only files you select and confirm go to the Recycle Bin.
- Uninstall from **Help → Uninstall** or Windows **Control Panel → Programs and Features**. **The default removal option deletes recognized settings and key layouts for both installed and portable copies.** Clear that option to keep your data. Personal files and shared ADB keys remain.

**Remove ADB from the portable app** · End mirroring, transfers and downloads, then close File Manager. Select **Help → Remove ADB → Remove and exit**. This stops the app’s own server and removes only its verified adb.exe, AdbWinApi.dll and AdbWinUsbApi.dll. Pairings, settings, key layouts, saved ZIPs and other software’s copies of ADB are kept. You can then delete the portable executable.

Both editions share these three files under the same Windows account. The next time you open either edition, download or import ADB once.

## Troubleshooting

**Windows protected your PC.** These builds do not have a Windows code-signing certificate. The [SignPath Foundation application](docs/troubleshooting/signpath-decision.png) was declined. If you see the [SmartScreen prompt](docs/troubleshooting/windows-smartscreen.png), verify the source and compare the file hash with the published value. A matching hash confirms that the files match. If you are unsure, leave the executable closed and review or build the source.

**Phone not found.** Check the network and the current Wireless debugging port. A guest Wi-Fi network or device isolation can prevent discovery. If the phone forgot this PC, pair it again. **Details** shows the Android version and virtual input support. The Xiaomi 14 Pro has been tested. Other brands depend on their Android build. Huawei is currently unsupported. Honor is checked separately. See the [compatibility guide in Chinese](兼容性.md).

## Build from source

Use Windows x64 with .NET Framework 4.8 and PowerShell 7.

```powershell
pwsh -File .\build.ps1
pwsh -File .\build.ps1 -Package
```

The build creates a versioned executable in the repository root. Packaging requires Python 3.9+ on PATH as `python`. The installer, portable ZIP, library source ZIP and dependency cache go in `.build`. The version comes from `Wizard.cs`. The build verifies the SHA-256 of the official scrcpy 5.1 Windows x64 archive and uses the original client and server.

SuiShouMirror handles virtual touch, wheel gestures and relative motion locally and preserves saved DPI settings. Successful upgrades and portable launches remove known legacy clients by filename and SHA-256. Files in use are retried on the next launch.

```powershell
pwsh -File .\check-languages.ps1
pwsh -File .\build.ps1 -Test
& .\.build\Check.exe
& .\.build\Check.exe distribution
& .\.build\Check.exe pointer
& .\.build\Check.exe languages
& .\.build\Check.exe files
& .\.build\Check.exe layouts
& .\.build\Check.exe multi
& .\.build\Check.exe projection
& .\.build\Check.exe sound
& .\.build\Check.exe native-sound
& .\.build\Check.exe native-tools
& .\.build\Check.exe native-window
& .\.build\Check.exe shortcuts
& .\.build\Check.exe updates
```

For the distribution tests, put the original `platform-tools_r37.0.4-win.zip` next to `Check.exe`. Alternatively, after accepting the Android SDK terms, run `& .\.build\Check.exe distribution live` to fetch the test archive and exercise real downloads.

These checks use simulated devices. The pointer test checks absolute and relative motion, wheel gestures, input timing, focus loss and cleanup of known legacy files. The native audio test delays synthetic silence by 320 ms to exercise the player’s dropout reports. Run `& .\.build\Check.exe native-window measure` to compare video delays. Actual lip sync still depends on your phone and playback device.

The tests use no personal media. The language check validates [Chinese](languages/zh-CN.tsv) and [English](languages/en.tsv) keys and placeholders. The UI tests render both languages and exercise switching while a task is active. Keep test outputs private. See the [user guide](使用说明.md) and [release guide](发布说明.md) in Chinese.

## License and credits

Go to **Help → Licenses** and select a component to read its license. Choose **View all notices** and press `Ctrl+F` to search the entire document. Press `Enter` or `F3` to find the next match. Both editions work offline. The headings and explanations follow the app language. License texts stay in their original language.

![Open-source licenses and third-party notices in SuiShouMirror v1.21.11](docs/screenshots/en/licenses.png)

Choose **Library sources** to download the version-matched code from CNB or GitHub. Launch with `--use-local-libraries` to [use compatible DLLs in a separate directory](docs/third-party-sources.md). Normal launches keep the verified stock libraries.

![Library source downloads and optional DLL replacement](docs/screenshots/en/sources.png)

The project’s own source is available under the [MIT license](LICENSE). SuiShouMirror is an independent project. It uses [scrcpy 5.1](https://github.com/Genymobile/scrcpy/tree/v5.1) under [Apache 2.0](licenses/scrcpy-Apache-2.0.txt) and [QRCoder 1.7.0](https://www.nuget.org/packages/QRCoder/1.7.0) under [MIT](licenses/QRCoder-MIT.txt). See the [virtual mouse](VirtualPointer.cs), [local input channel](InputTunnel.cs) and [third-party notices](packaging/许可与第三方声明.txt). The app uses original shortcut pictograms and settings diagrams. Third-party software and trademarks remain subject to their own terms.

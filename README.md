# FrameLight ⚡ 掉帧，见红。 ‧ When FPS drops, the numbers turn red.

**两行数字，盯住每一次卡顿。** 一个为 Windows 游戏设计的轻量帧率浮窗，左上角只显示 FPS 和 1% Low。帧率骤降时，两行橙黄色数字一起变红。切出游戏后，浮窗自动隐藏。

**Two numbers, one glance.** FrameLight shows FPS and 1% Low in the top-left corner of your game on Windows. Both numbers turn from amber to red when the frame rate drops sharply. Switch away from the game and the overlay disappears.

<p align="center"><img src="preview/settings.png" width="420" alt="FrameLight 设置与正常帧率预览 / Settings and normal FPS"> <img src="preview/drop.png" width="420" alt="帧率骤降变红预览 / Frame drop alert"></p>

## Windows x64 免编译版 ‧ Windows x64 · Ready to run

[下载 / Download FrameLight v0.3.0 ZIP](https://github.com/JACKjack403/FrameLight/releases/download/v0.3.0/FrameLight-v0.3.0-win-x64.zip) · [版本记录 / Releases](https://github.com/JACKjack403/FrameLight/releases)

升级前请从托盘退出旧版。完整解压到可写目录，双击 **Start-FrameLight.exe**。首次运行通过 Windows PowerShell 查询本机 Intel Graphics Software，校验并复制匹配的客户端到解压目录，启动器随后退出。无需 Python、编译器或管理员权限。程序未做代码签名。

When upgrading, exit the previous version from the tray first. Extract the entire ZIP to a writable folder and double-click **Start-FrameLight.exe**. On first launch, Windows PowerShell locates Intel Graphics Software on your PC. The launcher verifies and copies the matching client into the extracted folder, then exits. No Python, compiler or administrator privileges are required. The executables are unsigned.

**兼容性**　需要 Windows x64、.NET Framework 4.x 和已运行的 Intel Graphics Software 配套 PresentMon 服务。本机验证的 AppUp.IntelArcSoftware 版本为 26.40.2803.0，客户端为 2.5.1.1。其他版本可能无法匹配。请勿从不明网站下载 DLL。以下排查无需安装 FrameLight。

**Compatibility** · Requires Windows x64, .NET Framework 4.x and the matching PresentMon service bundled with Intel Graphics Software. We tested AppUp.IntelArcSoftware 26.40.2803.0 with client 2.5.1.1. Other versions may be incompatible. Avoid DLLs from unknown sources. You can follow the troubleshooting steps below without installing FrameLight.

## 怎么看这两行数字？ ‧ Reading the overlay

| 显示 / Display | 中文 | English |
| --- | --- | --- |
| FPS | 默认看最近 1 秒的帧率，反映当前画面有多流畅。 | The frame rate over the last second by default. |
| 1% Low | 默认看最近 5 秒，把最慢 1% 的帧间隔取平均，再换算成帧率。偶尔卡一下时，这个数字可能比 FPS 低很多。 | By default, FrameLight averages the slowest 1% of frame intervals over five seconds and converts that time to FPS. A brief hitch can pull this number well below the current FPS. |
| 两行变红 / Red alert | 默认比较最近半秒与此前 5 秒的帧率。下降达到 25% 时，两行数字至少变红 2 秒。 | By default, both numbers turn red for at least two seconds when FPS over the last half second falls by 25% or more relative to the preceding five seconds. |

例如，此前 5 秒平均为 120 FPS，最近半秒降到 85 FPS，就会触发默认提醒。若帧率一直稳定在 60 FPS，单凭这个数值不会触发提醒。单击托盘图标可以调整提醒阈值和统计时间。

For example, a drop from 120 FPS to 85 FPS triggers the default alert. A steady 60 FPS alone won’t trigger it. Click the tray icon to adjust the threshold and time windows.

**看不到浮窗？** 确认游戏窗口在前台。新装的游戏可在设置里点「刷新游戏列表」。如果独占全屏挡住了浮窗，可以试试无边框窗口模式。

**No overlay?** Bring the game to the foreground. For a newly installed game, click “刷新游戏列表” (Refresh game list) in Settings. If exclusive fullscreen hides the overlay, try borderless windowed mode.

## 华硕 ROG 幻 16 Air GU605CM 独显直连仍周期性掉帧，CPU 降频、功耗骤降怎么办？

**ASUS ROG Zephyrus G16 GU605CM — Why do FPS, CPU clocks and power dip periodically even in dGPU-only mode?**

本机使用 BIOS GU605CM.310、Intel Core Ultra 9 285H、Intel Arc 140T 核显和 GeForce RTX 5060 Laptop GPU。接电、独显直连时，Apex 跑动和打靶仍有间歇性卡顿。排查时也用原神做了验证。

We tested a laptop running BIOS GU605CM.310 with an Intel Core Ultra 9 285H, Intel Arc 140T integrated graphics and a GeForce RTX 5060 Laptop GPU. Apex Legends stuttered while moving and shooting, even on AC power in dGPU-only mode. We also tested Genshin Impact.

### 先试这三步，保留 NVIDIA 即时回放 ‧ Three steps to try while keeping NVIDIA Instant Replay on

1. 固定画质、供电模式和场景，例如 Apex 靶场同一路线。观察是否每隔约半秒就卡一下。<br>Keep graphics settings and power mode fixed. Repeat the same route in the Apex firing range and watch for a hitch roughly every half second.
2. 在 NVIDIA 覆盖层关闭性能统计显示、停止手动性能日志，保留即时回放。暂时退出其他使用 FrameView SDK 的监控工具。仅隐藏浮窗可能仍有后台采集。<br>In the NVIDIA overlay, turn off performance statistics and stop manual performance logging. Leave Instant Replay on. Temporarily exit other monitoring tools that use the FrameView SDK. Hiding a widget may leave data collection running.
3. 回到相同场景复测。若卡顿改善，逐个恢复监控功能，找出复现条件。无需改 BIOS、禁用核显、关闭整个 NVIDIA 覆盖层或让核显持续运行。<br>Repeat the same scene. If stuttering improves, re-enable monitoring features one at a time to find the trigger. There is no need to change BIOS settings, disable the iGPU, turn off the entire NVIDIA overlay or keep the iGPU awake.

### 本机如何定位到 FvContainer.exe ‧ Tracing the wake-ups to FvContainer.exe

- 一次 Apex 跑动与打靶记录共 34,921 帧，平均 117.7 FPS，1% Low 44.0 FPS。按 556 ms 周期划分，较慢的一半时间包含 165 个 CPU 功耗低于 25 W 的采样中的 158 个，以及 344 个超过 20 ms 的慢帧中的 267 个。25 W 仅用于分析。这局没有同步记录核显电源状态。<br>Across 34,921 frames of movement and shooting in Apex, we measured 117.7 FPS on average and a 1% Low of 44.0 FPS. The slower half of each 556 ms cycle accounted for 158 of 165 CPU power samples below 25 W and 267 of 344 frames longer than 20 ms. We used 25 W only as an analysis threshold. We did not record iGPU power states during that session.
- 退出游戏后，六轮各约 12 秒共观察到 132 次核显从 D3 低功耗转入 D0 工作状态。每次唤醒前 35 ms 内都观察到 FvContainer.exe 中 SystemDataCollectorsContainerPlugin_x64.dll 所属线程活动，典型间隔约 11 ms。后台订阅 FrameView 帧流也能复现。<br>After exiting the game, we observed 132 iGPU wake-ups from D3 to D0 across six runs of about 12 seconds each. A thread belonging to `SystemDataCollectorsContainerPlugin_x64.dll` in `FvContainer.exe` was active within 35 ms before every wake-up, typically about 11 ms earlier. A background subscription to the FrameView stream also reproduced the pattern.
- 停用相关性能采集、保留即时回放后，约 0.55 秒一次的规律性唤醒消失。后续用相同 Intel 帧源的记录工具复测，Apex 靶场第 60～330 秒观察到 0 次唤醒，原神进场后 1 次。场景不同，无法据此计算帧率提升幅度。<br>The 0.55-second wake-up pattern disappeared when we stopped the relevant performance monitoring and left Instant Replay on. Later tests with a recorder using the same Intel frame source showed zero wake-ups from seconds 60 to 330 in the Apex firing range and one after entering the game in Genshin Impact. The scenes differed, so we cannot quantify an FPS gain.

这些结果来自一台设备，不能推断所有 ROG、驱动或监控软件都有相同问题。FrameLight 提供另一种查看帧率的方式，不会关闭其他程序的采集。

These observations come from one laptop. Other ROG models, drivers and monitoring tools may behave differently. FrameLight displays frame rates without turning off data collection in other apps.

## 为什么做它 ‧ Why FrameLight?

在一台双显卡笔记本上，我们遇到过性能监控周期性唤醒闲置核显的问题。FrameLight 只向现有 Intel PresentMon 服务订阅前台游戏的帧事件，不查询温度、功耗或 GPU 传感器。它不注入游戏、不绑定全局快捷键，也不改动 NVIDIA 即时回放设置。

On our dual-GPU laptop, performance monitoring repeatedly woke the idle iGPU. FrameLight subscribes only to foreground game frame events from the existing Intel PresentMon service. It skips temperature, power and GPU sensor queries, avoids game injection and global hotkeys, and leaves NVIDIA Instant Replay settings untouched.

- FrameLight 支持原神、Apex Legends、星布谷地及部分 Steam、Epic 和 EA 游戏。每次启动读取一次本机安装信息，新装游戏后可在设置中点「刷新游戏列表」。切换窗口时只在内存中匹配游戏，没有定时扫描任务。独占全屏可能遮挡浮窗。<br>FrameLight recognizes Genshin Impact, Apex Legends, Petit Planet and some Steam, Epic and EA games. It scans once at launch. Use “刷新游戏列表” in Settings to detect new installations. Foreground changes use the in-memory list. Exclusive fullscreen may hide the overlay.
- 可分别设置 FPS（0.1、0.25、0.5、1 秒）与 1% Low（1、2、3、5 秒），默认 1 秒和 5 秒。低帧按最慢 1% 帧间隔的平均值换算。默认需 100 个间隔，短档填满时间窗口后只需至少 3 个间隔。例如 60 FPS 时，1 秒档的低帧由最慢的一帧决定。<br>FrameLight offers separate FPS (0.1, 0.25, 0.5 or 1 s) and 1% Low (1, 2, 3 or 5 s) windows. Defaults are 1 s and 5 s. Low FPS uses the mean of the slowest 1% of intervals. The default requires 100 intervals. Shorter windows can use as few as three intervals once full. At 60 FPS, the one-second low reflects the slowest frame.
- 最近 0.5 秒帧率相比此前 5 秒下降 25% 时变红至少 2 秒。可选 15%、25%、35% 或关闭。<br>Both numbers turn red for at least two seconds if FPS in the latest half second drops by 25% against the preceding five seconds. Choose 15%, 25%, 35% or off.
- 浮窗读取上限 10 Hz，数值、位置和颜色没变就不重绘。实际延迟取决于服务交付。<br>The overlay checks for results at up to 10 Hz and redraws only when values, position or color change. Actual latency depends on service delivery.

## 构建和运行 ‧ Build from source

以下步骤只供自行编译时使用。需要 Windows x64、.NET Framework 4.x 编译器、Zig 0.14.1 和已运行的匹配版 Intel PresentMon 服务。普通 PresentMon CLI 无法直接替代该服务。

To build from source, use Windows x64, the .NET Framework 4.x compiler, Zig 0.14.1 and a running, compatible Intel PresentMon service. The standalone PresentMon CLI cannot replace that service.

1. 从自己的 Intel 软件安装中取得匹配的客户端，放在仓库根目录下的 `ApexCapture\PresentMonAPI2-IGS.dll`。仓库不分发厂商 DLL。<br>Copy the matching client from your Intel installation to `ApexCapture\PresentMonAPI2-IGS.dll` relative to the repository root. The vendor DLL is not bundled.
2. 在仓库根目录运行以下 PowerShell 命令。若 zig 已在 PATH 中，省略 `-Zig` 参数即可。<br>Run these PowerShell commands from the repository root. Omit `-Zig` if Zig is on your PATH.

```powershell
Get-FileHash .\ApexCapture\PresentMonAPI2-IGS.dll -Algorithm SHA256
.\FrameLight\build.ps1 -Zig C:\tools\zig\zig.exe
.\FrameLight\FrameLight.exe
```

客户端使用 `\\.\pipe\pm2_igs`，API 版本 3.3，预期 SHA-256 为 `b63dbb9c6a6ba48bfe06fd0f65d6732b4ac3fe84f016384731f8c94b4a7c418c`。若校验失败，请核对驱动和客户端版本。接口定义见 [reader/presentmon.h](FrameLight/reader/presentmon.h)。

The client uses `\\.\pipe\pm2_igs` and API 3.3. Compare the SHA-256 digest with the value above. If it differs, check your driver and client versions. See [the client interface](FrameLight/reader/presentmon.h).

单击托盘图标打开设置，右键退出。只想随登录启动可在设置中开启。采帧子进程自动启动和退出。独立运行无需 Python 或额外记录器。

Click the tray icon for settings or right-click to exit. Launch at sign-in is optional. The frame reader starts and stops automatically. Standalone mode requires neither Python nor a separate recorder.

## v0.1.0 性能快照 ‧ v0.1.0 performance snapshot

同一台笔记本上用隐藏 D3D11 窗口模拟 165 → 60 → 165 FPS，模拟前台状态，旧版和新版各两轮。托盘和采帧进程合计工作集从 58.3 降至 44.3 MiB，私有工作集从 15.1 降至 7.6 MiB。平均 CPU 从 0.037% 降至 0.014%（16 逻辑处理器整机口径）。这些数字不包含共享 Intel 服务。不同场景的服务占用和首批帧延迟有波动，一轮新版测试未捕获掉帧提醒。实际游戏表现取决于系统配置。

On the same laptop, we simulated 165 → 60 → 165 FPS in a hidden D3D11 window with simulated foreground focus, twice per version. The combined working set of the tray and reader fell from 58.3 to 44.3 MiB, and their private working set fell from 15.1 to 7.6 MiB. Average CPU use fell from 0.037% to 0.014% across 16 logical processors. These figures exclude the shared Intel service. Service load and time to first results varied. The newer build missed a drop alert in one run. In-game results depend on your system.

## 检查设置渲染 ‧ UI and detection checks

构建后运行 `.\FrameLight\tests\check_preferences.ps1` 可检查正常与掉帧两种预览。游戏识别与托盘检查入口分别为 `DetectionTest.cs` 和 `TrayCheck.cs`。

After building, run `.\FrameLight\tests\check_preferences.ps1` to check both preview states. `DetectionTest.cs` and `TrayCheck.cs` cover game recognition and the tray menu.

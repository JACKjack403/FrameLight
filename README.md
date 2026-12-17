# FrameLight ⚡ 掉帧，见红。

**两行数字，盯住每一次卡顿。** 一个为 Windows 游戏设计的轻量帧率浮窗，左上角只显示 FPS 和 1% Low。帧率骤降时，两行橙黄色数字一起变红。切出游戏后，浮窗自动隐藏。

<p align="center"><img src="preview/settings.png" width="420" alt="FrameLight 设置与正常帧率预览"> <img src="preview/drop.png" width="420" alt="帧率骤降变红预览"></p>

## Windows x64 免编译版

[下载 FrameLight v0.1.0 ZIP](https://github.com/JACKjack403/FrameLight/releases/download/v0.1.0/FrameLight-v0.1.0-win-x64.zip) · [版本记录](https://github.com/JACKjack403/FrameLight/releases)

完整解压到可写目录，双击 **Start-FrameLight.exe**。首次运行通过 Windows PowerShell 查询本机 Intel Graphics Software，校验并复制匹配的客户端到解压目录，启动器随后退出。无需 Python、编译器或管理员权限。程序未做代码签名。

**兼容性**　需要 Windows x64、.NET Framework 4.x 和已运行的 Intel Graphics Software 配套 PresentMon 服务。本机验证的 AppUp.IntelArcSoftware 版本为 26.40.2803.0，客户端为 2.5.1.1。其他版本可能无法匹配。请勿从不明网站下载 DLL。以下排查无需安装 FrameLight。

## 华硕 ROG 幻 16 Air GU605CM 独显直连仍周期性掉帧，CPU 降频、功耗骤降怎么办？

ASUS ROG Zephyrus G16 GU605CM · Apex Legends / Genshin Impact periodic stutter · NVIDIA FrameView · Intel iGPU wake-ups

本机使用 BIOS GU605CM.310、Intel Core Ultra 9 285H、Intel Arc 140T 核显和 GeForce RTX 5060 Laptop GPU。接电、独显直连时，Apex 跑动和打靶仍有间歇性卡顿。排查时也用原神做了验证。

### 先试这三步，保留 NVIDIA 即时回放

1. 固定画质、供电模式和场景，例如 Apex 靶场同一路线。观察是否每隔约半秒就卡一下。
2. 在 NVIDIA 覆盖层关闭性能统计显示、停止手动性能日志，保留即时回放。暂时退出其他使用 FrameView SDK 的监控工具。仅隐藏浮窗可能仍有后台采集。
3. 回到相同场景复测。若卡顿改善，逐个恢复监控功能，找出复现条件。无需改 BIOS、禁用核显、关闭整个 NVIDIA 覆盖层或让核显持续运行。

### 本机如何定位到 FvContainer.exe

- 一次 Apex 跑动与打靶记录共 34,921 帧，平均 117.7 FPS，1% Low 44.0 FPS。按 556 ms 周期划分，较慢的一半时间包含 165 个 CPU 功耗低于 25 W 的采样中的 158 个，以及 344 个超过 20 ms 的慢帧中的 267 个。25 W 仅用于分析。这局没有同步记录核显电源状态。
- 退出游戏后，六轮各约 12 秒共观察到 132 次核显从 D3 低功耗转入 D0 工作状态。每次唤醒前 35 ms 内都观察到 FvContainer.exe 中 SystemDataCollectorsContainerPlugin_x64.dll 所属线程活动，典型间隔约 11 ms。后台订阅 FrameView 帧流也能复现。
- 停用相关性能采集、保留即时回放后，约 0.55 秒一次的规律性唤醒消失。后续用相同 Intel 帧源的记录工具复测，Apex 靶场第 60～330 秒观察到 0 次唤醒，原神进场后 1 次。场景不同，无法据此计算帧率提升幅度。

这些结果来自一台设备，不能推断所有 ROG、驱动或监控软件都有相同问题。FrameLight 提供另一种查看帧率的方式，不会关闭其他程序的采集。

## 为什么做它

在一台双显卡笔记本上，我们遇到过性能监控周期性唤醒闲置核显的问题。FrameLight 只向现有 Intel PresentMon 服务订阅前台游戏的帧事件，不查询温度、功耗或 GPU 传感器。它不注入游戏、不绑定全局快捷键，也不改动 NVIDIA 即时回放设置。

- 自动识别原神、Apex Legends 和部分 Steam、Epic、EA 游戏。判断不明确时隐藏。独占全屏可能挡住独立浮窗。
- FPS 统计最近 1 秒。1% Low 取最近 5 秒最慢 1% 帧间隔的平均值再换算成帧率，至少需要 100 个样本。
- 最近 0.5 秒帧率相比此前 5 秒下降 25% 时变红至少 2 秒。可选 15%、25%、35% 或关闭。
- 浮窗读取上限 10 Hz，数值、位置和颜色没变就不重绘。实际延迟取决于服务交付。

## 构建和运行

以下步骤只供自行编译时使用。需要 Windows x64、.NET Framework 4.x 编译器、Zig 0.14.1 和已运行的匹配版 Intel PresentMon 服务。普通 PresentMon CLI 无法直接替代该服务。

1. 从自己的 Intel 软件安装中取得匹配的客户端，放在仓库根目录下的 `ApexCapture\PresentMonAPI2-IGS.dll`。仓库不分发厂商 DLL。
2. 在仓库根目录运行以下 PowerShell 命令。若 zig 已在 PATH 中，省略 `-Zig` 参数即可。

```powershell
Get-FileHash .\ApexCapture\PresentMonAPI2-IGS.dll -Algorithm SHA256
.\FrameLight\build.ps1 -Zig C:\tools\zig\zig.exe
.\FrameLight\FrameLight.exe
```

客户端使用 `\\.\pipe\pm2_igs`，API 版本 3.3，预期 SHA-256 为 `b63dbb9c6a6ba48bfe06fd0f65d6732b4ac3fe84f016384731f8c94b4a7c418c`。若校验失败，请核对驱动和客户端版本。接口定义见 [reader/presentmon.h](FrameLight/reader/presentmon.h)。

单击托盘图标打开设置，右键退出。只想随登录启动可在设置中开启。采帧子进程自动启动和退出。独立运行无需 Python 或额外记录器。

## 性能快照

同一台笔记本上用隐藏 D3D11 窗口模拟 165 → 60 → 165 FPS，模拟前台状态，旧版和新版各两轮。托盘和采帧进程合计工作集从 58.3 降至 44.3 MiB，私有工作集从 15.1 降至 7.6 MiB。平均 CPU 从 0.037% 降至 0.014%（16 逻辑处理器整机口径）。这些数字不包含共享 Intel 服务。不同场景的服务占用和首批帧延迟有波动，一轮新版测试未捕获掉帧提醒。实际游戏表现取决于系统配置。

## 检查设置渲染

构建后运行 ` .\FrameLight\tests\check_preferences.ps1` 可检查正常与掉帧两种预览。游戏识别与托盘检查入口分别为 `DetectionTest.cs` 和 `TrayCheck.cs`。

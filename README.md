# FrameLight ⚡ 掉帧，见红。

**两行数字，盯住每一次卡顿。** 一个为 Windows 游戏设计的轻量帧率浮窗，左上角只显示 FPS 和 1% Low。帧率骤降时，两行橙黄色数字一起变红。切出游戏后，浮窗自动隐藏。

<p align="center"><img src="preview/settings.png" width="420" alt="FrameLight 设置与正常帧率预览"> <img src="preview/drop.png" width="420" alt="帧率骤降变红预览"></p>

## 为什么做它

在一台双显卡笔记本上，我们遇到过性能监控周期性唤醒闲置核显的问题。FrameLight 只向现有 Intel PresentMon 服务订阅前台游戏的帧事件，不查询温度、功耗或 GPU 传感器。它不注入游戏、不绑定全局快捷键，也不改动 NVIDIA 即时回放设置。

- 自动识别原神、Apex Legends 和部分 Steam、Epic、EA 游戏。判断不明确时隐藏。独占全屏可能挡住独立浮窗。
- FPS 统计最近 1 秒。1% Low 取最近 5 秒最慢 1% 帧间隔的平均值再换算成帧率，至少需要 100 个样本。
- 最近 0.5 秒帧率相比此前 5 秒下降 25% 时变红至少 2 秒。可选 15%、25%、35% 或关闭。
- 浮窗读取上限 10 Hz，数值、位置和颜色没变就不重绘。实际延迟取决于服务交付。

## 构建和运行

**目前是针对特定 Intel Graphics Software 环境的源码版。** 需要 Windows x64、.NET Framework 4.x 编译器、Zig 0.14.1 和已运行的匹配版 Intel PresentMon 服务。普通 PresentMon CLI 无法直接替代该服务。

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

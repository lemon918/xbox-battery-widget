# Xbox 手柄电量小窗

[![build](https://github.com/lemon918/xbox-battery-widget/actions/workflows/build.yml/badge.svg)](https://github.com/lemon918/xbox-battery-widget/actions/workflows/build.yml)
[![license](https://img.shields.io/badge/license-MIT-blue)](LICENSE)
[![release](https://img.shields.io/github/v/release/lemon918/xbox-battery-widget)](https://github.com/lemon918/xbox-battery-widget/releases/latest)

一个常驻桌面右上角的 Xbox / DualSense 手柄电量卡片：逐像素半透明、始终置顶、不挡鼠标，插上线或打开手柄就显示电量。

不想自己编译？到 [Releases](https://github.com/lemon918/xbox-battery-widget/releases/latest) 下载 `XboxBatteryWidget.exe`，双击即用。

![亮色主题](docs/preview-light.png) ![暗色主题](docs/preview-dark.png)

下方窗口变深/变亮时，卡片会跟着换色与调节不透明度（左：白色窗口上；右：深色窗口上）：

| ![跟随浅色窗口](docs/preview-adapt-light.png) | ![跟随深色窗口](docs/preview-adapt-dark.png) |
| --- | --- |

不透明度可在右键菜单里用滑杆调（同一张卡片，100% / 60% / 0%，0% 时只剩文字与电量条）：

![透明度对比](docs/preview-opacity.png)

## 功能

- **不挡操作**：默认整块卡片鼠标穿透（`WS_EX_TRANSPARENT` + `WM_NCHITTEST→HTTRANSPARENT`），点击、拖动、右键都会落到下面的窗口；窗口永不激活（`WS_EX_NOACTIVATE`），不会把当前程序切到后台。
- **悬停即拖**：鼠标在卡片上停留约 3 秒（左键按住也算）就临时解除穿透，卡片底部一条蓝色进度条走满后可直接拖动或右键；鼠标离开约 1 秒自动恢复穿透，设置菜单展开期间不会误锁。
- **置顶悬浮**：无边框圆角卡片，逐像素透明，阴影同样可穿透；始终位于其它窗口之上（可关闭）。
- **电量显示**：图标 + 圆角电量条 + 百分比 + 副标题（电池类型 · 有线/无线 · 充电中 · 低电量提示），颜色随电量变化（≥60% 绿、30–59% 黄、12–29% 红、<12% 亮红并显示「低电量」）。
- **DualSense（DS5）支持**：XInput 看不到 PS5 手柄，这里直接枚举 HID 设备读输入报告，解析 DualSense / DualSense Edge 的内置电池（10 档电量 + 放电/充电/满电），显示「内置电池 · 充电中 · 无线」。零驱动、零后台服务，插上 USB 或蓝牙配对上就出现；与 Xbox 手柄同时连接时按 P1/P2 列出。

![DualSense（DS5）电量卡片](docs/preview-ds5.png)
- **多手柄**：同时连接多个手柄时，副标题显示 `P1 1/2`，解锁后单击卡片循环切换。
- **拖动定位**：解锁后按住卡片拖到任意位置，位置写入配置，重启后恢复。
- **右键菜单**：锁定位置（鼠标穿透）、刷新、始终置顶、跟随窗口配色、卡片透明度滑杆（0–100）、未连接时隐藏、开机自动启动、重置到右上角、关于、退出。菜单和「关于」对话框始终显示在卡片之上——菜单展开期间卡片不再抢回最上层，关闭后才恢复置顶。
- **托盘图标**：通知区域图标右键同样的菜单（图标可能被 Windows 收进 `^` 溢出区，拖到任务栏上即可常驻）。
- **跟随窗口配色**：每 1.2 秒采样卡片四周的桌面像素，按下方窗口的亮度自动切换亮/暗表面、微调不透明度（0.885–0.95）并把背景色调混进卡片，压在深色窗口上就变深色半透明，压在浅色窗口上就变浅色；可在右键菜单里用「跟随窗口配色」关闭，关闭后回落到系统主题。
- **开机自启**：写入 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`，可在菜单里开关。

## 安装

```powershell
# 在仓库目录执行（会自动编译 + 复制 + 注册开机自启 + 启动）
powershell -ExecutionPolicy Bypass -File .\install.ps1

# 只安装、不设开机自启
powershell -ExecutionPolicy Bypass -File .\install.ps1 -NoAutostart
```

安装位置：`%LOCALAPPDATA%\XboxBatteryWidget\XboxBatteryWidget.exe`，并在桌面创建「Xbox 手柄电量 - 调整位置」快捷方式（等价于 `XboxBatteryWidget.exe --unlock`，用于临时解锁拖动/设置）。

## 卸载

```powershell
powershell -ExecutionPolicy Bypass -File .\uninstall.ps1
```

会结束进程、删除安装目录、开机自启项和桌面快捷方式；配置文件保存在 `%APPDATA%\XboxBatteryWidget\`，如需彻底清干净可手动删除该目录。

## 使用

卡片默认是「锁定 + 鼠标穿透」状态：**它不会拦截任何点击**，下面的窗口照常操作。需要移动或改设置时，用下面任意一种方式解锁：

1. **把鼠标停在卡片上约 3 秒**（底部蓝色进度条走满即解锁，出现蓝色虚线框，可直接拖动 / 右键）；
2. 双击桌面上的 **「Xbox 手柄电量 - 调整位置」** 快捷方式（或在安装目录执行 `XboxBatteryWidget.exe --unlock`），解锁 30 秒；
3. 右键托盘图标 →「锁定位置（鼠标穿透）」也可以切换。

解锁后鼠标离开卡片约 1 秒会自动回到穿透；用快捷方式 `--unlock` 解锁的则 30 秒后自动恢复（也可在菜单里点「锁定位置（鼠标穿透）」立即锁定，自动锁定时若设置菜单还开着会一并收起）。

| 操作 | 效果 |
| --- | --- |
| 鼠标停在卡片上约 3 秒 | 临时解锁（底部蓝条走满），可直接拖动/右键 |
| 鼠标离开卡片约 1 秒 | 自动恢复鼠标穿透 |
| 解锁后按住拖动 | 移动位置并记住 |
| 解锁后左键单击卡片 | 多手柄时切换到下一个手柄 |
| 解锁后右键卡片 / 右键托盘图标 | 打开设置菜单 |
| 拖动「卡片透明度」滑杆 | 0 = 全透明（只剩文字与电量条），100 = 不透明 |
| 双击桌面「调整位置」快捷方式 | 解锁 30 秒 |

## 配置文件

`%APPDATA%\XboxBatteryWidget\settings.ini`（首次运行自动生成）：

```ini
marginRight=12       ; 卡片右边距（96 DPI 逻辑像素）
marginTop=8          ; 卡片上边距
topmost=1            ; 是否始终置顶
hideWhenDisconnected=0  ; 未连接手柄时自动隐藏
clickThrough=1       ; 鼠标穿透（默认开启；临时解锁不会写回这个值）
autoAdapt=1          ; 卡片配色/透明度跟随下方窗口（0 = 只跟系统主题）
opacity=100          ; 卡片不透明度 0–100（0 = 全透明只剩内容，100 = 不透明）
```

删除该文件即可恢复默认设置。

## 命令行参数（调试用）

| 参数 | 说明 |
| --- | --- |
| `--log` | 把运行日志写到 `%TEMP%\XboxBatteryWidget.log` |
| `--unlock` | 解锁 30 秒以便拖动/设置；如果已有实例在运行，会通知它解锁后自行退出 |
| `--open-menu` | 启动后在右上角卡片处直接弹出设置菜单 |
| `--no-adapt` | 关闭「跟随窗口配色」，只用系统主题 |
| `--opacity N` | 临时把卡片不透明度设为 N%（0–100），不写入配置 |
| `--demo T:L[:I]` | 用假数据渲染一张卡片，`T` 电池类型(1 有线/2 碱性/3 充电)、`L` 电量(0-255)、`I` 手柄序号；可重复传入模拟多手柄 |
| `--demo-off` | 强制显示未连接状态 |
| `--demo-ds5 [N]` | 用假数据渲染一张 DualSense 卡片，N 为电量（默认 72，且显示充电中） |
| `--hid-selftest` | 用合成报告跑一遍 DS5 解析器自检，结果写到 `%TEMP%\XboxBatteryWidget.hid.txt` |
| `--hid-probe` | 枚举 Sony HID 手柄并抓 3 秒报告，打印十六进制与解析结果（排查真机用） |
| `--hid-offsets a,b` | 临时覆盖 DS5 电池字节偏移（USB,蓝牙），默认 53,54 |
| `--theme dark\|light` | 强制深/浅色主题 |
| `--dpi 96\|144\|192` | 覆盖 DPI 缩放（检查布局用） |
| `--dump <png>` | 渲染一张卡片位图到文件后退出 |
| `--reset-position` | 位置重置到右上角默认值 |
| `--no-tray` | 不创建托盘图标 |
| `--startup` | 开机自启时使用（静默启动） |

## 从源码构建

只依赖系统自带的 .NET Framework 4.x 的 `csc.exe`，无需 Visual Studio：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1   # 产物：dist\XboxBatteryWidget.exe
powershell -ExecutionPolicy Bypass -File .\make-icon.ps1
```

## 实现要点

- **分层窗口**：`WS_EX_LAYERED` + `WS_EX_TOOLWINDOW`，`UpdateLayeredWindow` 推送预乘 Alpha 的 32bpp 位图，整卡逐像素透明。
- **不挡鼠标**：`WS_EX_TRANSPARENT` + `WS_EX_NOACTIVATE`，`WM_NCHITTEST` 直接返回 `HTTRANSPARENT`；`WM_MOUSEACTIVATE` 返回 `MA_NOACTIVATE`。
- **可临时交互**：解锁时清掉 `WS_EX_TRANSPARENT` 并画蓝色虚线框；用快捷方式解锁 30 秒后自动恢复，`--unlock` 若发现已有实例，会写 `%TEMP%\XboxBatteryWidget.unlock` 标志文件，由运行中的实例轮询拾取。
- **悬停解锁**：120 ms 的 `hoverTimer` 每拍读 `Cursor.Position`，落在卡片矩形内累计满 3000 ms 就解锁（按几何命中判断，所以「按住左键」和「悬停」都能触发——穿透状态下窗口根本收不到鼠标消息）；解锁后鼠标离开满 1000 ms 且没在拖动就锁回。悬停解锁不启用 30 秒计时，两种解锁互不干扰；菜单展开时暂停计数，并用 `GetAsyncKeyState` 检测菜单外的按下沿来关菜单（`WS_EX_NOACTIVATE` 窗口收不到常规失焦消息）。
- **电量来源（Xbox）**：动态加载 `xinput1_4.dll`（回退 `1_3`、`9_1_0`），`XInputGetBatteryInformation` 每 1.2 秒轮询 4 个槽位；`BatteryLevel` 映射为 5/25/62/100%，有线时视为 100%。
- **电量来源（DualSense）**：`SetupDiGetClassDevs` 按 HID 类枚举设备，`HidD_GetAttributes` 过滤 `VID_054C` + `PID_0CE6/0DF2`，再要求 `UsagePage=1 / Usage=5`（Game Pad）；每个设备一个后台线程阻塞 `ReadFile` 读输入报告，USB 报告 `0x01` 的电池字节在 offset 53、蓝牙 `0x31` 在 offset 54（低 4 位 0–10 档电量，高 4 位 0 放电/1 充电/2 满电）。停止时用 `CancelIoEx` 打断阻塞读。没有设备时这套逻辑空转，开销可忽略。
- **跟随窗口配色**：`BitBlt` 抓窗口矩形外扩 12px 的一圈屏幕像素（跳过自身矩形，避免采到自己），算平均色与相对亮度 `luma`；`luma<0.42` 用深色表面、`>0.62` 用浅色表面、中间沿用系统主题；不透明度 `0.885 + 0.065·(1-|2·luma-1|)`（背景越花越实），并把平均色按 6%（浅）/10%（深）混进卡片底色；平均色量化到 8 级，避免视频背景导致每秒重绘。
- **DPI**：Per-Monitor V2 感知，按 `GetDpiForWindow` 换算所有尺寸与边距。
- **单实例**：命名互斥体；重复启动会把 `--unlock` / `--open-menu` / `--reset-position` 转发给已有实例后退出。

## 常见问题

- **想拖动或改设置**：把鼠标停在卡片上约 3 秒，出现蓝色虚线框即可拖动/右键；或双击桌面「Xbox 手柄电量 - 调整位置」快捷方式解锁 30 秒。
- **卡片挡到东西**：默认就是鼠标穿透的，只有解锁的那几秒会接收点击；也可以右键菜单里「未连接时隐藏」。
- **不想跟随下方窗口变色**：右键菜单取消勾选「跟随窗口配色」，或配置里 `autoAdapt=0`。
- **找不到托盘图标**：Windows 11 默认把新图标收进 `^` 溢出区，点开溢出区把图标拖到任务栏即可常驻。
- **手柄显示「未连接」**：确认手柄已开机并连上（有线/无线均可）；XInput 只识别 Xbox 布局手柄，第三方手柄需工作在 XInput 模式。
- **DS5 显示不出来**：跑 `XboxBatteryWidget.exe --hid-probe`，会在 `%TEMP%\XboxBatteryWidget.hid.txt` 里列出识别到的 Sony HID 设备与报告十六进制；若电量明显不准，可用 `--hid-offsets 53,54` 试不同的电池字节偏移（不同固件/连接方式略有差异）。

## 持续集成

`.github/workflows/build.yml`：每次 push 到 `main` 或发 PR 时，在 `windows-latest` 上用 .NET Framework 的 `csc.exe` 编译（不需要 .NET SDK），产物 `XboxBatteryWidget.exe` 作为 artifact 上传；推送 `v*` 标签时，还会自动创建 GitHub Release 并附上 exe。

## 许可证

[MIT](LICENSE) © 2026 lemon918

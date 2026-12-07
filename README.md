# 定时关机 · ShutdownTimer

一个轻量、免安装的 Windows 倒计时关机工具。设置时间，安心完成手头的事。

[![Windows build](https://github.com/w0201a/ShutdownTimer/actions/workflows/build.yml/badge.svg)](https://github.com/w0201a/ShutdownTimer/actions/workflows/build.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
[![Platform](https://img.shields.io/badge/Windows-10%20%2F%2011-blue.svg)](https://github.com/w0201a/ShutdownTimer/releases)

**[下载最新版本](https://github.com/w0201a/ShutdownTimer/releases/latest)** · [详细使用说明](docs/使用说明.md) · [构建与验证](docs/开发与验证.md) · [更新记录](CHANGELOG.md)

## 界面预览

| 浅色 | 深色 |
| --- | --- |
| ![浅色界面](docs/screenshots/light.png) | ![深色界面](docs/screenshots/dark.png) |

预览由实际 WPF 界面在模拟模式下渲染；正式运行自动跟随 Windows 应用主题。

## 功能

- **倒计时关机**：支持 1 分钟至 99 小时 59 分钟，默认 30 分钟；提供 15、30、60、120 分钟快捷选项。
- **明确确认**：打开软件不会自动计时，点击开始后还需确认。
- **提前 60 秒提醒**：显示提醒窗口，可取消或从当前时刻延后 10 分钟。
- **托盘运行**：点击关闭或最小化按钮收起窗口，计时继续；双击托盘图标恢复。
- **跟随系统主题**：浅色、深色，以及系统高对比度配色。
- **恢复保护**：睡眠恢复后若已不足 60 秒，重新留足 60 秒提醒；不主动唤醒电脑。
- **单实例**：重复打开会恢复已有窗口；退出、注销或重启后不恢复旧任务。
- **本地运行**：无网络请求、广告、遥测、后台服务或开机自启动。

采用 C# + WPF / .NET Framework 4.8，无第三方运行库、NuGet 包或浏览器内核。v1.0.0 的 EXE 为 **84,480 字节（82.5 KiB）**；系统框架不计入文件大小。

## 下载与使用

1. 在 [Releases](https://github.com/w0201a/ShutdownTimer/releases/latest) 下载 `ShutdownTimer.exe`，将它重命名为 `定时关机.exe`；也可以下载便携 ZIP，解压后已是中文文件名。
2. 双击 `定时关机.exe`，输入小时、分钟，或选择快捷时间。
3. 点击 **开始倒计时**，确认预计关机时间。
4. 需要取消时，点击窗口中的 **取消关机**，或右键托盘图标选择 **取消关机**。
5. 彻底退出请使用托盘菜单中的 **退出**；存在任务时会询问是否取消任务并退出。

**运行环境：** Windows 10 / 11 桌面环境，安装 .NET Framework 4.8 或更新兼容版本。无需管理员权限启动；是否能关机由系统策略决定。当前已在 Windows 10 x64 本机构建，其他系统见[验证记录](docs/开发与验证.md)。

### 先体验模拟模式

在软件所在目录打开 PowerShell（独立 EXE 未重命名时，将命令中的文件名换成 `ShutdownTimer.exe`）：

```powershell
.\定时关机.exe --dry-run
```

模拟模式保留倒计时和提醒，但到点只显示模拟结果，不调用系统关机。`--help` 显示帮助。

程序只允许一个实例。想切换正常模式与模拟模式，请先通过托盘菜单完全退出当前实例；再次运行不会改变已有实例的模式。

### 关机行为

最后 60 秒由软件自行计时。到点只调用 `shutdown.exe /s /t 0`，不传入 `/f`，不强制结束应用；未保存内容的处理仍由 Windows 和各应用决定，**请在开始前保存工作**。请求提交后不能通过本软件撤回；请求失败会显示原因，不自动重试。

电脑睡眠期间不会被唤醒；软件退出或被结束后，未提交的任务随之失效。它不会创建 Windows 任务计划或预先挂起系统关机任务。

## 从源码构建

无需 Visual Studio、.NET SDK 或下载 NuGet 包。需要 Windows 和 .NET Framework 4.8 自带的 C# 编译器。

```powershell
git clone https://github.com/w0201a/ShutdownTimer.git
cd ShutdownTimer
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

输出：`dist\定时关机.exe`。上面的执行策略参数只作用于本次 PowerShell 进程。

构建并运行已隔离关机调用的测试、生成界面预览：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Test
```

生成便携发布包和 SHA-256 校验文件：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\package.ps1
```

## 验证情况

v1.0.0 本地完成 **57 项核心测试、68 项界面检查**。测试涵盖输入、确认、取消、延后、重复请求、时间变化、恢复保护、失败处理，并渲染了浅／深色 100%、150%、200% 比例界面。

实际启动与单实例恢复已观察到；系统主题变化、高对比度、跨显示器 DPI、真实睡眠／恢复及完整托盘交互仍需进一步实机验证。渲染比例检查不等同于实机切换 DPI。**尚未执行真实关机测试。** 完整说明见[开发与验证](docs/开发与验证.md)。

GitHub Actions 在 Windows runner 上构建、测试并保存便携包与测试记录，不执行真实关机。

## 项目结构

```text
src/             计时状态机、窗口、主题、单实例与关机服务
assets/          XAML、内嵌图标和 Windows 应用清单
tests/           无第三方依赖的核心及界面测试
docs/            使用说明、开发说明与界面预览
build.ps1        使用系统 C# 编译器构建
package.ps1      打包与生成 SHA-256 校验文件
```

## 反馈与贡献

欢迎通过 [Issues](https://github.com/w0201a/ShutdownTimer/issues) 报告问题或提出建议，提交代码前请阅读 [CONTRIBUTING.md](CONTRIBUTING.md)。请附系统版本、显示缩放和复现步骤，并遮盖截图中的个人信息。

## 开源许可

采用 [MIT License](LICENSE)，允许使用、修改和商业分发；再分发时请保留版权与许可声明。项目图标和界面资源随源码使用同一许可。

---

**English:** A small, portable Windows shutdown countdown built with C# / WPF and .NET Framework 4.8. Includes a 60-second warning, cancel/snooze, system tray, automatic light/dark themes, and a safe `--dry-run` mode. No network access, ads, third-party runtime packages, or background service. Download binaries from [Releases](https://github.com/w0201a/ShutdownTimer/releases/latest). Licensed under MIT.

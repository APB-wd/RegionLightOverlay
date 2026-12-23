# Region Light

一个 Windows 桌面小工具：给**全屏、屏幕上的某一块区域、或指定的软件窗口**单独调节亮度，既能真正压暗，也能真正提亮（不是盖一层白色蒙层）。

适用于夜间看视频、长时间阅读、给不同软件配不同亮度等场景。

## 功能

- **全屏亮度**：0–200% 无级调节，整个虚拟屏幕（含多显示器）一起生效。
- **区域亮度**：框选屏幕任意一块矩形区域单独调节，拖动鼠标即可框选，右键或 Esc 取消。
- **窗口亮度**：按软件窗口调节，窗口移动、缩放时覆盖层实时跟随；软件没开或标题变了会自动重连。
- **真正提亮**：全屏提亮使用显卡 gamma 曲线，区域/窗口提亮使用 Magnification API 的颜色增益矩阵，不是半透明白色遮罩。
- **托盘常驻**：关闭面板只是收进托盘，覆盖层继续生效；左键点托盘图标即可重新打开。
- **单实例**：重复启动不会出现两份覆盖层，而是把已有面板叫到前面。
- **配置持久化**：目标、亮度、面板置顶等设置保存在本地，重启后自动恢复；换分辨率后区域按比例还原。
- **低干扰**：调暗层与提亮层都不拦截鼠标；收进托盘后不再占用任务栏。

## 系统要求

- Windows 10 / 11（x64）
- 使用 Release 包无需安装任何运行时（包内已自带 .NET 8）；从源码构建需要 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

## 下载使用

1. 到 [Releases](../../releases) 下载最新的 `RegionLightOverlay-*-win-x64.zip`。
2. 解压到任意目录，双击 `RegionLightOverlay.exe`。
3. 面板出现后：
   - 点「+ 全屏」加一个整屏目标；
   - 点「+ 框选区域」后在屏幕上拖出矩形；
   - 点「+ 软件窗口」从列表里挑一个窗口。
4. 拖动每个目标下方的滑杆：`0%` 全黑、`100%` 原色、`200%` 最亮。
5. 点 ✕ 收进托盘；托盘右键菜单可退出。

## 从源码构建

```powershell
# 构建
dotnet build RegionLightOverlay.csproj -c Release

# 运行
.\bin\Release\net8.0-windows\RegionLightOverlay.exe

# 单元测试
dotnet test tests\RegionLightOverlay.Tests\RegionLightOverlay.Tests.csproj -c Release
```

产物为框架依赖版本（约 170KB），需要系统已安装 .NET 8 Desktop Runtime。

## 实现说明

| 能力 | 做法 |
| --- | --- |
| 调暗 | 置顶、分层、鼠标穿透的原生窗口，用 `SetLayeredWindowAttributes` 调整黑色透明度 |
| 全屏提亮 | `SetDeviceGammaRamp` 按增益缩放显示器的 gamma 曲线，不创建任何覆盖层，对视频和任务栏零干扰 |
| 区域 / 窗口提亮 | `Magnification` API 的 1:1 放大子窗口 + 颜色增益矩阵（`MagSetColorEffect`），分层宿主保证点击穿透 |
| 窗口跟随 | `SetWinEventHook` 监听目标进程的 `LOCATIONCHANGE` / `DESTROY`，16ms 合并一帧；500ms 定时器兜底 |
| 框选遮罩 | `UpdateLayeredWindow` + 32bpp DIB，按整像素填充，位图在两次框选间复用 |

配置文件位于 `%APPDATA%\RegionLightOverlay\targets.json`；异常退出留下的显示曲线备份在 `gamma-backup.json` 中，下次启动会自动还原。

## 已知限制

- **独占全屏游戏**（DirectX exclusive fullscreen）可能不受影响。
- **HDR / DRM 内容**：全屏提亮依赖 gamma 曲线，部分驱动或 HDR 场景下会被忽略，此时程序会自动退回放大镜方案。
- **系统夜间模式**会周期性改写显示曲线，可能把提亮顶掉；程序检测到后会重新应用并在面板底部提示。
- 区域提亮基于屏幕采样，**叠在目标区域上方的其他窗口也会被一起提亮**。
- 混合 DPI 的多显示器环境没有做充分验证。

## 目录结构

```
RegionLightOverlay.csproj   主工程
App.xaml(.cs)               应用入口、单实例、异常兜底
MainWindow.xaml(.cs)        面板界面与目标管理
Models/                     目标模型、配置读写与校验
Native/                     Win32 / GDI / DWM / Magnification 封装
Overlay/                    调暗层、提亮层、gamma 曲线、覆盖层调度
Selection/                  区域框选、窗口选择器
Services/                   托盘图标、窗口枚举、错误日志
Assets/tray.ico             托盘与程序图标
tests/                      单元测试（xUnit）
```

## 许可证

[MIT](LICENSE)

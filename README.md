# DeepCoolLite — 九州风神 LM 系列水冷屏轻量化监控客户端

> 面向开发者与 AI 编程工具的说明文档。用于替代高内存占用的官方 DeepCool 套件（原版约 ~717 MB），本程序为纯原生 `.NET Framework 4.8` WPF 实现，常驻内存仅约 **~20 MB**、CPU 占用 ~0.1%。

---

## 1. 核心特性

- **1:1 复刻原版三分区 UI**：采用九州风神原版网格背景与 `JZFSSans` 字体（左侧大字主区 + 五段状态条 + 右上/右下副区），每个分区可自由切换 `CPU 温度 / CPU 功耗 / CPU 占用 / GPU 功耗 / GPU 温度 / GPU 占用 / 内存占用`。
- **屏幕控制**：支持实时 **亮度滑块（0% 息屏 ～ 100%）**、刷新周期（500 / 1000 / 2000 ms）、画面旋转（0° / 180°）。
- **Windows 11 Fluent 交互**：深色 Mica 云母材质、九州风神透明 Logo；关闭窗口自动退到系统托盘并整理内存（`EmptyWorkingSet`）；**托盘左键单击**直接唤出主界面，**右键**支持暂停/恢复推送与退出。
- **开机自启与静默启动**：通过 Windows 计划任务（`HighestAvailable`）注册免 UAC 弹窗开机自启，支持 `--silent` 静默启动与单实例唤醒。

---

## 2. 硬件与底层协议摘要

| 模块 | 目标硬件 / 来源 | 通信协议与实现 |
| :--- | :--- | :--- |
| **水冷监控屏** | DeepCool LM-Series<br>(`VID 0x3633`, `PID 0x0026`) | Windows 原生 **WinUSB** (`{13EB360B-BC1E-46CB-AC8B-EF3DA47B4062}`)，Bulk OUT `0x01` / IN `0x81`；13 字节帧头 `aa 08 00 00 01 00 58 02 00 2c 01 bc 11`（含 CRC16-XMODEM）→ 读取 7 字节 ACK → 发送 153,600 字节 `320×240` RGB565 LE 图像帧，含断线自动重连 |
| **CPU 传感器** | Intel CPU（MSR / RAPL） | 官方签名驱动 **PawnIO** + `Modules\IntelMSR.bin`（`ioctl_read_msr` 读取 `0x1A2` TjMax、`0x1B1` 封装温度、`0x606`/`0x611` RAPL 封装功耗） |
| **GPU 传感器** | NVIDIA 显卡 | 系统显卡驱动自带 **`nvml.dll`**（读取温度、实时功耗、核心占用率） |
| **系统指标** | CPU / 内存占用 | Win32 `GetSystemTimes` + `GlobalMemoryStatusEx` |

---

## 3. 源码结构

| 文件 / 目录 | 职责说明 |
| :--- | :--- |
| `App.cs` | WPF 主窗口（Win11 Mica 外观）、实时缩略预览、设置弹窗、系统托盘交互、单实例命名事件唤醒、主推送循环 |
| `DeepCoolUsb.cs` | SetupAPI 设备枚举、WinUSB 句柄初始化、RGB565 LE 转换、帧头/ACK 握手与超时重连 |
| `ScreenRenderer.cs` | 320×240 GDI+ 像素级渲染（加载 `Assets\` 原版背景/图标/字体）与亮度缩放 |
| `Sensors.cs` | PawnIO `IntelMSR.bin` 封装、NVML P/Invoke 封装与 CPU/内存采样 |
| `SettingsStore.cs` | `settings.ini` 读写与 `schtasks.exe` 计划任务开机自启管理 |
| `app.manifest` | UAC `requireAdministrator` 清单（访问 `\\.\PawnIO` 读取 MSR 需要管理员权限）与 DPI 感知声明 |
| `Assets\` | 屏幕背景图、CPU/GPU/RAM 图标、`JZFSSans` 字体、应用图标 `app.ico` / `logo.png` |
| `Modules\IntelMSR.bin` | 官方签名 PawnIO Intel MSR 模块（**严禁修改字节**） |
| `settings.ini` | 本地配置（分区指标、刷新率、旋转、亮度、静默启动） |

---

## 4. 编译方法（无需安装 .NET SDK）

使用 Windows 系统自带的 `.NET Framework 4.8` 编译器 **`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`**（**仅支持 C# 5 语法**，请勿使用 `$""` 字符串插值、`?.` 空传播、表达式体成员等 C# 6+ 语法）：

```powershell
Set-Location 'd:\Development\Antigravity_Workspace\RGB\DeepCoolLite'

if (Test-Path 'DeepCoolLite.exe') {
    try {
        $fs = [System.IO.File]::Open('DeepCoolLite.exe', 'Open', 'Write', 'None')
        $fs.Close()
    } catch {
        $bak = 'DeepCoolLite.old_' + (Get-Date -Format 'HHmmss') + '.exe'
        Rename-Item 'DeepCoolLite.exe' $bak -Force
    }
}

$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$wpf = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF'

& $csc /nologo /platform:x64 /target:winexe /optimize+ `
  /win32manifest:app.manifest /win32icon:Assets\app.ico `
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Xaml.dll `
  /r:"$wpf\WindowsBase.dll" /r:"$wpf\PresentationCore.dll" /r:"$wpf\PresentationFramework.dll" `
  /out:DeepCoolLite.exe `
  App.cs Sensors.cs DeepCoolUsb.cs ScreenRenderer.cs SettingsStore.cs
```

---

## 5. 部署与注意事项

1. **避免与官方软件冲突**：运行前请退出九州风神官方软件，否则 WinUSB 句柄会被独占导致打开失败（`Win32 Error 5`）。
2. **PawnIO 依赖**：目标电脑需安装一次官方签名 **PawnIO** 驱动（若不安装，仅 CPU 温度/功耗不可用，GPU 传感器与 CPU/内存占用率仍可正常工作）。
3. **精简便携拷贝**：仅需 `DeepCoolLite.exe`、`Modules\IntelMSR.bin`、`Assets\`（及可选 `settings.ini`），整包约 550 KB，拷贝到任意目录即可直接运行。

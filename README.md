# 电脑幕布 · Screen Curtain

给 Windows 屏幕盖一层**可调颜色、可调透明度**的幕布：演示前挡屏、午休、临时走开时遮住屏幕内容，同时**不影响正常操作电脑**（默认鼠标穿透、不抢焦点）。

单文件 WinForms 程序，约 50KB，免安装，基于系统自带的 .NET Framework 4.x，不需要 SDK/运行时下载。

![设置面板](效果预览-设置面板.png)

## 功能

- **幕布颜色**：8 个预设色块 + 任意自定义颜色
- **透明度**：0（完全不透）～ 95（几乎看不见），拖动实时生效
- **按屏显示**：全部显示器，或只盖某一台；插拔/关闭显示器后列表自动刷新，面板自动回到可见屏幕
- **时钟**：可开关时分秒，位置支持 **九宫格 + 预览图点击** 两种方式，九个方位任选
- **不影响操作**：幕布窗口 `WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE`，鼠标点击穿透到下层窗口，不抢焦点、不进 Alt+Tab
- **托盘常驻**：点窗口关闭按钮不退出，收进任务栏通知区域；托盘图标单击/双击可唤回
- **开机自启**：面板勾选即写入当前用户启动项，登录后静默待在托盘
- **设置持久化**：`%APPDATA%\电脑幕布\settings.ini`

## 快捷键

| 快捷键 | 作用 |
| --- | --- |
| `Ctrl + Alt + B` | 显示 / 隐藏幕布 |
| `Ctrl + Alt + P` | 打开设置面板（面板收进托盘时用它叫回来） |
| `Ctrl + Alt + Q` | 退出程序 |

## 用法

双击 `电脑幕布.exe` 打开设置面板 → 选颜色、拖透明度、选屏幕 → 点「显示幕布」。

关掉面板（×）不会退出，程序待在托盘继续挡屏；要真正退出用面板「退出」、托盘菜单「退出」或 `Ctrl+Alt+Q`。

更细的说明见 [使用说明.md](使用说明.md)。

## 截图

| 幕布效果 | 设置面板 |
| --- | --- |
| ![幕布](效果预览-幕布.png) | ![面板](效果预览-设置面板.png) |

## 构建

无需 Visual Studio，系统自带的 csc 即可：

```powershell
& "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:winexe /optimize+ `
  /win32icon:"curtain.ico" /out:"电脑幕布.exe" `
  /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll ScreenCurtain.cs
```

源码是 UTF-8 无 BOM，必须带 `/codepage:65001`，否则中文会乱码。

## 文件

| 文件 | 说明 |
| --- | --- |
| `电脑幕布.exe` | 编译好的程序（Windows 10/11，.NET Framework 4.x） |
| `ScreenCurtain.cs` | 全部源码，单个 C# 文件 |
| `curtain.ico` | 图标 |
| `make-icon.ps1` | 生成图标的脚本 |
| `使用说明.md` | 详细使用说明 |
| `效果预览-*.png` | 截图 |

## 说明

- 仅支持 Windows（WinForms + Win32 分层窗口），未做代码签名，首次运行 SmartScreen 可能提示未知发布者。
- 幕布是置顶无边框窗口，覆盖所选屏幕整块区域（含任务栏），因此会挡住任务栏；用 `Ctrl+Alt+B` 随时撤掉。

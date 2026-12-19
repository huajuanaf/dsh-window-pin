# dsh-window-pin（窗口置顶插件）

把任意 Windows 窗口钉在最上层，像微信图片的「置顶」一样，随时点一下开关、随时取消。

这是一个 **DeepSeek Harness (DSH) 插件**：在 DSH 左侧「插件」页里多一项可启用 / 停用的「窗口置顶」。插件启用时，自带的后台助手会自动启动；关闭插件时助手退出，并把它置顶过的窗口全部恢复原状。**不需要额外手动打开任何小程序。**

> 适用：DSH Desktop 0.2.2-rc.3（Windows）。非 Windows 环境下插件不会启动助手。

## 功能

- `Ctrl+Alt+T`：把当前（最后使用过的）窗口置顶 / 取消置顶。
- `Ctrl+Alt+P`：屏幕变暗、鼠标变成十字准星；左键点任意窗口置顶 / 取消，右键或 `Esc` 取消。
- 右下角托盘图标：双击打开完整窗口，可看已置顶列表、取消所选 / 全部取消。
- 快捷方式是全局热键，只在本机生效；不联网、不读窗口内容、不写注册表。

## 安装

在 DSH 的「插件」页选择「添加插件」，指向本目录即可（安装后自动启用）。也可以使用 DSH 的 `plugin_manager`（agent 工具）对本地目录执行安装。

安装后可在「插件」页随时打开 / 关闭这一项：

- 打开：后台助手（`%LOCALAPPDATA%\DSHWindowPin\WindowPinHelper.exe --background`）自动启动。
- 关闭：助手优雅退出，它置顶过的窗口恢复成普通窗口。

## 离开 DSH 单独使用

同一个 `WindowPinHelper.exe` 也可以直接双击运行，作为独立的托盘工具使用（会显示完整工具窗口）。此时不需要 DSH。两种方式共用单实例与全局热键，**不要同时运行**；若插件启用时后台助手已经在跑，新启动的实例会静默让位。

## 注意

- 以管理员身份运行的目标窗口，需要以管理员身份运行 DSH，否则 Windows 会阻止置顶。
- 如果 `Ctrl+Alt+T` 或 `Ctrl+Alt+P` 已被其他软件占用，该热键不会生效；可以用托盘图标打开工具窗口手动操作。
- 插件只支持 Windows（单文件 WinForms 助手）。

## 目录说明

| 文件 | 作用 |
|---|---|
| `package.json` / `cordis.patch.yml` | DSH bundle 清单与插件行 |
| `index.js` | Host 插件：启用时把助手复制到 `%LOCALAPPDATA%\DSHWindowPin` 并启动；停用时发送 `--shutdown` 并等待退出 |
| `WindowPinHelper.exe` | 预编译的 Windows 助手（.NET Framework 4 WinForms，系统自带运行库） |
| `helper/PinTool.cs` | 助手源码（可自行修改 / 重编译） |
| `locale/` | 插件页显示的中英文标题与说明 |
| `icon.svg` | 插件图标 |
| `README.md` / `LICENSE` | 说明与 MIT 许可证 |

## 重新编译助手（可选）

源码是 C# 5 / .NET Framework 风格，Windows 自带 `csc.exe` 即可编译，无需安装 Visual Studio：

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" `
  /nologo /codepage:65001 /target:winexe /optimize+ `
  /out:WindowPinHelper.exe `
  /r:System.Windows.Forms.dll /r:System.Drawing.dll `
  helper\PinTool.cs
```

命令行参数：

- 无参数：以完整工具窗口启动（独立使用）。
- `--background [--parent <pid>]`：不显示主窗口，只驻留托盘与热键；`--parent` 指定的进程退出时自动退出。
- `--shutdown`：通知正在运行的后台助手退出（退出前会先取消它置顶的窗口）。

## License

MIT — 见 [LICENSE](LICENSE)。

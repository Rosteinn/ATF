# ATF 安装包构建

本目录包含 ATF 的 Windows x64 安装脚本，按 [GPL-3.0-only](../../LICENSE) 发布。需要安装程序的用户可在 GitHub Releases 下载 `ATF-v1.0-Setup-x64.exe`。

## 构建

1. 使用 Windows、PowerShell 7 和 [NSIS 3.13](https://nsis.sourceforge.io/Download)。便携版解压后，选用其中的 `Bin\makensis.exe`。保留官方完整目录及 COPYING，安装脚本会随安装器分发其声明。
2. 安装 .NET 10 SDK，在源码根目录打开 PowerShell 7。替换下方的编译器路径。每次构建请选用全新输出目录。

```powershell
.\tools\publish.ps1 -Output .\artifacts\win-release
.\tools\installer\Build-Installer.ps1 -MakeNsis 'C:\Tools\nsis-3.13\Bin\makensis.exe'
```

如果 NSIS 已加入 PATH，可省略 `-MakeNsis` 参数。安装脚本默认读取 `artifacts\win-release` 的免安装包和校验清单，在 `artifacts\installer-随机编号` 中生成安装器、`setup.sha256` 和临时工作副本 `stage`。不要上传 `stage`。使用 `-Source`、`-Release`、`-Output` 可分别指定源码根目录、运行包目录和全新输出目录。

脚本会先验证 SHA-256、项目版本、运行包文件名和发布清单，将包括 LICENSE 在内的所有非 EXE 文件与源码逐一比对，再打包。制作新版本时应先按主项目说明构建并校验免安装 ZIP。源代码目录需含 `Directory.Build.props`、`tools\release-files.txt`、桌面图标、界面与声明文件。不要从使用过的运行目录打包。

此次取用的 NSIS 3.13 便携 ZIP 的 SHA-256 为 `ba63dffc4410ee89193e1cb5a41989991bd77c61068da17e3156d136b7b0b3d8`。脚本本身不联网、不安装程序、不调用签名证书，也不推送 GitHub。重新编译时安装器中的时间信息可能改变，应为新产物重新计算校验值。

## 安装与卸载

- 使用 NSIS Unicode 引导程序和简体中文界面，载荷为 Windows x64 版 ATF。使用 zlib 压缩，强制执行安装包 CRC 检查。
- 默认程序目录为 `%LOCALAPPDATA%\Programs\ATF`。只为当前用户登记卸载项，开始菜单入口自动创建，桌面快捷方式可选。不会安装播放器、添加开机启动项或要求管理员权限。
- 按[微软 WebView2 部署说明](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution)检查运行时。未检测到时提示前往微软官网下载，不会在后台代为安装。
- 第一次安装只接受新目录或空目录。已有的安装会复用原路径，核对安装标记，阻止降级。更新前先准备新文件，替换期间发现文件占用会尝试回滚。
- 只处理清单里的文件、安装器声明、卸载器和标记。卸载后保留个人数据目录和额外文件。安装目录中随手放入的同名程序文件仍可能被更新覆盖，请将个人文件放在片库位置。
- 静默安装与卸载用 `/S`。静默安装默认不创建新的桌面快捷方式，不主动启动 ATF。重装沿用现有选择。
- 自定义目录时，NSIS 的 `/D=` 参数必须在最后，参数中的路径不加双引号。程序目录请使用本机磁盘的新位置，勿指向私人数据或便携版。

| 退出码 | 含义 |
| --- | --- |
| 0 | 成功 |
| 20 | 系统或架构不支持 |
| 21 | 检测到更高版本 |
| 22 | 卸载器无法确认目录所属 |
| 23 | 目标目录或 WebView2 预检不通过 |
| 24 | 无法准备临时工作目录 |
| 25 | 部署、更新或移除失败，请检查占用和写入权限 |
| 26 | 主程序被占用或不可写 |
| 32 | 已有安装或卸载程序在运行 |

## 签名与再发布

此版本未签名。需要正式签名时，先签署主程序，重新制作运行包及校验值，再配置卸载器签名并编译安装器。最后签署安装器并验证，更新 SHA-256 清单和发布说明。将同一标签的源码包与安装器一同提供。证书私钥、令牌、签名密码均不得进入源码和发布附件。

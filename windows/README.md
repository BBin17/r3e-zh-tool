# R3E 汉化工具 · Windows 开发

入口为 [R3eZh.slnx](R3eZh.slnx)，使用 .NET 10 SDK。主程序使用 WPF。开发、译文处理、签名和回归测试均可在没有 Python 的环境中执行。[架构审查](../docs/architecture.md)列出了模块边界、兼容约定和后续工作。

## 运行与检查

在 Windows 上从仓库根目录执行，或双击根目录的 `启动工具.cmd`。

```powershell
dotnet run --project windows/R3eZh -c Release
powershell -NoProfile -ExecutionPolicy Bypass -File windows\check.ps1
```

[check.ps1](check.ps1) 编译整个解决方案，运行发布兼容性、签名、工作表、基础文本、Steam 清单、HUD、菜单和启动流程的测试。涉及文件操作的回归请先退出 RaceRoom。加 `-Window` 会实际打开预览版主窗口、检查主题及更新按钮并关闭。加 `-CopyFrom` 可读取游戏目录，在临时副本上验证安装、切换译文、重复安装与逐字节还原。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File windows\check.ps1 -Window -CopyFrom 'D:\SteamLibrary\steamapps\common\raceroom racing experience'
```

浏览器回归为可选项。在装有 Playwright 和 Chromium 的环境中，将 `R3E_TEST_OUTPUT` 设为独立的空目录，运行上述检查后执行 `node windows/Tests/CheckMenu.cjs`。使用本机 Chrome 时可设置 `CHROME_PATH`。离线页面覆盖属性翻译、分页、局部刷新、切换页面、车辆与赛道信息和停用还原。

## 预览版打包

另安装 NSIS 3。在仓库根目录执行以下命令或双击 `打包EXE.cmd`。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File windows\build.ps1
```

默认在 `dist\wpf-preview` 输出 Windows x64 自包含的 `R3E-ZH-Tool.exe` 和 `R3E-ZH-Tool-WPF-Preview-Setup.exe`。预览版内嵌仓库的 CSV，使用独立的安装目录和快捷方式。选中同一游戏目录时，预览版和正式版会读写同一份游戏文件与备份，切换前请先恢复原版。

## 正式构建与签名

1. 在签名机使用 [ReleaseTool](ReleaseTool/README.md) 和原有外置私钥生成签名译文包与公钥。仅将 `zh-translations.r3ezh`、`release-signing.pub` 和可选的 `update-mirror.txt` 传给构建机。源码中的基础译文表应与签名时相同。
2. 在装有 NSIS 3、7-Zip 命令行和 .NET 10 SDK 的 Windows 构建机执行下方命令。正式构建会访问 GitHub 正式发行记录。请按实际版本调整示例，选择空输出目录。
3. [验证脚本](VerifyRelease.ps1) 通过[构建验证程序](ReleaseProbe/StartupHook.cs)运行新 EXE，在打开窗口前检查版本、正式版标志、旧版兼容入口、内置资源与译文。它还用 7-Zip 解出安装包并比较其中的程序。验证通过后才复制产物并在输出目录旁生成验证回执。
4. 通过可信渠道将输出目录及对应的 `.verification.json` 传回签名机，使用 [ReleaseTool](ReleaseTool/README.md) 的 `manifest` 命令完成签名。回执仅用于构建核对，不能替代对构建机与传输渠道的信任。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File windows\build.ps1 -TranslationPackDir release -ReleaseVersion 0.4.4 -OutputDirectory dist\v0.4.4
```

该示例生成 `dist\v0.4.4.verification.json`。最终用户附件为 `R3E-ZH-Tool-Setup.exe`、`R3E-ZH-Tool.exe`、`SHA256SUMS.txt`、`SHA256SUMS.sig` 和构建时按需生成的 7 字节 `zh-translations.csv`。请勿上传完整工作表、回执、签名包目录或私钥。发布到不同渠道时使用同一批签名附件。

## 兼容约定

- 从 v0.4.0 起，前 8 个正式版保留旧 Python 版的软件内升级入口。v0.4.0 计为第一个。草稿、预览、重复标签及跳过的版本号不计。构建脚本调用 [Compatibility.ps1](Compatibility.ps1) 统一决定编译选项与标记文件，签名时核对同一次构建的决定。
- 从 v0.4.1 起，兼容期内支持 v0.3.2 至 v0.3.27 的双文件协议以及 v0.3.28 至 v0.3.44 的签名协议。第 9 个正式版起旧用户使用安装包覆盖安装。WPF 用户继续在线升级。
- 基础文本沿用 `zh-patch-backups/manifest.json`。HUD 使用 `zh-hud-backups/receipt.json`。第 1 至 7 版 HUD 备份共用一份字体校验值，从第 8 版起逐面板记录字体校验值。新版可直接升级旧备份。回退到旧版工具前请先用新版恢复原版。
- 第 9 版 HUD 备份包含 24 个必需面板和实际适配的座舱仪表。首次处理时跳过缺失或原件哈希未知的仪表。已登记的仪表与其他面板一样，丢失或被外部改动时会阻止覆盖。用 `-CopyFrom` 检查旧备份升级、可选仪表缺失和重新加入、重复恢复及文件校验。
- 翻译修订号 10 为消息框和消息日志补齐基础译文汉字，仅排行榜和多功能面板使用扩展姓名字库。
- 新增面板或改变备份格式时需新增备份版本并保留旧版读取逻辑。只改译文与字形时递增翻译修订号。
- 主窗口保留跟随 Steam、每次询问、普通、OpenXR、DXVK 和 OpenXR + DXVK。下拉框保存偏好，询问弹窗的选择只用于本次启动。指定模式请先打开并登录 Steam。

## 界面素材

- [91 号保时捷彩色素描](R3eZh/Art/Manthey-91-color.png) 由 Steffen Prößdorf 的[原照](https://commons.wikimedia.org/wiki/File:2023-05-28_Motorsport,_DTM,_Oschersleben_1DX_5319_by_Stepro.jpg)改绘并裁切，原照及改绘图均采用 [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/)。
- [应用图标](../icons/RR.svg) 结合了 RaceRoom 的[图标配色](https://raceroom.wpenginepowered.com/wp-content/uploads/2015/10/cropped-mstile-310x310-300x300.png)、[字标](https://game.raceroomracing.com/assets/Bfc7VK9b.svg)和双语符号。RaceRoom 标识归其权利人所有，本工具为非官方项目。
- 仓库已包含生成好的 ICO 和 PNG。需要重新导出时，在仓库根目录执行 `npm install --prefix icons --no-save --package-lock=false sharp@0.35.5` 和 `node icons/export.cjs`。16 至 32 像素使用单独绘制的 SVG，其余尺寸使用同一母版。

## 升级协议回归

在旧版兼容期内，使用可信的、已由临时密钥签署的正式模式构建进行本地测试。以下命令在临时目录中放置占位程序与用户译文，调用原生和两种旧版升级助手。重启后用新程序验签并退出。它不安装软件，也不从网络下载旧版。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File windows\Tests\CheckUpgrade.ps1 -OutputDirectory dist\v0.4.4
```

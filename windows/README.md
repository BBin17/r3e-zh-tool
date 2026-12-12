# R3E 汉化工具 WPF 版

主程序使用 C#、WPF 与 .NET 10。安装包使用 NSIS 标准安装向导。Windows x64 自包含包可直接运行。基础文本、HUD、Steam 检测、菜单监视、签名校验及安装流程均在 C# 中实现。游戏网页菜单使用仓库中的 JavaScript 和 JSON 译文。HUD 译文定义来自迁移时的 `rr_hud`，HUD 字形在玩家本机从 Windows 中文字体生成。

## 游戏启动模式

在主窗口「一键汉化并启动」右侧，可选择跟随 Steam 设置、每次启动时询问、普通模式、OpenXR（VR）、DXVK 或 OpenXR（VR）+ DXVK。工具会记住下拉框中的选择。「每次启动时询问」弹窗中的选择仅对本次启动生效。指定模式时请先打开并登录 Steam。网页菜单汉化使用游戏的 `-webdev` 启动参数。

## 界面素材

- [91 号保时捷彩色素描](R3eZh/Art/Manthey-91-color.png) 由 Steffen Prößdorf 的[原照](https://commons.wikimedia.org/wiki/File:2023-05-28_Motorsport,_DTM,_Oschersleben_1DX_5319_by_Stepro.jpg)改绘并裁切，原照及改绘图均采用 [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/)。
- [应用图标](../icons/RR.svg) 结合了 RaceRoom 的[图标配色](https://raceroom.wpenginepowered.com/wp-content/uploads/2015/10/cropped-mstile-310x310-300x300.png)、[字标](https://game.raceroomracing.com/assets/Bfc7VK9b.svg)和双语符号。RaceRoom 标识归其权利人所有，本工具为非官方项目。
- 仓库已包含生成好的 ICO 和 PNG。需要重新导出时，在仓库根目录执行 `npm install --prefix icons --no-save --package-lock=false sharp@0.35.5` 和 `node icons/export.cjs`。16 至 32 像素使用单独绘制的 SVG，其余尺寸使用同一母版。

## 构建预览版

在 Windows 上安装 .NET 10 SDK 和 NSIS 3，从仓库根目录执行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File windows\build.ps1
```

`dist\wpf-preview` 包含安装器 `R3E-ZH-Tool-WPF-Preview-Setup.exe` 和单独运行的 `R3E-ZH-Tool.exe`。预览版使用单独的程序目录和快捷方式。选中同一份游戏目录时，两版会使用同一份游戏汉化文件和备份。预览版默认打包仓库中的基础译文 CSV。

## 正式版构建

向构建脚本传入现有格式的签名译文包和公钥所在的目录。若有配置好的更新备用源，可将 `update-mirror.txt` 放入同一目录。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File windows\build.ps1 `
    -TranslationPackDir release -ReleaseVersion 0.4.0
```

输出到 `dist\wpf-release`，使用原有的安装目录和发布附件名。沿用既有 Ed25519 发布清单签名流程。游戏目录中沿用 `zh-patch-backups/manifest.json`，并兼容第 1 至 6 版 HUD 备份记录。当前 24 个面板使用第 7 版记录。需要退回旧工具时，请先在新版中恢复原版。

从 0.4.0 开始，前 8 个已发布的正式版保留 Python 版的软件内更新入口。v0.4.1 起同时支持旧版双文件更新（v0.3.2 至 v0.3.27）和签名更新（v0.3.28 至 v0.3.44）。0.4.0 算第 1 个，草稿、预览版和跳过的版本号不计。构建脚本按 GitHub Releases 中已发布的较早正式版计数。第 9 个正式版起，Python 版用户可以下载安装包覆盖升级。WPF 版继续使用软件内更新。

## 汉化回归测试

在 Windows 上从仓库根目录执行。第一条检查 CSV 和菜单资源。第二条需要先退出游戏，测试会把指定安装目录中的必要文件复制到临时目录，验证自定义译文切换、语言段、HUD 升级、重复安装和逐字节还原。

```powershell
dotnet run --project windows/Tests/LocalizationChecks.csproj
dotnet run --project windows/Tests/LocalizationChecks.csproj -- --copy-from 'D:\SteamLibrary\steamapps\common\raceroom racing experience'
```

如需额外检查网页菜单，请在第二条命令前将环境变量 `R3E_TEST_OUTPUT` 设为独立的空目录。测试会在该目录导出内置脚本和译文表，文件仅供本地核对。安装 Playwright 和 Chromium 后执行 `node windows/Tests/CheckMenu.cjs`。测试在离线页面验证分页、局部刷新、菜单切换、停用还原及车辆和赛道信息。

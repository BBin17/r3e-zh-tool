# R3E 汉化工具 WPF 版

主程序使用 C#、WPF 与 .NET 10。安装包使用 NSIS 标准安装向导。Windows x64 自包含包可直接运行。基础文本、HUD、Steam 检测、菜单监视、签名校验及安装流程均在 C# 中实现。游戏网页菜单使用仓库中的 JavaScript 和 JSON 译文。HUD 译文定义来自迁移时的 `rr_hud`，HUD 字形在玩家本机从 Windows 中文字体生成。

## 游戏启动模式

在主窗口「一键汉化并启动」左侧，可选择跟随 Steam、每次启动时询问、RaceRoom、OpenXR（VR）、DXVK 或 OpenXR（VR）+ DXVK。工具会记住选择。指定模式时请先打开并登录 Steam。网页菜单汉化使用游戏的 `-webdev` 启动参数。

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

输出到 `dist\wpf-release`，使用原有的安装目录和发布附件名。沿用既有 Ed25519 发布清单签名流程。游戏目录中沿用 `zh-patch-backups/manifest.json` 及第 1 至 5 版 HUD 备份记录。

从 0.4.0 开始，前 8 个已发布的正式版保留 Python 版的软件内更新入口。v0.4.1 起同时支持旧版双文件更新（v0.3.2 至 v0.3.27）和签名更新（v0.3.28 至 v0.3.44）。0.4.0 算第 1 个，草稿、预览版和跳过的版本号不计。构建脚本按 GitHub Releases 中已发布的较早正式版计数。第 9 个正式版起，Python 版用户可以下载安装包覆盖升级。WPF 版继续使用软件内更新。

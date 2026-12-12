# 参与 R3E 汉化工具维护

这个工具由我在业余时间维护。欢迎帮忙报漏翻、建议译文、修复菜单适配或复测问题。

## 反馈和复测

- [翻译反馈](https://github.com/BBin17/r3e-zh-tool/issues/new?template=translation.md)请附游戏菜单路径、漏翻位置或截图，知道合适译法也可以一起写。
- [故障反馈](https://github.com/BBin17/r3e-zh-tool/issues/new?template=bug.md)请附复现步骤，并粘贴「操作日志 → 复制诊断」得到的信息。旧版可以手动写工具版本和游戏版本。
- 如果你在复测某个 Issue，请在同一条 Issue 里回复使用的版本、复测步骤和结果。

## 提交源码或译文

从 GitHub fork 本仓库，在自己的分支修改后提交 Pull Request。说明改动涉及哪个页面、原先的问题及复测结果。有对应的 Issue 时请链接到它。

基础译文在 [`translations/zh-translations.csv`](translations/zh-translations.csv)，包含 `key,zh` 两列。请保留已有的键并编辑 `zh` 列。网页菜单译文在 `rr_menu/assets/`。涉及多个译文时，尽量按页面拆分提交。项目收录有权公开的改动。

赛中 HUD 以 [HudTranslations.json](windows/R3eZh/HudTranslations.json) 为准。增改动态提示时一并检查 `alphabet` 字形与 [DataChecks](windows/Tests/DataChecks.cs)。座舱仪表使用独立的 [DashboardTranslations.json](windows/R3eZh/DashboardTranslations.json)，新增适配时需核对原件哈希、数值信号和可用显示宽度。需要从本地游戏文件导出工作表时，请用[离线翻译工具](windows/TranslationTool/README.md)。完整工作表、原文、游戏文件和私钥留在本地。

## 在 Windows 运行和测试

安装 .NET 10 SDK，在仓库根目录运行以下命令。预览版默认使用仓库内的基础译文表。可以在「游戏与文件 → 更换译文表」中选择自己的 CSV，或用[单条译文示例](examples/zh-translations.csv)验证。

```powershell
dotnet run --project windows/R3eZh -c Release
powershell -NoProfile -ExecutionPolicy Bypass -File windows\check.ps1
```

修改安装、还原或 HUD 时，请按 [Windows 构建与测试说明](windows/README.md)运行临时副本测试并记录游戏构建号。修改菜单时请附上对应页面的复测结果，注明使用离线页面还是实际游戏。

## 版本与发行

预览版本在 [R3eZh.csproj](windows/R3eZh/R3eZh.csproj) 中定义。每次新出测试包递增预览编号，按版本号使用独立输出目录。正式构建从验收通过的源码使用 `-ReleaseVersion` 传入三段正式版本号。正式版依赖签名译文包与公钥，由维护者在可信环境中验证并签名。GitHub 保留历史正式版及其原有附件，Gitee 镜像仅保留最近 5 个正式版的附件。旧客户端八版升级规则见 [兼容约定](windows/README.md#兼容约定)。

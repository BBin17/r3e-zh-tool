# 离线翻译工具

在仓库根目录运行，需要 .NET 10 SDK。下列示例用 POSIX Shell，Windows PowerShell 可直接将 `"$tool"` 换成 DLL 路径。

```sh
dotnet build windows/TranslationTool -c Release
tool=windows/TranslationTool/bin/Release/net10.0/TranslationTool.dll
dotnet "$tool" self-test
dotnet "$tool" extract work/Localization.jca work/sheet.csv --all --source-lang en_GB
# 填好工作表的 zh 列后执行
dotnet "$tool" publish-csv work/sheet.csv work/zh-translations.csv
dotnet "$tool" patch work/Localization.jca work/zh-translations.csv work/patched.jca --target en_GB,es_ES
```

- `extract` 默认导出 en_GB，工作表是带 UTF-8 BOM 的 `key,source,zh,status` 四列 CSV。加 `--all` 可附上每个语言段的原文。完整工作表请留在本地。
- `publish-csv` 需要 `key,source,zh` 列，按旧工具规则去掉键和译文两端的空白，跳过空译文和与原文相同的译文，输出仅含 `key,zh` 的 UTF-8 CSV。内部换行保留。空的发布表和重复的有效键会被拒绝。
- `patch` 可直接读取工作表或两列 CSV，也接受 `target` 作为译文列。默认只替换 en_GB，空白译文保持原状。程序会列出未匹配键的数量及前十项。
- 所有输出都要使用新路径。工具先写临时文件并回读比对，验证通过后再生成目标文件。不会替换游戏文件或覆盖已有文件。自测使用临时生成的五语言 JCA。

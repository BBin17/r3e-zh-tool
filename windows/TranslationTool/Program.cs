using R3eZh.Worksheets;

try
{
    switch (args)
    {
        case ["self-test"]:
            SelfTest.Run();
            break;
        case ["extract", var input, var output, .. var flags]:
            bool all = false;
            string? source = null;
            for (var i = 0; i < flags.Length; i++)
            {
                if (flags[i] == "--all" && !all) all = true;
                else if (flags[i] == "--source-lang" && source == null && i + 1 < flags.Length)
                    source = flags[++i];
                else throw new ArgumentException($"无效或重复的参数：{flags[i]}");
            }
            Worksheets.Extract(input, output, source ?? "en_GB", all);
            break;
        case ["patch", var input, var csv, var output]:
            Worksheets.Patch(input, csv, output, "en_GB");
            break;
        case ["patch", var input, var csv, var output, "--target", var languages]:
            Worksheets.Patch(input, csv, output, languages);
            break;
        case ["publish-csv", var sheet, var output]:
            Worksheets.Publish(sheet, output);
            break;
        default:
            Console.Error.WriteLine("""
                TranslationTool extract <input.jca> <sheet.csv> [--all] [--source-lang en_GB]
                TranslationTool patch <input.jca> <csv> <output.jca> [--target en_GB,es_ES]
                TranslationTool publish-csv <sheet.csv> <output.csv>
                TranslationTool self-test
                """);
            return 2;
    }
    return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine($"失败：{e.Message}");
    return 1;
}

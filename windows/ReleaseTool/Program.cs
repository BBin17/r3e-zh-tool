using R3eZh.Release;

try
{
    switch (args)
    {
        case ["self-test"]:
            SelfTest.Run();
            break;
        case ["--key", var key, "init-key"]:
            Signing.InitKey(key);
            break;
        case ["--key", var key, "pack", var source, var output]:
            Signing.Pack(Signing.LoadKey(key), source, output);
            break;
        case ["--key", var key, "manifest", var output, var tag, "--verification", var receipt, "--pack-dir", var pack]:
            Signing.Manifest(Signing.LoadKey(key), output, tag, receipt, pack);
            break;
        default:
            Console.Error.WriteLine("""
                ReleaseTool self-test
                ReleaseTool --key <pem> init-key
                ReleaseTool --key <pem> pack <csv> <pack-dir>
                ReleaseTool --key <pem> manifest <output> <vX.Y.Z> --verification <json> --pack-dir <pack-dir>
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

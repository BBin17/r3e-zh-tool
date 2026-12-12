using System.Text.Json;
using System.Text.Json.Serialization;

namespace R3eZh;

internal sealed class BaseLocalization(string game)
{
    internal string FilePath { get; } = Path.Combine(game, Steam.LocalizationPath);
    internal string BackupPath => Path.Combine(Path.GetDirectoryName(FilePath)!, "zh-patch-backups");
    private string ManifestPath => Path.Combine(BackupPath, "manifest.json");

    private sealed record Backup(
        [property: JsonPropertyName("file")] string Name,
        [property: JsonPropertyName("sha256")] string Hash,
        [property: JsonPropertyName("cjk")] int Cjk,
        [property: JsonPropertyName("time")] string Time,
        [property: JsonPropertyName("size")] int Size);
    private sealed record Installation(
        [property: JsonPropertyName("build"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] JsonElement Build,
        [property: JsonPropertyName("backup_sha256")] string BackupHash,
        [property: JsonPropertyName("output_sha256")] string OutputHash,
        [property: JsonPropertyName("time")] string Time,
        [property: JsonPropertyName("source")] string Source,
        [property: JsonPropertyName("applied")] int Applied);
    private const int MatchVersion = 2;
    private sealed record Match(
        [property: JsonPropertyName("version")] int Version,
        [property: JsonPropertyName("languages")] string[] Languages,
        [property: JsonPropertyName("build")] string? Build,
        [property: JsonPropertyName("translations_sha256")] string TranslationsHash,
        [property: JsonPropertyName("output_sha256")] string OutputHash,
        [property: JsonPropertyName("pairs")] int Pairs,
        [property: JsonPropertyName("cjk")] int Cjk,
        [property: JsonPropertyName("matched")] int Matched,
        [property: JsonPropertyName("built_in")] bool BuiltIn);
    private sealed record Manifest(
        [property: JsonPropertyName("backups")] List<Backup> Backups,
        [property: JsonPropertyName("installs")] List<Installation> Installs,
        [property: JsonPropertyName("localization_match")] Match? LocalizationMatch);

    internal sealed record State(string? Build, int Cjk, int Backups, bool Patched, bool CanRestore, int Pairs, long Size, int? Matched);

    private Manifest ReadManifest()
    {
        try
        {
            var value = JsonSerializer.Deserialize<Manifest>(File.ReadAllBytes(FileOps.Direct(ManifestPath)));
            if (value is null || value.Backups is null || value.Installs is null ||
                value.Backups.Any(item => item is null) || value.Installs.Any(item => item is null))
                throw new InvalidDataException("备份记录格式无效。");
            return value;
        }
        catch (FileNotFoundException) { return new([], [], null); }
        catch (DirectoryNotFoundException) { return new([], [], null); }
        catch (JsonException ex) { throw new InvalidDataException("备份记录无法读取，请保留备份并使用 Steam 验证游戏文件。", ex); }
    }

    private void WriteManifest(Manifest manifest) =>
        FileOps.Write(FileOps.Direct(ManifestPath), JsonSerializer.SerializeToUtf8Bytes(manifest, FileOps.JsonOptions));

    private FileStream Lock()
    {
        Directory.CreateDirectory(FileOps.Direct(BackupPath));
        var stream = new FileStream(FileOps.Direct(Path.Combine(BackupPath, "operation.lock")),
            FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
        try
        {
            stream.Lock(0, 1);
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private byte[] ReadBackup(Backup backup)
    {
        if (string.IsNullOrEmpty(backup.Name) || backup.Name != Path.GetFileName(backup.Name) ||
            !backup.Name.EndsWith(".jca", StringComparison.Ordinal) || backup.Name.Contains(':'))
            throw new InvalidDataException("备份文件名无效。");
        var content = File.ReadAllBytes(FileOps.Direct(Path.Combine(BackupPath, backup.Name)));
        if (FileOps.Hash(content) != backup.Hash)
            throw new InvalidDataException($"备份文件校验失败：{backup.Name}");
        return content;
    }

    private static bool UnusableBackup(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidDataException;

    private void CleanPreviousBackups(Manifest manifest, Backup keep, Action<string> log)
    {
        if (manifest.Backups.Count < 2) return;
        try
        {
            ReadBackup(keep);
            var removable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var remaining = new List<Backup> { keep };
            foreach (var entry in manifest.Backups)
            {
                if (string.Equals(entry.Name, keep.Name, StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    ReadBackup(entry);
                    removable.Add(FileOps.Direct(Path.Combine(BackupPath, entry.Name)));
                }
                catch (Exception ex) when (UnusableBackup(ex))
                {
                    remaining.Add(entry);
                }
            }
            if (removable.Count == 0 && remaining.Count == manifest.Backups.Count) return;
            WriteManifest(manifest with { Backups = remaining });
            foreach (var path in removable)
            {
                try { File.Delete(path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    log($"旧备份已退出可还原列表，文件暂未移除：{Path.GetFileName(path)}");
                }
            }
        }
        catch (Exception ex) when (UnusableBackup(ex))
        {
            log("保留了原版备份，暂时无法整理旧备份。");
        }
    }

    private (Backup Entry, byte[] Bytes)? ByHash(Manifest manifest, string? hash)
    {
        if (hash is null) return null;
        Exception? error = null;
        foreach (var backup in manifest.Backups.AsEnumerable().Reverse().Where(item => item.Hash == hash))
        {
            try { return (backup, ReadBackup(backup)); }
            catch (Exception ex) when (UnusableBackup(ex)) { error ??= ex; }
        }
        if (error is not null) throw new IOException("没有可用的原版备份。", error);
        return null;
    }

    private (Backup Entry, byte[] Bytes)? Matching(Manifest manifest, string hash, string? build)
    {
        foreach (var install in manifest.Installs.AsEnumerable().Reverse())
        {
            if (install.OutputHash != hash || install.Build.ValueKind is not (JsonValueKind.String or JsonValueKind.Null) || install.Build.GetString() != build) continue;
            if (ByHash(manifest, install.BackupHash) is { } backup) return backup;
        }
        return null;
    }

    private (Backup Entry, byte[] Bytes, Steam.Fingerprint? Official)? Restorable(
        Manifest manifest, byte[] current, string hash, string? build)
    {
        if (Matching(manifest, hash, build) is { } match)
            return (match.Entry, match.Bytes, null);
        if (build is null || !manifest.Installs.Any(item => item.OutputHash == hash) ||
            Steam.OfficialFile(game, build) is not { } official || official.Matches(current))
            return null;
        foreach (var backup in manifest.Backups.AsEnumerable().Reverse())
        {
            try
            {
                var original = ReadBackup(backup);
                if (official.Matches(original)) return (backup, original, official);
            }
            catch (Exception ex) when (UnusableBackup(ex)) { }
        }
        return null;
    }

    private static bool HasChinese(string value) => value.Any(c => c is >= '\u4e00' and <= '\u9fff');
    private static bool Target(Localization.Section section) => Localization.TargetLanguages.Contains(section.Language);

    private static Match? Verified(Manifest manifest, string hash, string? build)
    {
        var cache = manifest.LocalizationMatch;
        return cache is { Version: MatchVersion, Languages: not null, Cjk: >= 0, Matched: > 0 } &&
            cache.Cjk <= cache.Pairs && cache.Matched <= cache.Pairs &&
            cache.Languages.SequenceEqual(Localization.TargetLanguages) && cache.OutputHash == hash && cache.Build == build
            ? cache : null;
    }

    internal State Inspect()
    {
        var data = File.ReadAllBytes(FileOps.Direct(FilePath));
        var hash = FileOps.Hash(data);
        var manifest = ReadManifest();
        var build = Steam.Build(game);
        var cached = Verified(manifest, hash, build);
        var document = cached is null ? Localization.Read(JcaCipher.Decode(data).Plain) : null;
        var english = document?.Sections.Single(section => section.Language == "en_GB").Pairs;
        var cjk = cached?.Cjk ?? english!.Count(item => HasChinese(item.Value));
        var patched = cjk > 0 || document?.Sections.Any(section => section.Language == "es_ES" &&
            section.Pairs.Any(item => HasChinese(item.Value))) == true ||
            manifest.Installs.Any(item => item.OutputHash == hash);
        var restorable = false;
        if (patched)
        {
            try { restorable = Restorable(manifest, data, hash, build) is not null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return new State(build, cjk, manifest.Backups.Count, patched, restorable, cached?.Pairs ?? english!.Count, data.LongLength, cached?.Matched);
    }

    private void RequireUnchanged(string hash, string? build)
    {
        Steam.RequireClosed();
        if (Steam.Build(game) != build || FileOps.HashFile(FileOps.Direct(FilePath)) != hash)
            throw new IOException("操作期间游戏版本或文件发生变化，请重新检测后重试。");
    }

    internal string Install(string? preference, Action<string> log)
    {
        Steam.RequireClosed();
        using var operation = Lock();
        var build = Steam.Build(game);
        var original = File.ReadAllBytes(FileOps.Direct(FilePath));
        var hash = FileOps.Hash(original);
        var input = Assets.LoadTranslations(preference);
        var tableHash = FileOps.Hash(input.Bytes);
        var manifest = ReadManifest();
        var builtIn = string.IsNullOrWhiteSpace(preference);
        if (Verified(manifest, hash, build) is { } verifiedMatch &&
            verifiedMatch.TranslationsHash == tableHash && verifiedMatch.BuiltIn == builtIn &&
            Matching(manifest, hash, build) is { } cachedBackup)
        {
            CleanPreviousBackups(manifest, cachedBackup.Entry, log);
            return "基础文本与译文表未变更，已跳过重复写入。";
        }

        var translations = Assets.ParseTranslations(input.Bytes, input.Signed);
        var (version, plain) = JcaCipher.Decode(original);
        var document = Localization.Read(plain);
        var containsChinese = document.Sections.Where(Target).Any(section => section.Pairs.Any(item => HasChinese(item.Value)));
        // The default table must also undo custom translations for keys it omits.
        // Never use an unmatched backup, or change a language outside the target pair.
        var existing = Matching(manifest, hash, build);
        var defaults = builtIn && existing is { } baseline
            ? Localization.Read(JcaCipher.Decode(baseline.Bytes).Plain).Sections.Where(Target)
                .ToDictionary(s => s.Language, s => s.Pairs.ToDictionary(p => p.Key, p => p.Value))
            : null;
        var english = document.Sections.Single(section => section.Language == "en_GB");
        var emptyEnglish = (defaults?["en_GB"] ?? english.Pairs.ToDictionary(p => p.Key, p => p.Value))
            .Where(p => string.IsNullOrWhiteSpace(p.Value)).Select(p => p.Key).ToHashSet();
        var matched = new HashSet<string>();
        var changes = 0;
        foreach (var section in document.Sections.Where(Target))
        {
            for (var i = 0; i < section.Pairs.Count; i++)
            {
                var (key, value) = section.Pairs[i];
                if (translations.TryGetValue(key, out var translation))
                    matched.Add(key);
                else
                {
                    if (!builtIn) continue;
                    translation = defaults?[section.Language].GetValueOrDefault(key) ?? value;
                    // Empty car descriptions have a visible Spanish placeholder on some builds.
                    if (section.Language == "es_ES" && translation == "** VACÍO **" && emptyEnglish.Contains(key))
                        translation = "";
                }
                if (value == translation) continue;
                section.Pairs[i] = (key, translation);
                changes++;
            }
        }
        if (matched.Count == 0) throw new InvalidDataException("译文表与游戏文件没有匹配条目。");
        log($"译文匹配 {matched.Count:N0}/{translations.Count:N0} 个键。");
        var cache = new Match(MatchVersion, Localization.TargetLanguages, build, tableHash, hash,
            english.Pairs.Count, english.Pairs.Count(item => HasChinese(item.Value)), matched.Count, builtIn);
        if (changes == 0)
        {
            if (existing is { } matchedBackup)
            {
                RequireUnchanged(hash, build);
                var verified = manifest with { LocalizationMatch = cache };
                WriteManifest(verified);
                CleanPreviousBackups(verified, matchedBackup.Entry, log);
            }
            return "匹配条目的译文已一致。";
        }

        if (existing is null)
        {
            if (containsChinese || manifest.Installs.Any(item => item.OutputHash == hash))
                throw new InvalidOperationException("当前基础文本已修改且缺少对应原版备份，请用 Steam 验证游戏完整性。");
            try { existing = ByHash(manifest, hash); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log("旧备份未通过校验，将重新备份当前原版文件。");
            }
        }

        var backup = existing?.Entry;
        if (backup is null)
        {
            var name = $"Localization-{hash[..16]}.jca";
            var file = FileOps.Direct(Path.Combine(BackupPath, name));
            var existingHash = FileOps.HashFile(file);
            if (existingHash is not null && existingHash != hash)
            {
                name = $"Localization-{Guid.NewGuid():N}.jca";
                file = FileOps.Direct(Path.Combine(BackupPath, name));
                existingHash = null;
            }
            if (existingHash is null) FileOps.Write(file, original, overwrite: false);
            backup = new Backup(name, hash, 0, DateTime.Now.ToString("s"), original.Length);
            manifest.Backups.Add(backup);
        }

        var rebuilt = document.Rebuild();
        var output = JcaCipher.Encode(version, rebuilt);
        var decoded = JcaCipher.Decode(output);
        if (decoded.Version != version || !decoded.Plain.AsSpan().SequenceEqual(rebuilt))
            throw new IOException("重新封装的基础文本回读校验失败。");
        var outputHash = FileOps.Hash(output);
        manifest.Installs.Add(new Installation(JsonSerializer.SerializeToElement(build), backup.Hash, outputHash, DateTime.Now.ToString("s"),
            input.Source, changes));
        var updated = manifest with { LocalizationMatch = cache with { OutputHash = outputHash } };
        WriteManifest(updated);
        FileOps.Write(FilePath, output, () => RequireUnchanged(hash, build));
        CleanPreviousBackups(updated, backup, log);
        return $"已应用基础文本汉化，共修改 {changes:N0} 条。";
    }

    internal string Restore()
    {
        Steam.RequireClosed();
        using var operation = Lock();
        var snapshot = File.ReadAllBytes(FileOps.Direct(FilePath));
        var hash = FileOps.Hash(snapshot);
        var manifest = ReadManifest();
        var build = Steam.Build(game);
        var restore = Restorable(manifest, snapshot, hash, build);
        if (restore is null)
        {
            if (Inspect().Patched)
                throw new InvalidOperationException("没有与当前基础文本及游戏版本匹配的备份，请使用 Steam 验证游戏文件。");
            return "基础文本已是原版。";
        }
        FileOps.Write(FilePath, restore.Value.Bytes, () =>
        {
            if (restore.Value.Official is { } official && Steam.OfficialFile(game, build!) != official)
                throw new IOException("操作期间 Steam 安装清单发生变化。");
            RequireUnchanged(hash, build);
        });
        return $"已恢复基础文本：{restore.Value.Entry.Name}";
    }
}

namespace R3eZh;

internal static class UpdateChecks
{
    internal static async Task Run()
    {
        var github = new Updater.Release("v0.4.3", "", [], false);
        var mirror = github with { Mirrored = true };
        Task<Updater.Release> Mirror() => Task.FromResult(mirror);
        static Task<string> Fail() => throw new InvalidDataException("Invalid signature");
        static Task<string> Ok() => Task.FromResult(new string('a', 64));
        var (first, second) = await Updater.ResolveSources(github, r => r.Mirrored ? Fail() : Ok(), Mirror);
        if (first.Release != github || second != null) throw new Exception("Invalid mirror disrupted primary");
        (first, second) = await Updater.ResolveSources(github, r => r.Mirrored ? Ok() : Fail(), Mirror);
        if (first.Release != mirror || second != null) throw new Exception("Verified fallback unavailable");
        (_, second) = await Updater.ResolveSources(github, _ => Ok(), Mirror);
        if (second?.Release != mirror) throw new Exception("Matching mirror not accepted");
        (_, second) = await Updater.ResolveSources(github, r => r.Mirrored ? Task.FromResult(new string('b', 64)) : Ok(), Mirror);
        if (second != null) throw new Exception("Mirror with different content accepted");
        (_, second) = await Updater.ResolveSources(github, _ => Ok(), () => Task.FromResult(mirror with { Tag = "v0.4.1" }));
        if (second != null) throw new Exception("Wrong version accepted");
        try { await Updater.ResolveSources(github, _ => Fail(), Mirror); }
        catch (IOException ex) when (ex.InnerException is InvalidDataException)
        {
            Console.WriteLine("PASS update source isolation, signed fallback, tag and digest matching, reject both invalid");
            return;
        }
        throw new Exception("Update continued with no verified source");
    }
}

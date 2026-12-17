using Acrol.Core;
using Acrol.Core.Model;

namespace Acrol.Backends;

/// <summary>Puts every built pack of the stations folder into the game, or takes them out again.</summary>
public sealed class SyncCommand(GameBackend backend, TextWriter output, Func<string, bool> confirm) : BackendCommand(backend)
{
    /// <summary>Write the compiled stations here and leave the game alone.</summary>
    public string? OutputFile { get; init; }

    public bool DryRun { get; init; }

    /// <summary>For programs: asks instead of confirm. Whoever answers yes has seen to the permission, if the question names one.</summary>
    public Func<Question, bool>? Ask { get; init; }

    /// <summary>Runs this program with these arguments as administrator. For tests it can be something else.</summary>
    public Action<IReadOnlyList<string>> AskWindows { get; init; } = ModsPermission.AskWindows;

    /// <summary>For programs: steps done, steps in all, and what comes next.</summary>
    public Action<int, int, string>? Progress { get; init; }

    /// <summary>Returns whether the stations were compiled and, unless told otherwise, installed.</summary>
    public bool Run()
    {
        FoundGame? game = OutputFile == null ? Find() : null;
        if (game != null) output.WriteLine($"Game: {game.Game.Name}, {game.Folder}");
        List<(string Path, StationPack Pack)> packs = LoadPacks();
        GameTarget target = Open(game?.Game ?? Game ?? Backend.Games[0], game?.Folder);
        InstallRecord record = target.Record;

        record.Places = record.Assign(packs.Select(p => p.Pack.Id), target.HighestPlace);
        int done = 0, steps = packs.Count + 1 + target.InstallSteps;
        foreach ((string path, StationPack pack) in packs.OrderBy(p => record.Places[p.Pack.Id]))
        {
            Progress?.Invoke(done++, steps, $"Preparing {pack.Name}");
            int place = record.Places[pack.Id];
            var notes = new List<string>();
            target.Add(path, pack, place, notes.Add);
            output.WriteLine($"{pack.Name}: place {place} on the wheel, {pack.Tracks.Count} song(s), {pack.Segments.Count} DJ clip(s), {pack.Idents.Count} ident(s), {pack.Ads.Count} advert(s)");
            foreach (string note in notes) output.WriteLine("  - " + note);
        }
        string? crowded = target.Crowded(packs.Count);
        if (crowded != null) output.WriteLine(crowded);

        if (OutputFile != null)
        {
            if (!DryRun)
            {
                Build(target, packs.Count, Path.GetFullPath(OutputFile));
                record.Save(target.RecordFile);
            }
            output.WriteLine(DryRun ? "Dry run: nothing was written." : $"Wrote {Path.GetFullPath(OutputFile)}. {target.OutputNote}");
            return true;
        }

        string temporary = Path.Combine(Path.GetTempPath(), "acrol-sync-" + Guid.NewGuid().ToString("N"), "stations");
        ChangePlan plan = Check(game!, target.PlanInstall(temporary));
        List<string> missing = target.Missing().ToList();
        if (missing.Count > 0) output.WriteLine("Check before playing:");
        foreach (string m in missing) output.WriteLine("  - " + m);
        output.WriteLine($"In the game's {game!.Game.ModsFolderName} folder, this " + (DryRun ? "would be" : "will be") + " written:");
        foreach (PlannedChange c in plan.Changes) output.WriteLine($"  - {c.Path}: {c.Text}");
        if (DryRun)
        {
            output.WriteLine("Dry run: nothing was written.");
            return true;
        }

        try
        {
            Progress?.Invoke(done++, steps, "Putting the stations together");
            Build(target, packs.Count, temporary);
            output.WriteLine(Backend.Warning);
            if (!MayChange(game, target, "install", "Install?", plan.Changes, crowded == null ? missing : [.. missing, crowded]))
            {
                output.WriteLine("Nothing was installed.");
                return false;
            }
            game.Game.CheckNotRunning();
            foreach (ChangeStep step in plan.Steps)
            {
                Progress?.Invoke(done++, steps, step.Text);
                step.Run();
            }
            Progress?.Invoke(steps, steps, "Done");
        }
        finally
        {
            if (Directory.Exists(Path.GetDirectoryName(temporary))) Directory.Delete(Path.GetDirectoryName(temporary)!, recursive: true);
        }
        record.Installed = packs.ToDictionary(p => p.Pack.Id, p => new InstalledStation(record.Places[p.Pack.Id], p.Pack.Name, p.Pack.Build!.ContentHash));
        record.Save(target.RecordFile);
        foreach (string line in plan.Closing) output.WriteLine(line);
        return true;
    }

    /// <summary>Takes out everything of ours. The player's station files stay.</summary>
    public bool Uninstall()
    {
        FoundGame game = Find();
        output.WriteLine($"Game: {game.Game.Name}, {game.Folder}");
        GameTarget target = Open(game.Game, game.Folder);
        ChangePlan plan = Check(game, target.PlanRemoval());
        if (plan.Changes.Count == 0)
        {
            output.WriteLine("ACROL is not installed in this game.");
            return true;
        }
        output.WriteLine("This " + (DryRun ? "would be" : "will be") + $" removed from the game's {game.Game.ModsFolderName} folder:");
        foreach (PlannedChange c in plan.Changes) output.WriteLine($"  - {c.Path}: {c.Text}");
        if (DryRun)
        {
            output.WriteLine("Dry run: nothing was removed.");
            return true;
        }
        if (!MayChange(game, target, "remove", "Remove?", plan.Changes, []))
        {
            output.WriteLine("Nothing was removed.");
            return false;
        }
        game.Game.CheckNotRunning();
        foreach (ChangeStep step in plan.Steps) step.Run();
        foreach (string line in plan.Closing) output.WriteLine(line);
        return true;
    }

    /// <summary>The promise to leave the game's own files alone does not depend on each backend keeping it.</summary>
    private static ChangePlan Check(FoundGame game, ChangePlan plan)
    {
        string mods = Path.GetFullPath(game.ModsFolder) + Path.DirectorySeparatorChar;
        foreach (PlannedChange c in plan.Changes)
            if (!Path.GetFullPath(c.Path).StartsWith(mods, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException($"\"{c.Path}\" is outside \"{mods}\".");
        return plan;
    }

    /// <summary>Asks the player, and then Windows if the game's folder is protected.</summary>
    private bool MayChange(FoundGame game, GameTarget target, string question, string text, IReadOnlyList<PlannedChange> changes, IReadOnlyList<string> warnings)
    {
        IReadOnlyList<string>? permission = ModsPermission.IsMissing(target.Files) ? ModsPermission.Request(game) : null;
        if (permission != null) output.WriteLine($"The game's folder is protected, so Windows will ask for your permission. This happens once for each game, and only lets your account write in the {game.Game.ModsFolderName} folder.");
        if (!(Ask?.Invoke(new Question(question, changes, warnings, permission)) ?? confirm(text))) return false;
        if (permission == null) return true;
        if (Ask == null) AskWindows(permission);
        if (ModsPermission.IsMissing(target.Files)) throw new BackendException($"Windows does not let your account write in \"{game.ModsFolder}\". Nothing was changed.", "access-denied");
        return true;
    }

    private List<(string Path, StationPack Pack)> LoadPacks()
    {
        if (!Directory.Exists(StationsFolder)) throw new BackendException($"There is no stations folder at \"{StationsFolder}\". Create it and put your .radiopack files in it, or pass another with --stations.", "no-stations");
        PackFolder folder = PackFolder.Read(StationsFolder);
        if (folder.IsEmpty) throw new BackendException($"There is no {AcrolInfo.PackExtension} file in \"{StationsFolder}\". Make one with: acrol build <folder>. To take ACROL out of the game, run: acrol {Backend.Command} uninstall", "no-stations");
        // One bad pack stops everything: leaving it out would silently remove a station that is already in the game.
        foreach (BrokenPack broken in folder.Broken) output.WriteLine(broken.Message);
        if (folder.Broken.Count > 0) throw new BackendException("Fix or remove these packs first. Nothing was installed.", "broken-packs");
        return folder.Packs;
    }

    private void Build(GameTarget target, int stations, string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string partial = file + ".partial";
        try
        {
            target.Write(partial);
            File.Move(partial, file, overwrite: true);
            output.WriteLine($"Compiled {stations} station(s), {new FileInfo(file).Length / 1048576.0:0.0} MB");
        }
        finally
        {
            File.Delete(partial);
        }
    }
}

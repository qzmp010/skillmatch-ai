using SkillMatch.Cli;

// SkillMatch CLI (D28): migrate, seed, dataset and label tooling. Nothing destructive is implemented here:
// no reset, drop or overwrite of local edits. Run `skillmatch help` for usage.
try
{
    return await Commands.RunAsync(args, Console.Out, Console.Error);
}
catch (CliUsageException ex)
{
    await Console.Error.WriteLineAsync($"error: {ex.Message}");
    await Console.Error.WriteLineAsync("Run `skillmatch help` for usage.");
    return 2;
}

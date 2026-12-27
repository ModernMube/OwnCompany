namespace OwnCompany.Core;

/// <summary>
/// A git repository Bálint may work on, and the one command he may run in it. Without a command he can only write, not try.
/// </summary>
public record CodeProject(string Name, string Path, string Check);

/// <summary>One changed file. Diff is what git prints.</summary>
public record CodeFile(string Path, int Added, int Removed, string Diff);

/// <summary>What Bálint made, as the program sees it. IsCheckOk is null if the check hasn't run on this very version.</summary>
public record CodeWork(string Project, string Branch, List<CodeFile> Files, string Check, bool? IsCheckOk, string CheckOutput);

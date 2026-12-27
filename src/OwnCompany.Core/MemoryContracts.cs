namespace OwnCompany.Core;

/// <summary>How long something stays with us, and who may touch it. The worker's MemoryStore keeps to it, not the prompts.</summary>
public enum MemoryLevel
{
    /// <summary>The owner's rules. Always in every prompt, only the owner can change them, and the old versions are kept.</summary>
    Core,

    /// <summary>Lasting facts and habits. Goes only when the owner says so.</summary>
    LongTerm,

    /// <summary>Goes by itself if nobody needs it.</summary>
    ShortTerm
}

/// <summary>A Guide is how the owner writes letters or code, one for each colleague who needs it.</summary>
public enum MemoryKind { Fact, Preference, Rule, Correction, Guide }

/// <summary>One thing to remember. Scope is a colleague's id, or Global. Uses counts the last 30 days.</summary>
public record MemoryEntry(long Id, MemoryLevel Level, string Scope, MemoryKind Kind, string Text, string Author,
    DateTime Created, DateTime? ExpiresAt, int Uses, DateTime? ArchivedAt, long? Replaces)
{
    public const string Global = "global";
}

/// <summary>A new memory, or a new version of an old one.</summary>
public record MemoryEdit(MemoryLevel Level, string Scope, MemoryKind Kind, string Text);

/// <summary>Where the owner's code is that Bálint should learn from.</summary>
public record CodeFolder(string Path);

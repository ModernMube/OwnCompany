namespace OwnCompany.Relay;

/// <summary>Remembers when the main machine last asked for messages.</summary>
public class MainMachine
{
    private long _lastSeen;

    public void Seen() => Interlocked.Exchange(ref _lastSeen, DateTime.UtcNow.Ticks);

    public bool IsOnline => DateTime.UtcNow.Ticks - Interlocked.Read(ref _lastSeen) < TimeSpan.FromSeconds(45).Ticks;
}

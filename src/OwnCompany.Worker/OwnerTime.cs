using System.Globalization;

namespace OwnCompany.Worker;

/// <summary>Converts between the owner's wall clock and UTC. Agents only ever see the wall clock.</summary>
public class OwnerTime
{
    private readonly TimeZoneInfo _zone;

    public OwnerTime(WorkerOptions options) { _zone = options.Zone; }

    public DateTime ToLocal(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc, _zone);

    public string Show(DateTime? utc) => utc == null ? "-" : ToLocal(utc.Value).ToString("yyyy-MM-dd HH:mm dddd", CultureInfo.InvariantCulture);

    /// <summary>Takes yyyy-MM-ddTHH:mm. An hour skipped by daylight saving moves forward.</summary>
    public DateTime Parse(string local)
    {
        if (!DateTime.TryParseExact(local, "yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime _time))
            throw new ArgumentException($"'{local}' is not in yyyy-MM-ddTHH:mm form");
        return FromLocal(_time);
    }

    public DateTime FromLocal(DateTime local)
        => TimeZoneInfo.ConvertTimeToUtc(_zone.IsInvalidTime(local) ? local.AddHours(1) : local, _zone);
}

namespace OwnCompany.Core;

/// <summary>Where the worker and the app find each other.</summary>
public static class CompanyPaths
{
    public const string SocketName = "worker.sock";

    /// <summary>Goes up when the app starts to need something new from the worker. An older worker gets restarted then.</summary>
    public const int ApiVersion = 13;

    public static string DataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OwnCompany");
}

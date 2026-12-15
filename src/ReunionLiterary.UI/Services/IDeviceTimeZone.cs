namespace ReunionLiterary.UI.Services;

/// <summary>
/// The time zone of the machine the app's window is on. Only the local apps register one (Windows, Android, Linux: the window and
/// the process are on the same device). The web server must not: its own zone is not the viewer's, so it asks the browser instead.
/// </summary>
public interface IDeviceTimeZone
{
    /// <summary>The device's zone.</summary>
    TimeZoneInfo Zone { get; }
}

/// <summary>The operating system's zone, read each time so a change of zone (travel) shows on the next page.</summary>
public sealed class OperatingSystemTimeZone : IDeviceTimeZone
{
    public TimeZoneInfo Zone => TimeZoneInfo.Local;
}

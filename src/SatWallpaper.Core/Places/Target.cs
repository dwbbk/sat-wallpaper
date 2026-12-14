namespace SatWallpaper.Core.Places;

/// <summary>A place chosen for the wallpaper.</summary>
public sealed record Target
{
    public required double Lat { get; init; }
    public required double Lon { get; init; }
    /// <summary>Width of the view in km.</summary>
    public required double ZoomKm { get; init; }
    public required string Theme { get; init; }
    /// <summary>Main title, e.g. "Mount Everest" or "Pułtusk".</summary>
    public required string Name { get; init; }
    /// <summary>Second line, e.g. "Mazowieckie, Poland".</summary>
    public required string Region { get; init; }
    public string CountryCode { get; init; } = "";
    /// <summary>Message for the user when the filter could not be honoured.</summary>
    public string Note { get; init; } = "";
    /// <summary>Raw dataset name (for Wikipedia lookups), and the dataset's sub field (e.g. "8848 m").</summary>
    public string Title { get; init; } = "";
    public string Sub { get; init; } = "";
    /// <summary>cityinfo.txt key for cities.</summary>
    public string RowKey { get; init; } = "";

    /// <summary>One-line caption in the v1 style, for logs, tooltips and history.</summary>
    public string Caption => Region.Length > 0 ? $"{Name}, {Region}" : Name;
    public string MapsUrl => FormattableString.Invariant($"https://www.google.com/maps/@{Lat:F5},{Lon:F5},{Math.Max(500, ZoomKm * 1000):F0}m/data=!3m1!1e3");
}

/// <summary>Address parts from a reverse geocoder.</summary>
public sealed record Address(string CountryCode, string Country, string? Local, string? State);

public interface IGeocoder
{
    /// <returns>null when the point is not in any country (sea) or the service failed.</returns>
    Task<Address?> ReverseAsync(double lat, double lon, string lang, CancellationToken ct);
}

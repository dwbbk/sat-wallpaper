using System.Globalization;

namespace SatWallpaper.Core.Imagery;

public sealed record ImageryResult(byte[] Bytes, string Source, double WidthKm);

public interface IImagerySource
{
    Task<ImageryResult?> GetAsync(double lat, double lon, double widthKm, int width, int height, bool blackMarble, CancellationToken ct);
}

/// <summary>Esri World Imagery (day) and NASA GIBS VIIRS Black Marble (night lights).</summary>
public sealed class ImageryClient(HttpClient http, Action<string>? log = null) : IImagerySource
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public async Task<ImageryResult?> GetAsync(double lat, double lon, double widthKm, int w, int h, bool blackMarble, CancellationToken ct)
    {
        var aspect = (double)w / h;
        if (blackMarble)
        {
            // Black Marble is ~500 m/px: use a wide view so it is not pixelated
            var wkm = 320 + Random.Shared.NextDouble() * 200;
            var dLon = wkm / (111.32 * Math.Max(0.2, Math.Cos(lat * Math.PI / 180)));
            var dLat = wkm / aspect / 111.32;
            var url = string.Format(Inv,
                "https://gibs.earthdata.nasa.gov/wms/epsg4326/best/wms.cgi?SERVICE=WMS&REQUEST=GetMap&VERSION=1.3.0&LAYERS=VIIRS_Black_Marble&STYLES=&CRS=EPSG:4326&BBOX={0:F5},{1:F5},{2:F5},{3:F5}&WIDTH={4}&HEIGHT={5}&FORMAT=image/jpeg",
                lat - dLat / 2, lon - dLon / 2, lat + dLat / 2, lon + dLon / 2, w, h);
            var bm = await FetchAsync(url, 3000, ct);
            if (bm != null) return new ImageryResult(bm, "NASA Black Marble", wkm);
        }
        {
            var wkm = Math.Max(3.0, widthKm);
            var dLon = wkm / (111.32 * Math.Cos(lat * Math.PI / 180));
            var dLat = wkm / aspect / 111.32;
            // Esri export caps the image size; request at most 4096 px wide and let the renderer scale
            var scale = Math.Min(1.0, 4096.0 / Math.Max(w, h));
            var url = string.Format(Inv,
                "https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/export?bbox={0:F6},{1:F6},{2:F6},{3:F6}&bboxSR=4326&imageSR=3857&size={4},{5}&format=jpg&f=image",
                lon - dLon / 2, lat - dLat / 2, lon + dLon / 2, lat + dLat / 2, (int)(w * scale), (int)(h * scale));
            var bytes = await FetchAsync(url, 30_000, ct);
            return bytes == null ? null : new ImageryResult(bytes, "Esri World Imagery", wkm);
        }
    }

    async Task<byte[]?> FetchAsync(string url, int minBytes, CancellationToken ct)
    {
        try
        {
            using var resp = await http.GetAsync(url, ct);
            var ct2 = resp.Content.Headers.ContentType?.MediaType ?? "";
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            if (!resp.IsSuccessStatusCode || !ct2.StartsWith("image/") || bytes.Length < minBytes)
            {
                log?.Invoke($"bad imagery response ({(int)resp.StatusCode}, {ct2}, {bytes.Length} bytes)");
                return null;
            }
            return bytes;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            log?.Invoke("imagery error: " + e.Message);
            return null;
        }
    }
}

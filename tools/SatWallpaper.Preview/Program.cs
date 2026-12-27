// Renders the caption card over a local photo, without any network access.
// Usage: dotnet run --project tools/SatWallpaper.Preview -- <photo.jpg> <out.png> [corner] [lang] [mountain|city] [style]
using SatWallpaper.Core.Info;
using SatWallpaper.Core.Places;
using SatWallpaper.Core.Rendering;
using SkiaSharp;

var photoPath = args.Length > 0 ? args[0] : "docs/wallpaper-gory.jpg";
var outPath = args.Length > 1 ? args[1] : "preview.png";
var corner = args.Length > 2 ? args[2] : "bl";
var lang = args.Length > 3 ? args[3] : "en";
var city = args.Length > 4 && args[4] is "city" or "district";
var district = args.Length > 4 && args[4] == "district";
var style = CardStyles.Get(args.Length > 5 ? args[5] : "orbital");

using var photo = SKBitmap.Decode(photoPath);
var t = district
    ? new Target { Lat = 49.8130, Lon = 19.0230, ZoomKm = 2.2, Theme = "districts", Name = "Osiedle Kopernika", Region = "Bielsko-Biała, Polska", CountryCode = "PL" }
    : city
    ? new Target { Lat = 52.6965, Lon = 21.0789, ZoomKm = 14, Theme = "cities", Name = "Pułtusk", Region = "Masovian Voivodeship, Poland", CountryCode = "PL" }
    : new Target { Lat = 43.5929, Lon = 40.6043, ZoomKm = 16, Theme = "mountains", Name = "Gora Loyub", Region = "Russia", CountryCode = "RU", Sub = "3358 m" };
var facts = city
    ? new PlaceFacts([new("pop", "19,327", "Population"), new("density", "840", "People / km²"), new("area", "23 km²", "Area"), new("time", "21:58", "Local time")], 80, "21:58", "UTC+1",
        "Pułtusk is a town in north-eastern Poland, on the Narew river, about 60 km north of Warsaw.")
    : new PlaceFacts([new("elev", "3,358 m", "Elevation"), new("time", "23:58", "Local time"), new("capital", "Moscow", "Capital")], 3358, "23:58", "UTC+3", "");
using var bmp = OverlayRenderer.Render(photo, t, facts, new RenderOptions
{
    Width = 1920, Height = 1080, WorkArea = new SKRectI(0, 0, 1920, 1032), Corner = corner, Lang = lang, Serial = 412,
    UtcNow = new DateTime(2026, 12, 14, 20, 58, 0, DateTimeKind.Utc), Style = style,
});
File.WriteAllBytes(outPath, OverlayRenderer.EncodePng(bmp));
Console.WriteLine("wrote " + outPath);

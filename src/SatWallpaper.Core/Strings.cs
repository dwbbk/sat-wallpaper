namespace SatWallpaper.Core;

/// <summary>UI and caption strings in English and Polish.</summary>
public static class Strings
{
    static readonly Dictionary<string, (string En, string Pl)> T = new()
    {
        ["today"] = ("today", "dziś"),
        ["countryOfTheHour"] = ("country of the hour", "kraj tej godziny"),
        ["noThemeInCountries"] = ("No places of type '{0}' in {1}. Showing random places there instead.", "Brak miejsc typu '{0}' w: {1}. Pokazuję losowe miejsca z tych krajów."),
        ["noDataForCountries"] = ("No data for {0}. Showing random places from the whole world.", "Brak danych dla: {0}. Pokazuję losowe miejsca ze świata."),
        ["and"] = ("and", "i"),
        ["others"] = ("others", "innych"),
        ["live"] = ("LIVE", "NA ŻYWO"),
        ["night"] = ("NIGHT", "NOC"),
        ["approx"] = ("approx.", "w przybliżeniu"),
        // stat labels (short, shown in small caps under the number)
        ["pop"] = ("Population", "Ludność"),
        ["density"] = ("People / km²", "Os. / km²"),
        ["area"] = ("Area", "Powierzchnia"),
        ["elev"] = ("Elevation", "Wysokość"),
        ["time"] = ("Local time", "Czas lokalny"),
        ["founded"] = ("Founded", "Założone"),
        ["mayor"] = ("Mayor", "Burmistrz"),
        ["capital"] = ("Capital", "Stolica"),
        ["gdp"] = ("GDP per capita", "PKB per capita"),
        ["hdi"] = ("HDI", "HDI"),
        ["homicide"] = ("Homicides / 100k", "Zabójstwa / 100 tys."),
        ["bc"] = ("BC", "p.n.e."),
        // tray
        ["next"] = ("Next place", "Następne miejsce"),
        ["prev"] = ("Previous place", "Poprzednie miejsce"),
        ["hold"] = ("Keep this one", "Zostaw to zdjęcie"),
        ["fav"] = ("Save to favourites ♥", "Zapisz w ulubionych ♥"),
        ["favSaved"] = ("Saved to favourites", "Zapisano w ulubionych"),
        ["favFolder"] = ("Open favourites", "Otwórz ulubione"),
        ["openMaps"] = ("Open in Google Maps", "Otwórz w Mapach Google"),
        ["copyCoords"] = ("Copy coordinates", "Kopiuj współrzędne"),
        ["turnOff"] = ("Turn off (black wallpaper)", "Wyłącz (czarna tapeta)"),
        ["turnOn"] = ("Turn on", "Włącz"),
        ["settings"] = ("Settings…", "Ustawienia…"),
        ["settingsFile"] = ("Edit settings file", "Edytuj plik ustawień"),
        ["openFolder"] = ("Open app folder", "Otwórz folder aplikacji"),
        ["quit"] = ("Quit", "Zakończ"),
        ["loading"] = ("Finding a place…", "Szukam miejsca…"),
        ["off"] = ("Off", "Wyłączona"),
    };

    public static string Get(string lang, string key) =>
        T.TryGetValue(key, out var v) ? (lang == "pl" ? v.Pl : v.En) : key;
}

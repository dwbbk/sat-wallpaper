# Satellite Wallpaper — tapeta satelitarna dla Windows

Co kilkanaście sekund Twoja tapeta zmienia się na **zdjęcie satelitarne losowego miejsca na Ziemi** — lotnisko, wulkan, wyspa, pustynia, miasto, lodowiec — z podpisem (nazwa miejsca, współrzędne), opcjonalną miniaturą mapy świata i kartą z informacjami o miejscu. Wszystko steruje się z małego panelu po polsku.

![Góry](docs/wallpaper-gory.jpg)
![Miasto z kartą informacji](docs/wallpaper-miasto.jpg)

## Najważniejsze funkcje

- **10 rodzajów miejsc** (można zaznaczyć kilka naraz): losowe, zima/śnieg/lód, góry, lotniska, wybrzeża, wyspy, pustynie, miasta, wulkany, lasy, rzeki i jeziora.
- **Filtr kontynentów i krajów** (wiele naraz, z wyszukiwarką, polskie nazwy) oraz suwak minimalnej liczby mieszkańców dla miast (34 tys. miast).
- Zmiana tapety co N sekund (min. 5; domyślnie 20). Następne zdjęcie pobiera się w tle, więc odstępy są równe.
- **Personalizacja** (domyślnie wyłączona): miniatura mapy świata, tryb nocny (przyciemnienie albo nocne światła Ziemi z NASA Black Marble), historia ostatnich 5 minut z linkiem do Map Google, ciekawostka z Wikipedii, harmonogram tygodniowy ("co godzinę inny kraj"), wygląd podpisu (róg, rozmiar, przezroczystość).
- **Karta informacji o miejscu**: ludność, gęstość zaludnienia, powierzchnia, wysokość n.p.m., czas lokalny, rok założenia, burmistrz, stolica kraju, PKB per capita, HDI, zabójstwa (dane na poziomie kraju).
- Skrót do przełączania **tapeta satelitarna ⇄ czarna tapeta**, autostart, opcjonalne skróty klawiszowe: `Ctrl+Alt+→` następne zdjęcie, `Ctrl+Alt+B` włącz/wyłącz, `Ctrl+Alt+P` panel.
- **Wbudowany aktualizator** — nowe wersje instalują się same (można wyłączyć).

## Wersja 2 (w budowie)

Na gałęzi `dotnet-rebuild` powstaje nowa wersja aplikacji: jeden program .NET 8 w zasobniku systemowym zamiast skryptów PowerShell. Nowy wygląd podpisu: karta z efektem matowego szkła, duża nazwa miejsca, współrzędne, pasek najważniejszych liczb i mały globus z aktualną granicą dnia i nocy.

![Podgląd wersji 2](docs/v2-preview-mountain.jpg)

Osiem stylów karty do wyboru w oknie ustawień: Orbita, Północ, Neon, Cyber, Synthwave, Terminal, Prosty (tylko nazwa i kraj) i Minimalny.

![Style karty](docs/v2-styles.jpg)

Okno ustawień (menu w zasobniku → Ustawienia…) ma podgląd na żywo na aktualnym zdjęciu oraz zakładki: Wygląd, Miejsca, Informacje, Czas i noc, Harmonogram, System (autostart, skróty klawiszowe).

Najważniejsze zmiany pod maską:

- jeden proces: następne zdjęcie przygotowuje się w tle, bez uruchamiania nowego PowerShella co kilkanaście sekund; dane są wczytywane raz,
- tryb „losowe miejsce” losuje punkty na lądzie (`pool.txt`), więc wystarcza jedno zapytanie do Nominatim zamiast nawet ośmiu,
- tapeta zapisywana jako PNG (Windows ponownie kompresuje tapety JPEG, co rozmywa tekst),
- polecenia (następne zdjęcie, zmiana ustawień, wyłączenie) działają od razu, bez odpytywania plików,
- te same ustawienia (`config.json`), stan i historia co w wersji 1,
- motyw „Dzielnice i osiedla”: zbliżenia na nazwane dzielnice i osiedla polskich miast (np. Bielsko-Biała: Osiedle Kopernika, Karpackie, Kamienica), z OpenStreetMap przez Overpass API, zapisywane w `districts\` na 30 dni; w ustawieniach można ograniczyć go do wybranych miast; zamiast globusa karta pokazuje mini-mapkę Polski z pinezką (granice województw: GUGiK PRG, przez github.com/ppatrzyk/polska-geojson),
- szablony miejsc: wybór rodzajów miejsc, kontynentów i krajów można zapisać pod nazwą (Ustawienia → Miejsca) i przełączać w menu w zasobniku; zapisywane w `presets.json`. Przy pierwszym uruchomieniu obecny wybór krajów zapisuje się sam jako „Moja selekcja”.

Budowanie i testy (wymaga .NET 8 SDK):

```
dotnet test tests/SatWallpaper.Core.Tests
dotnet publish src/SatWallpaper.App -c Release -r win-x64 -o out
```

`tools/SatWallpaper.Preview` renderuje podpis na dowolnym zdjęciu, bez internetu (przydatne przy zmianach wyglądu).

## Instalacja

1. Pobierz **[SatWallpaper-Setup.exe](https://github.com/dwbbk/sat-wallpaper/releases/latest/download/SatWallpaper-Setup.exe)** (najnowsza wersja z zakładki [Releases](https://github.com/dwbbk/sat-wallpaper/releases)).
2. Uruchom plik. Instalacja jest **per użytkownik, bez praw administratora**, do `%LOCALAPPDATA%\SatWallpaper`.
3. Instalator doda skróty (Menu Start, opcjonalnie pulpit), autostart, uruchomi tapetę i zaproponuje otwarcie panelu.

> **Ostrzeżenie SmartScreen.** Instalator nie jest podpisany certyfikatem (to darmowy projekt hobbystyczny), więc Windows może pokazać niebieskie okno „System Windows ochronił ten komputer”. Kliknij **Więcej informacji**, a potem **Uruchom mimo to**. Kod całej aplikacji jest w tym repozytorium (zwykłe skrypty PowerShell), a instalator budowany jest z niego skryptem `installer/SatWallpaper.iss`.

Wymagania: Windows 10/11 z PowerShellem 5.1 (jest domyślnie) i dostęp do internetu.

## Odinstalowanie

*Ustawienia → Aplikacje → Zainstalowane aplikacje → Satellite Wallpaper → Odinstaluj*. Odinstalowanie przywraca Twoją poprzednią tapetę i usuwa skróty oraz folder aplikacji.

Alternatywnie, z PowerShella:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "$env:LOCALAPPDATA\SatWallpaper\uninstall.ps1"
```

## Aktualizacje

- Przy starcie tapety (nie częściej niż raz na dobę) aplikacja sprawdza w tym repozytorium plik [`latest.json`](latest.json). Jeśli jest nowsza wersja, pobiera zip z [Releases](https://github.com/dwbbk/sat-wallpaper/releases), **sprawdza jego sumę SHA-256**, zatrzymuje tapetę, podmienia pliki programu i uruchamia ją ponownie.
- Twoje ustawienia (`config.json`), stan włączenia, historia i pliki danych zostają nietknięte. Poprzednia wersja jest kopiowana do `app_backup_*` (przechowywane są dwie ostatnie).
- W panelu, na karcie **Główne**, widać numer wersji, przycisk **Sprawdź aktualizacje** i przełącznik **Automatyczne aktualizacje** (domyślnie włączony).
- Aktualizator korzysta wyłącznie z publicznych adresów GitHuba (bez logowania i tokenów). Brak internetu lub limit zapytań są ignorowane (wpis tylko w `log.txt`).

## Prywatność

Aplikacja nie ma telemetrii i nie wysyła nigdzie Twoich danych. Ustawienia, historia i logi leżą tylko w `%LOCALAPPDATA%\SatWallpaper`. Połączenia sieciowe: serwer kafelków Esri (zdjęcia), Nominatim/OpenStreetMap (nazwa miejsca), Open-Meteo (wysokość), Wikipedia/Wikidata (ciekawostki i informacje, tylko gdy włączone), NASA GIBS (tryb nocny Black Marble, tylko gdy włączony) oraz GitHub (sprawdzanie aktualizacji).

## Źródła danych i atrybucja

| Dane | Źródło / licencja |
|---|---|
| Zdjęcia satelitarne | **Esri World Imagery** — © Esri, Maxar, Earthstar Geographics i społeczność GIS. Zdjęcia są pobierane na bieżąco z publicznego serwera Esri, nie są zawarte w repozytorium; używaj zgodnie z [warunkami Esri](https://www.esri.com/en-us/legal/terms/full-master-agreement) (użytek osobisty). |
| Nazwy miejsc (reverse geocoding) | [Nominatim](https://nominatim.org/) / © współautorzy [OpenStreetMap](https://www.openstreetmap.org/copyright) (ODbL), zgodnie z [polityką użycia](https://operations.osmfoundation.org/policies/nominatim/) |
| Wysokość n.p.m. | [Open-Meteo](https://open-meteo.com/) Elevation API (CC BY 4.0) |
| Nocne światła Ziemi | [NASA GIBS](https://earthdata.nasa.gov/gibs) — VIIRS Black Marble (NASA Earth Observatory) |
| Ciekawostki, burmistrzowie, rok założenia | [Wikipedia](https://www.wikipedia.org/) (CC BY-SA) i [Wikidata](https://www.wikidata.org/) (CC0) |
| Miasta, nazwy w różnych językach | [GeoNames](https://www.geonames.org/) (CC BY 4.0) |
| Granice lądów, jeziora, strefy czasowe | [Natural Earth](https://www.naturalearthdata.com/) (domena publiczna) |
| Lotniska | [OurAirports](https://ourairports.com/) (domena publiczna) |
| PKB per capita, zabójstwa (poziom kraju) | [Bank Światowy](https://data.worldbank.org/) (CC BY 4.0) |
| HDI, stolice | [Wikidata](https://www.wikidata.org/) (CC0) |

Pliki w `app/data/` to zbiory przygotowane z powyższych źródeł na potrzeby aplikacji.

## Dla developerów

```
app/         pliki programu (skrypty PowerShell, launcher.vbs, data/, VERSION, config.default.json)
installer/   skrypt Inno Setup (SatWallpaper.iss)
tools/       build.py — buduje zip aplikacji, files.txt i latest.json
latest.json  manifest wersji czytany przez aktualizator
```

Skrypty `.ps1` zawierające polskie znaki muszą być zapisane jako **UTF-8 z BOM** (inaczej Windows PowerShell 5.1 źle je czyta). Instrukcja wydawania nowych wersji: [RELEASING.md](RELEASING.md).

## Licencja

[MIT](LICENSE) — kod aplikacji. Dane i zdjęcia podlegają licencjom ich właścicieli (patrz wyżej).

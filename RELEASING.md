# Wydawanie nowej wersji

1. Zmień `app/VERSION` (np. `1.0.2`) i wprowadź zmiany w `app/`. Pliki `.ps1`: UTF-8 z BOM, końce linii CRLF.
2. `python3 tools/build.py --notes "Co nowego"` — tworzy `dist/SatWallpaper-<wersja>.zip`, `dist/stage/` (z `files.txt`) i `dist/latest.json` (z sumą SHA-256 zipa).
3. Zbuduj instalator (Inno Setup 6):
   `ISCC.exe /DAppVersion=<wersja> /DSourceDir=<repo>\dist\stage /DOutDir=<repo>\dist installer\SatWallpaper.iss`
   → `dist/SatWallpaper-Setup.exe`.
4. Utwórz wydanie `v<wersja>` na GitHubie i dołącz do niego **`SatWallpaper-<wersja>.zip`** oraz **`SatWallpaper-Setup.exe`**:
   `gh release create v<wersja> dist/SatWallpaper-<wersja>.zip dist/SatWallpaper-Setup.exe --title "v<wersja>" --notes "Co nowego"`
5. **Dopiero potem** wrzuć `dist/latest.json` jako `latest.json` w katalogu głównym gałęzi `main` (commit + push). To ten plik widzą aplikacje — gdy się zmieni, aktualizują się w ciągu doby (albo od razu po kliknięciu „Sprawdź aktualizacje”).

Aktualizator akceptuje tylko adresy zaczynające się od `https://github.com/dwbbk/sat-wallpaper/releases/download/` i odrzuca zip, którego SHA-256 nie zgadza się z manifestem.

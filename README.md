# Monolith

**A console-style home screen for Windows, modelled on the look of the current Xbox Series consoles.** Fullscreen, controller-first,
with your Steam, Epic, GOG, Xbox, EA, Ubisoft and Battle.net games in one place.

*Deutsch weiter unten.*

![Home](docs/screenshots/home.png)

| | |
|---|---|
| ![Guide](docs/screenshots/guide.png) | ![My games & apps](docs/screenshots/library.png) |
| ![Store](docs/screenshots/store.png) | ![Game page](docs/screenshots/game-hub.png) |
| ![Profile](docs/screenshots/profile.png) | ![Settings](docs/screenshots/settings.png) |

*Screenshots show the built-in demo profile.*

## Install

Download the setup file from [Releases](https://github.com/nosnz/Monolith/releases/latest) and run it (Windows 10 or 11, 64-bit).
The installer isn't signed, so Windows may show a warning: *More info › Run anyway*. Monolith doesn't update itself; to get a
new version, run the new installer.

## Features

- **Home:** recent games in one row, four cards, groups such as favorites and most played below
- **Guide** (Xbox button): friends, achievements, captures, notifications, profile and power
- **My games & apps** with search, filters and storage use
- **Store, game pages, friends, captures, profiles** with optional passcode, and system settings by controller
- Its own sounds and generated background music
- German and English

## Legal

All rights reserved, see [LICENSE](LICENSE). Monolith is an independent project and is not affiliated with or endorsed by
Microsoft, Xbox or Valve. Game artwork belongs to its respective owners.

---

# Deutsch

Konsolen-Oberfläche für Windows im Stil der aktuellen Xbox-Series-Startseite: Vollbild, komplett mit dem Controller bedienbar.
Eigener Aufbau, eigene Symbole und Töne, Edelstein als Zeichen. Läuft unabhängig von WinCon mit eigenen Daten. Kein Produkt von Microsoft oder Xbox.

## Aufbau

- **Startseite:** Profil und Punkte oben links, Schnellzugriff in der Mitte, Spielreihe mit großer Kachel, vier Karten, darunter Gruppen
- **Guide** (Xbox-Taste): schwebende Karte mit Reitern für Start, Freunde, Erfolge, Aufnahmen, Benachrichtigungen, Profil & System
- **Meine Spiele & Apps:** Steam, Epic, GOG, Xbox, EA, Ubisoft, Battle.net und eigene Programme, mit Suche, Filtern und Speicherplatz links
- **Einstellungen:** Bereiche links, Kacheln in zwei Spalten rechts
- **Profil:** Übersicht, Erfolge und Spiele als Reiter
- **Spielseite, Store, Freunde, Aufnahmen**, Deutsch und Englisch

| Taste | Funktion |
|---|---|
| A / B | Auswählen / Zurück |
| X / Y | Suche / Favorit |
| LB / RB | Reiter und Filter wechseln |
| Menü (☰) | Optionen zur Kachel, sonst Guide |
| Xbox-Taste | Guide; im Spiel: zurück zur Startseite |
| View | Screenshot (halten: Clip) |

Daten liegen in `%APPDATA%\Monolith` und `%LOCALAPPDATA%\Monolith`. Es gibt keine Online-Updates.

## Bauen

```powershell
dotnet publish Monolith.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o out\app
& "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe" installer\Monolith.iss
```

Unsichtbar testen (nach `dotnet build -c Release`): `foto.ps1` macht Bilder aller Bildschirme, `foto.ps1 -Walk` prüft die Bedienung.

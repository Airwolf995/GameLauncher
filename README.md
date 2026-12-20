<p align="center">
  <img src="./Resources/Images/Game-Launcher.png" width="96" height="96" alt="Game-Launcher-Logo">
</p>

<h1 align="center">Game Launcher</h1>

<p align="center"><strong>Deine Spiele. Dein Überblick.</strong><br>Eine gemeinsame Bibliothek für Windows – ohne Konto, ohne Cloud-Speicherung.</p>

<p align="center">
  <a href="https://github.com/Airwolf995/GameLauncher/releases/latest"><img src="https://img.shields.io/github/v/release/Airwolf995/GameLauncher?label=Version" alt="Neueste Version"></a>
  <a href="./LICENSE"><img src="https://img.shields.io/badge/Lizenz-GPLv3-blue.svg" alt="Lizenz: GPL v3"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6" alt="Windows 10 und 11">
  <img src="https://img.shields.io/badge/.NET-10-512BD4" alt=".NET 10">
</p>

<p align="center">
  <a href="https://github.com/Airwolf995/GameLauncher/releases/latest"><strong>Herunterladen</strong></a> ·
  <a href="#funktionen">Funktionen</a> ·
  <a href="#installation">Installation</a> ·
  <a href="https://github.com/Airwolf995/GameLauncher/releases">Versionshinweise</a>
</p>

Game Launcher führt deine Spiele aus Steam, Epic, GOG, Xbox / Game Pass, EA, Ubisoft und Battle.net in einer gemeinsamen Bibliothek zusammen. Er ergänzt Titelbilder und Beschreibungen, erfasst deine Spielzeit und zeigt beim Spielen auf Wunsch ein Overlay mit Hardwarewerten.

Der Launcher ist eine schnelle, native Windows-Anwendung. Bibliothek, Einstellungen, Spielzeiten und eigene Anpassungen bleiben auf deinem Rechner – es gibt weder ein Benutzerkonto noch eine Cloud-Anbindung.

![Spiele aus Steam, GOG, Epic Games und Xbox gemeinsam in der Bibliothek](./docs/images/bibliothek.jpg)

<p align="center"><sub>Eine Bibliothek für deine Plattformen. Mit eigenen Covern, Favoriten und Spielzeiten direkt auf der Karte.</sub></p>

## Ein Blick in den Launcher

<table>
  <tr>
    <td width="50%" align="center" valign="top">
      <a href="./docs/images/spieldetails.jpg"><img src="./docs/images/spieldetails.jpg" height="280" alt="Spieldetails mit Titelbild und Spielzeitverlauf"></a>
      <p><strong>Deine Spiele im Detail</strong><br>Spielinfos, Favoriten und der Verlauf deiner letzten 14 Tage.</p>
    </td>
    <td width="50%" align="center" valign="top">
      <a href="./docs/images/einstellungen.jpg"><img src="./docs/images/einstellungen.jpg" height="280" alt="Einstellungen für Design, Sprache und Bibliotheksansicht"></a>
      <p><strong>So, wie es dir passt</strong><br>Farbdesign, Sprache und Darstellung nach deinen Vorlieben.</p>
    </td>
  </tr>
</table>

---

## Funktionen

### 🎮 Eine Bibliothek für alles
- **Automatische Erkennung** installierter Spiele aus **Steam, Epic Games, GOG, Xbox / Game Pass, EA App, Ubisoft Connect und Battle.net**. Battle.net-Spiele öffnen ihre Seite im Battle.net-Client; gestartet wird dort mit „Spielen“, weil Battle.net keinen offiziellen Direktstart anbietet.
- Unterstützt den neuen Epic Games Launcher und die bisherigen Epic-Manifeste. Nach „Bibliothek aktualisieren“ zeigen die **Scan-Details** Treffer und mögliche Probleme je Plattform.
- **Nicht-Steam-Spiele**, die du in Steam eingetragen hast, erscheinen ebenfalls.
- **Import** weiterer Spiele aus Verknüpfungen im Startmenü und auf dem Desktop.
- **Eigene Einträge** für Programme und Start-Links wie `steam://`, per Dateiauswahl oder Hineinziehen – nachträglich jederzeit **bearbeitbar**, ohne dass Spielzeit oder Favoriten verloren gehen.

### 🗂️ Ordnen und finden
- **Suche**, **Filter** nach Plattform, Favoriten und Schlagwörtern sowie **Sortierung** nach Name, Favoriten, zuletzt gespielt oder Spielzeit.
- **Favoriten**, **eigene Schlagwörter** und **ausgeblendete Spiele** für große Sammlungen.
- **Karten- oder Listenansicht** in drei Größen.
- **Tastaturbedienung** mit Strg+F für die Suche, Tab und Pfeiltasten für die Spielauswahl, Enter zum Starten und Leertaste für die Spieldetails.

### 🖼️ Titelbilder und Details
- Titelbilder aus dem lokalen Steam-Zwischenspeicher und **automatische Querbanner für Spiele anderer Plattformen**, wenn die Zuordnung eindeutig ist. Dafür nutzt der Launcher Store-Bilder, Steam und mit eigenem API-Schlüssel zusätzlich SteamGridDB.
- **Cover-Suche** mit Vorschau über die Steam-Suche, mit eigenem API-Schlüssel zusätzlich über [SteamGridDB](https://www.steamgriddb.com/).
- **Eigene Bilddateien** beim Hinzufügen oder Bearbeiten auswählen; eigene Cover haben Vorrang. Bereits geladene Online-Bilder bleiben nach einem Neustart auch **offline** verfügbar.
- **Detailansicht** mit Beschreibung, Entwickler, Publisher, Erscheinungsdatum und Genres.

### ⏱️ Spielzeit
- Erfasst die **Spielzeit automatisch** anhand der laufenden Prozesse – egal, ob du das Spiel über den Launcher oder anderswo startest.
- Zeigt die **Gesamtspielzeit** direkt auf der Karte, den Zeitpunkt der letzten Sitzung in der Detailansicht.
- **Verlauf der letzten 14 Tage** als Säulendiagramm in der Detailansicht, mit der Summe der letzten 7 und 14 Tage.
- **Spielzeitübersicht** im Drei-Punkte-Menü mit Gesamtzeit und den fünf meistgespielten Titeln der letzten 7 oder 14 Tage.
- Programme, die fälschlich als Spiel zählen würden, lassen sich **ausschließen**.

### 📊 Overlay
- Per **Tastenkürzel** (Standard: `Alt` + `G`) einblendbar, auch während des Spielens.
- Zeigt **CPU** und **GPU** mit Temperatur und Auslastung, **RAM** und **VRAM** mit Belegung, dazu Uhrzeit, laufendes Spiel und **Sitzungsdauer**.

### ⚙️ Komfort
- **Deutsch und Englisch**, neun **Farbdesigns**, eigenes Hintergrundbild und einstellbare Schriftgröße.
- **Autostart**, Minimieren in den **Infobereich** und wahlweise Minimieren oder Schließen beim Spielstart.
- **Sicherung**: Spielzeiten, Favoriten, Schlagwörter und eigene Einträge in eine Datei sichern und auf demselben oder einem anderen Rechner wieder einspielen.
- **Update-Prüfung** mit Kontrolle der Prüfsumme vor der Installation.
- **Einrichtungsassistent** beim ersten Start, der die Spielbibliotheken selbst sucht.
- **Erneut starten** holt das bereits laufende Launcher-Fenster nach vorn, auch aus dem Infobereich.

---

## Installation

1. Die **[.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)** installieren, falls noch nicht vorhanden. Der Launcher bringt sie nicht selbst mit und startet ohne sie nicht.
2. Den Installer `GameLauncher_Setup_<Version>.exe` aus dem **[neuesten Release](https://github.com/Airwolf995/GameLauncher/releases/latest)** herunterladen und ausführen.
3. Beim ersten Start führt der Einrichtungsassistent durch Sprache, Spielbibliotheken und Aussehen.

Neue Versionen meldet der Launcher selbst und installiert sie auf Wunsch.

### Einstellungen und Sicherungen

**Sicherung speichern** exportiert dein Profil einschließlich Spielzeit, Favoriten und eigener Einträge als eine JSON-Datei. **Sicherung einspielen** ersetzt den Profilstand und startet den Launcher neu. Eigene Bilddateien sind separat zu sichern. Für die Rückkehr zur vorherigen Version exportiere zuerst eine vollständige Sicherung und spiele sie dort ein.

Das laufende Profil liegt ab Version 2.5.0 in `Dokumente\GameLauncher\game_launcher_config.db`. Beim erstmaligen Umstieg von 2.4.8 übernimmt der Launcher die bisherige JSON-Datei automatisch; sie bleibt als `game_launcher_config.json.vor-sqlite.bak` erhalten. Ohne bisheriges Profil beginnt die Einrichtung mit einem neuen SQLite-Profil.

**Wenn bereits eine Datenbank existiert, wird diese verwendet.** Eine danebenliegende JSON-Datei wird nicht erneut übernommen. Falls du nach einem Test von 2.5.0 wieder 2.4.8 benutzt hast, sichere vor dem erneuten Wechsel den aktuellen Stand im alten Launcher und spiele diese Sicherung anschließend im neuen Launcher ein. So gehen die zwischenzeitlichen Änderungen und Spielzeiten nicht verloren.

Falls der Launcher wegen einer beschädigten oder fehlenden Datenbank nicht startet, schließe ihn und verschiebe die Datenbank, eventuell vorhandene Journaldateien und die alte Migrationssicherung gemeinsam in einen separaten Ordner. Kopiere eine vollständige JSON-Sicherung unter dem Namen `game_launcher_config.json` in den Profilordner. Der nächste Start übernimmt diesen Stand erneut.

### Temperaturen im Overlay

Für die **CPU-Temperatur** und weitere Sensorwerte kann der Launcher den lokalen Webserver von **[LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases/tag/v0.9.6)** verwenden (geprüft mit Version 0.9.6):

1. LibreHardwareMonitor **als Administrator** starten.
2. Unter **Options → Remote Web Server → Run** den Webserver einschalten (Port `8085`).

Ob die Verbindung steht, zeigen die Einstellungen unter **Overlay → Sensorwerte**. Auslastung und Speicher kommen üblicherweise aus Windows. Für die Temperatur einer ausgewählten NVIDIA-Grafikkarte verwendet der Launcher direkt den NVIDIA-Treiber; dafür ist LibreHardwareMonitor nicht erforderlich. Ohne passende Temperaturquelle bleibt der jeweilige Temperaturwert nicht verfügbar.

Bei mehreren Grafikadaptern verwendet das Overlay die Karte mit dem größten dedizierten Videospeicher. Alle GPU-Werte beziehen sich auf diesen Adapter. Die [Anleitung zum Multi-GPU-Test](./docs/hardware-monitoring-multi-gpu.md) beschreibt, wie sich die Zuordnung prüfen lässt.

---

## Datenschutz

Profil, eigene Bilder, Symbole, Steam-Spieldetails und Protokolle liegen unter `Dokumente\GameLauncher`. Der Cache für heruntergeladene Bilder und automatische Bildzuordnungen liegt unter `%LOCALAPPDATA%\GameLauncher\ArtworkCache`.

Verbindungen nach außen gibt es für die Update-Prüfung (GitHub), Titelbilder und Spieldetails sowie die manuelle und automatische Coversuche. Bei der automatischen Suche können auch Namen von Nicht-Steam-Spielen an die Steam-Shop-Suche übermittelt werden. Mit eigenem Schlüssel wird zusätzlich SteamGridDB verwendet; vorhandene Store-Bilder werden von den jeweiligen Bildservern geladen. Einzelheiten stehen in der [Datenschutzerklärung](./PRIVACY.md).

---

## Entwicklung

Voraussetzungen: Windows 10/11 und das **.NET 10 SDK** (festgelegt in [`global.json`](./global.json)).

```powershell
dotnet build .\GameLauncher.csproj -c Debug
dotnet test .\GameLauncher.Tests\GameLauncher.Tests.csproj
```

Hinweise zu Aufbau, Konventionen und Arbeitsablauf stehen in [CONTRIBUTING.md](./CONTRIBUTING.md) und [AGENTS.md](./AGENTS.md).

### Release bauen

```powershell
.\build-release.ps1
```

Das Skript erzeugt einen sauberen Publish in `publish\win-x64` und legt Lizenz-, Copyright-, Drittanbieter- und Datenschutzdateien dazu. Anschließend baut [Inno Setup](https://jrsoftware.org/isinfo.php) mit [`installer.iss`](./installer.iss) daraus den Installer in `installer_output`; Version und Dateien liest das Skript aus dem Publish-Ordner.

---

## Weitere Dokumente

- [Datenschutz](./PRIVACY.md)
- [Mitarbeit](./CONTRIBUTING.md)
- [Sicherheit](./SECURITY.md)
- [Drittanbieter-Hinweise](./THIRD-PARTY-NOTICES.txt)

## Lizenz

Game Launcher ist freie Software unter der [GNU General Public License, Version 3](./LICENSE). Die projektspezifischen Copyright- und Lizenzhinweise stehen in der [COPYRIGHT.txt](./COPYRIGHT.txt).

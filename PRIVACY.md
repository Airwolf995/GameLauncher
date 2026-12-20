# Datenschutzerklärung (Privacy Policy)

Diese Datenschutzerklärung erklärt, welche Daten beim Nutzen des Game Launchers verarbeitet werden.

## 1. Lokale Datenverarbeitung
Der Game Launcher arbeitet grundsätzlich lokal auf deinem Rechner und benötigt kein Benutzerkonto. Profil- und Spielzeitdateien werden **nicht an den Entwickler übertragen**. Für Titelbilder, Spieldetails, Coversuche und Updates gibt es die in Abschnitt 3 beschriebenen Verbindungen zu Drittanbietern; dabei können einzelne Spielnamen oder Spielkennungen übermittelt werden.

- **Spiele-Scan:** Die Anwendung liest lokal die Installationsdaten von Steam (einschließlich der dort eingetragenen Nicht-Steam-Spiele), Epic Games, GOG Galaxy, Xbox / Game Pass, EA App, Ubisoft Connect und Battle.net, um deine Bibliothek anzuzeigen. Beim Import werden außerdem die Verknüpfungen im Startmenü und auf dem Desktop gelesen.
- **Konfiguration:** Einstellungen, Favoriten, Schlagwörter, ausgeblendete Spiele, eigene Einträge und Spielzeiten werden ab Version 2.5.0 in einer SQLite-Datenbank gespeichert (`Dokumente\GameLauncher\game_launcher_config.db`). Beim erstmaligen Umstieg bleibt das bisherige JSON-Profil als `game_launcher_config.json.vor-sqlite.bak` im selben Ordner erhalten.
- **Bilder und Zwischenspeicher:** Eigene Bilder, aus Programmdateien gelesene Symbole und Steam-Spieldetails liegen unter `Dokumente\GameLauncher`. Heruntergeladene Bilder und Zuordnungen der automatischen Coversuche werden unter `%LOCALAPPDATA%\GameLauncher\ArtworkCache` gespeichert. Der Bild-Cache ist auf 256 MiB begrenzt; länger ungenutzte Bilder werden bei Bedarf entfernt. Bildzuordnungen und Vermerke über nicht verfügbare Bilder liegen ebenfalls in diesem Cache-Ordner.
- **Protokolle:** Zur Fehlersuche schreibt die Anwendung Protokolldateien nach `Dokumente\GameLauncher\Logs`. Sie enthalten unter anderem Namen und Pfade erkannter Spiele sowie Fehlermeldungen. Es werden nur die vier neuesten Protokolle aufbewahrt; sie verlassen deinen Rechner nicht.
- **SteamGridDB-API-Schlüssel:** Trägst du einen eigenen Schlüssel ein, wird er mit der Windows-Datenschutz-API (DPAPI) für dein Benutzerkonto verschlüsselt in der Konfiguration abgelegt.
- **Sicherung:** Die Funktion „Sicherung“ exportiert dein Profil als JSON-Datei an den von dir gewählten Speicherort. Eigene Bilddateien werden nicht eingebettet. Beim Einspielen wird der bisherige Profilstand zusätzlich als JSON-Datei neben der Datenbank gesichert; die Anwendung startet danach neu. Der Zeitpunkt der letzten manuellen Sicherung wird lokal in der Datenbank gespeichert.
- **Autostart:** Aktivierst du „Mit Windows starten“, trägt die Anwendung sich unter deinem Benutzerkonto in den Windows-Autostart ein (`HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Run`). Beim Deaktivieren wird der Eintrag wieder entfernt.

## 2. Spielzeiterfassung
Die Erfassung der Spielzeit erfolgt rein lokal. Dazu prüft die Anwendung in regelmäßigen Abständen die Namen und Programmpfade der laufenden Prozesse und gleicht sie mit deiner Bibliothek ab. Gespeichert werden nur die Spielzeit je Spiel, die Spielzeit je Spiel und Tag für die letzten 14 Tage (für den Verlauf in der Detailansicht; ältere Tage werden automatisch gelöscht) und der Zeitpunkt der letzten Sitzung. Prozesse, die du unter „Ignorierte Programme“ einträgst, werden dabei übergangen. Diese Daten verlassen niemals deinen PC.

## 3. Externe Verbindungen & Dienste
Um bestimmte Funktionen bereitzustellen, kommuniziert die Anwendung mit den Servern von Drittanbietern. Bei jeder dieser Verbindungen wird technisch bedingt deine IP-Adresse an den jeweiligen Anbieter übertragen.

### a) GitHub (Update-Prüfung und Update-Download)
Die Anwendung fragt beim Start – sofern „Automatisch nach Updates suchen“ aktiviert ist – oder auf Knopfdruck über die GitHub-API ab, ob eine neue Version verfügbar ist. Entscheidest du dich für ein Update, wird der Installer von GitHub heruntergeladen.
- **Dienstanbieter:** GitHub Inc., USA.
- **Zweck:** Bereitstellung von Software-Updates.

### b) Steam / Valve (Titelbilder, Spieldetails und Cover-Suche)
- **Spieldetails:** Für Steam-Spiele ruft die Anwendung Beschreibung, Entwickler, Publisher, Genres und Erscheinungsdatum über die öffentliche Steam-Shop-Schnittstelle ab. Übertragen werden dabei die Steam-Kennung des Spiels und die eingestellte Sprache.
- **Titelbilder:** Liegt für ein Steam-Spiel kein Titelbild im lokalen Steam-Zwischenspeicher, lädt die Anwendung es aus dem Steam-Bildspeicher (`cdn.cloudflare.steamstatic.com`) nach, sofern es noch nicht im eigenen Bild-Cache liegt. Dieser Bildspeicher wird über das Content Delivery Network von Cloudflare ausgeliefert. Für eindeutig zugeordnete Nicht-Steam-Spiele können ebenfalls Bilder aus diesem Bildspeicher geladen werden.
- **Manuelle Cover-Suche:** Nutzt du „Cover suchen“, wird der eingegebene Spielname an die Steam-Shop-Suche gesendet – auch ohne SteamGridDB-Schlüssel.
- **Automatische Cover-Suche:** Nach dem Laden der Bibliothek sucht die Anwendung bei Bedarf nach passenden Bannern für Nicht-Steam-Spiele ohne eigenes Cover. Dazu können der Spielname oder eine alternative Titelbezeichnung an die Steam-Shop-Suche übermittelt werden. Das gilt auch für selbst hinzugefügte Spiele, die bislang kein eigenes Cover besitzen. Bereits gespeicherte Zuordnungen werden wiederverwendet; erfolgreiche Zuordnungen werden nach 14 Tagen, erfolglose Suchen nach einem Tag erneut geprüft.
- **Dienstanbieter:** Valve Corporation, USA; für den Bildspeicher zusätzlich Cloudflare, Inc., USA.
- **Zweck:** Anzeige von Titelbildern und Spieldetails in der Bibliothek.

### c) SteamGridDB (manuelle und automatische Cover-Suche)
Nur wenn du einen eigenen API-Schlüssel hinterlegt hast, verwendet die Anwendung zusätzlich SteamGridDB. Bei der manuellen Suche werden der eingegebene Spielname und dein API-Schlüssel übermittelt. Bei der automatischen Suche werden bekannte Spielkennungen oder Spielnamen beziehungsweise alternative Titelbezeichnungen sowie dein API-Schlüssel an SteamGridDB gesendet. Gefundene Bilder werden von den angegebenen Bildservern geladen und lokal zwischengespeichert.
- **Dienstanbieter:** SteamGridDB.
- **Zweck:** Abrufen von Cover-Bildern für deine Bibliothek.

### d) Store-Bildserver (automatische Titelbilder)
Enthalten lokal gelesene Installationsdaten bereits eine Bildadresse, kann die Anwendung das Bild direkt vom dort angegebenen Server laden. Das betrifft insbesondere den lokalen Katalog des neuen Epic Games Launchers. Dabei erhält der Bildanbieter die angefragte Bildadresse und technisch bedingt deine IP-Adresse; der Launcher lädt keine Profil- oder Spielzeitdateien hoch. Das Bild wird anschließend lokal zwischengespeichert.

### e) LibreHardwareMonitor (lokal, Sensorwerte)
Für CPU-Temperaturen und weitere Sensorwerte im Overlay fragt die Anwendung den Webserver einer auf deinem Rechner laufenden LibreHardwareMonitor-Installation ab (`http://localhost:8085`). Diese Verbindung verlässt deinen Rechner nicht. Läuft LibreHardwareMonitor nicht, schlägt die Abfrage lediglich fehl. Die Temperatur einer ausgewählten NVIDIA-Grafikkarte wird lokal über die NVML-Schnittstelle des installierten NVIDIA-Treibers gelesen; dabei entsteht keine Netzwerkverbindung.

## 4. Links im Programm
Einige Knöpfe und die Versionshinweise im Updatefenster öffnen Webseiten, etwa die Projektseite auf GitHub oder die Downloadseite von LibreHardwareMonitor. Diese Seiten werden in deinem Standardbrowser geöffnet; dort gelten die Datenschutzbestimmungen der jeweiligen Anbieter.

## 5. Hosting & Quellcode
Dieses Projekt wird über GitHub bereitgestellt. Installationsdateien und Quellcode können über GitHub gehostet oder verteilt werden. Informationen zur Datenerhebung durch GitHub findest du im [GitHub Privacy Statement](https://docs.github.com/en/site-policy/privacy-policies/github-privacy-statement).


---
*Stand: 20. Dezember 2026*

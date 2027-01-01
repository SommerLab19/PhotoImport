# PhotoImport by Cosmo

Kopiert Fotos und Videos per USB vom iPhone oder Android-Handy auf einen Windows-PC schnell und einfach: ab einem wählbaren Datum, mit Vorschau und sauber nach Aufnahmezeit benannt. Vom Handy wird nur gelesen, dort wird nichts geändert oder gelöscht. Alles bleibt auf deinem PC, das Programm überträgt nichts ins Internet.

*English: PhotoImport copies photos and videos from an iPhone or Android phone to a Windows PC via USB. [Read this page in English](README.en.md).*

![PhotoImport im Design Hell mit geladener Vorschau](docs/hell.png)

## Warum es PhotoImport gibt

Ich fand es immer nervig, Fotos vom Handy auf den PC zu importieren. Also habe ich mir ein Programm dafür gebaut: schnörkellos, schnell, einfach und mit automatischer Sortierung. Weil es mir die Arbeit so erleichtert, möchte ich es gerne teilen und allen zur Verfügung stellen.

## Voraussetzungen

- Windows 10 oder 11, 64 Bit. Getestet ist es bisher nur mit Windows 11 und einem einzigen iPhone. **Android ist neu und noch mit keinem echten Handy erprobt, nur mit einem simulierten und mit Dateien aus einem Android-Emulator.**
- Ein USB-Kabel. iTunes ist nicht nötig, Windows bringt alles Übrige mit.
- Für die große Ansicht von HEIC-Fotos eventuell die „HEIF-Bilderweiterungen“ aus dem Microsoft Store. Der Import klappt auch ohne.

Die Oberfläche gibt es auf Deutsch und Englisch. Beim ersten Start richtet sie sich nach der Sprache von Windows, umschalten lässt sie sich oben rechts.

## Installation

1. Unter [Releases](../../releases) die Datei `PhotoImport-….zip` herunterladen und **ganz entpacken**. `PhotoImport.exe` braucht den Ordner `assets` daneben.
2. `PhotoImport.exe` starten.

Das Programm ist nicht signiert, deshalb warnt Windows beim ersten Start wahrscheinlich („Der Computer wurde durch Windows geschützt“). Über „Weitere Informationen“ und „Trotzdem ausführen“ geht es weiter. Wer das nicht möchte, kann die exe aus dem Quellcode selbst bauen, siehe unten.

Deinstallieren: den Ordner löschen, dazu `%APPDATA%\PhotoImport` mit den Einstellungen.

## Einmalig am iPhone

- Einstellungen > Apps > Fotos > „Auf Mac oder PC übertragen“: **Originale beibehalten**
- Ist bei iCloud-Fotos „iPhone-Speicher optimieren“ aktiv, liegen manche Originale nur in iCloud. Diese kommen per USB nicht (vollständig) an. Abhilfe: „Laden und Originale behalten“.

## Android

- Nach dem Anstecken das Handy entsperren und in den Benachrichtigungen USB auf **„Dateiübertragung“** (auch „Dateien übertragen“ oder „MTP“) stellen. Vorher sieht Windows das Handy meist gar nicht.
- Durchsucht werden `DCIM`, `Pictures` und `Movies`, auch auf einer SD-Karte. Bilder, die nur in App-Ordnern liegen (zum Beispiel von WhatsApp), sind nicht dabei.
- Papierkorb und versteckte Ordner werden ausgelassen.

## Benutzung

1. Handy per USB anschließen und entsperren. iPhone: „Vertrauen“ antippen. Android: „Dateiübertragung“ wählen. Es erscheint von selbst, und Cosmo meldet sich, sobald es entsperrt ist.
2. Zielordner und Zeitraum wählen. Beim Startdatum helfen zwei Knöpfe:
   - „Seit letztem Import“: Tag des neuesten Fotos, das dieses Programm schon in den Zielordner gebracht hat.
   - „Ab neuestem Foto“: Aufnahmetag des neuesten Fotos in deiner Sammlung, egal wie es dorthin kam.

   **Sammlung** ist der Ordner mit deinen bisherigen Fotos. Er wird nur für „Ab neuestem Foto“ gebraucht und dabei nur gelesen. Kopiert wird immer in den Zielordner. Ohne Sammlung wählst du das Datum einfach selbst.
3. „Vorschau laden“, Unerwünschtes abwählen und importieren. Ein Klick auf eine Tagesüberschrift wählt den ganzen Tag ab oder an. Oder ohne Vorschau direkt „Alles ab … importieren“: Das kopiert nicht das ganze Handy, sondern nur den gewählten Zeitraum. Er steht auf dem Knopf.

Änderst du bei geladener Vorschau etwas, das nicht mehr zu ihr passt (Gerät, Zielordner, Zeitraum, Videos, bearbeitete Fotos oder die Sprache), fragt das Programm nach, bevor es sie verwirft. „Vorschau behalten“ nimmt die Änderung zurück.

**Mehrere Handys:** Nimm für jedes einen eigenen Zielordner. „Seit letztem Import“ richtet sich nach dem neuesten Foto im Zielordner, sonst könnten Fotos des anderen Handys übersehen werden. Aus demselben Grund passt „Ab neuestem Foto“ nur, wenn die Sammlung von einem einzigen Handy stammt.

**Wichtig:** Lösche Fotos erst vom Handy, wenn du die Kopien am PC geprüft und zusätzlich gesichert hast. Achte unten im Protokoll auf rote Meldungen: Einzelne Dateien gibt ein Handy manchmal per USB nicht heraus, sie fehlen dann im Import.

Große Ansicht: Doppelklick, Lupe oder Eingabetaste auf einem Bild. Pfeiltasten blättern, die Leertaste wählt Fotos ab oder hält Videos an, Esc schließt.

Das Symbol in der Taskleiste zeigt den Fortschritt. Bei Fehlern bleibt es rot, bis du das Fenster öffnest.

Oben rechts lassen sich einstellen:

- Design: Wie Windows, Hell, Dunkel, Kosmos, Wald, Sand oder Beere
- Cosmo: lebhaft, ruhig (er steht still und wechselt nur die Pose) oder aus. Seine Hinweise bleiben auch dann als Textzeile sichtbar. Sind in Windows die Animationseffekte ausgeschaltet, ist Cosmo immer ruhig.
- Sprache: Deutsch oder Englisch. Das Fenster öffnet sich dabei neu.

![PhotoImport im Design Kosmos](docs/kosmos.png)

Ansicht „Sachlich“, ohne Cosmo:

![PhotoImport in der Ansicht Sachlich](docs/sachlich.png)

Alle Einstellungen außer dem Enddatum merkt sich das Programm in `%APPDATA%\PhotoImport\settings.json`.

## Optionen

| Option | Standard | Wirkung |
| --- | --- | --- |
| In Monatsordner sortieren | an | Ablage in `2026-12`, sonst alles in einem Ordner |
| Videos mitkopieren | an | normale Videos |
| Zielordner nach dem Import öffnen | aus | zeigt den Ordner im Explorer, sobald ein Import fertig ist und neue Dateien gebracht hat |
| Kurze Videos von Live Photos mitkopieren | aus | der kurze Clip zu einem Live Photo |
| Ansicht | Klassisch | „Sachlich“ zeigt die Einstellungen links und die Fotos rechts, mit neutralen Hinweisen und ohne Cosmo. Der Wechsel geht jederzeit, eine geladene Vorschau bleibt erhalten. Die Farben gelten in beiden Ansichten. |
| Bearbeitete Fotos | Original und neue Fassung | „Nur die neue Fassung“ lässt das Original (`IMG_1234`) weg, wenn es `IMG_E1234` gibt (Google Fotos: `IMG_20261205_183010~2`). „Nur das Original“ lässt umgekehrt die Bearbeitung weg. Gibt es nur eine der beiden Fassungen, kommt sie immer mit. Das gilt auch für Videos. Liegt im Zielordner schon die jeweils andere Fassung, weist Cosmo in der Vorschau darauf hin, und die Bilder tragen den Vermerk „bearbeitet da“ oder „Original da“. |

## Verhalten

- Dateinamen beginnen mit der Aufnahmezeit, z. B. `2026-12-01_14-03-22_IMG_1234.HEIC`. Nach Name sortiert ist jeder Ordner chronologisch.
- Das Aufnahmedatum kommt aus den Metadaten, sonst gilt das Dateidatum des Handys. Fehlt auch das, zählt ein Datum im Dateinamen (`IMG_20261205_183010.jpg`).
- Unterstützt werden HEIC, JPG, PNG, DNG, GIF, WebP, AVIF und TIFF sowie MOV, MP4, M4V und 3GP. Andere Formate, etwa Kamera-RAW wie CR3 oder ARW, übergeht das Programm ohne Meldung.
- Reicht der Platz im Ziel nicht, bricht der Import ab, bevor etwas kopiert wird.
- `PhotoImport-Protokoll.txt` im Zielordner merkt sich, was schon importiert wurde. Am PC gelöschte Fotos kommen deshalb nicht wieder. Protokoll löschen = alles neu prüfen. Die Datei heißt in beiden Sprachen gleich.
- Hat die Sammlung Jahresordner (`2026`), zählt der neueste davon, in dem Fotos liegen, samt Unterordnern. Andere Ordner daneben bleiben außen vor. Bilder ohne Aufnahmedatum (etwa aus WhatsApp) zählen nicht. Die Sammlung wird nur gelesen.
- Der Tag des neuesten Fotos wird mit durchsucht. Was davon schon in der Sammlung liegt, erkennt das Programm nicht, nur was im Zielordner ist.
- Ob die andere Fassung eines Fotos schon da ist, erkennt das Programm an der Nummer im Dateinamen und am Tag. Es sieht dafür im Zielordner und in seinen Monatsordnern nach, nicht in anderen Unterordnern.
- Ein Video zählt als Live-Photo-Video, wenn es ein Foto mit gleicher Nummer gibt, das höchstens 10 Sekunden entfernt aufgenommen wurde.
- Beim ersten Öffnen eines Monatsordners braucht das iPhone etwa 50 ms je Datei, danach geht es fast sofort. Ordner außerhalb des Zeitraums werden übersprungen.
- Fürs Enddatum zählt der ganze letzte Tag. Ist es leer, gilt „bis heute“.
- Für die große Ansicht kopiert das Programm sichtbare Fotos schon vorab in den Temp-Ordner (höchstens etwa 1 GB) und löscht sie beim Schließen. Videos werden erst beim Öffnen geladen, große brauchen einige Sekunden.
- Einen Zielordner, den es noch nicht gibt, legt der Import selbst an. Unter dem Feld erscheint dann ein Hinweis.
- Sichtbare Vorschaubilder lädt das Programm zuerst. Hochkant-Fotos erscheinen kurz quer, bis ihre Drehung gelesen ist.
- Kabel nicht während des Kopierens ziehen. Antwortet das iPhone danach falsch, hilft: abstecken, wieder anstecken, erneut starten. Dateien mit falscher Größe übernimmt das Programm nie.
- Einzelne Dateien gibt das iPhone per USB nicht heraus: Windows sieht sie ohne Namen, und auch ein direkter Lesebefehl liefert keinen Inhalt (geprüft an fünf MP4-Videos ohne Datum). Das Programm nennt die Anzahl im Protokollfeld. Abhilfe: Datei auf iCloud.com herunterladen, oder am iPhone öffnen, duplizieren und erneut importieren (nicht getestet).

## Für Entwickler

- `PhotoImport.exe`: das fertige Programm, übersetzt aus den `.cs`-Dateien und `PhotoImport.xaml`. Nach Änderungen daran `Erstellen.ps1` ausführen, es genügt der Compiler von Windows. PowerShell wird nur zum Bauen und Testen gebraucht.
- `Erstellen.ps1 -Zip`: packt zusätzlich das Paket zum Weitergeben nach `dist`. Die Versionsnummer steht oben im Skript.
- `PhotoImport starten.cmd`: startet nur die exe, für ältere Verknüpfungen
- `PhotoImport.Start.cs`: Programmstart, höchstens ein Fenster
- `PhotoImport.Core.cs`: Suche und Import ohne GUI, Einstellungen, Sprache. Alle Texte stehen zweisprachig an Ort und Stelle: `T("deutsch", "englisch")`, in der XAML-Datei `"deutsch|englisch"`.
- `PhotoImport.Window.cs`: Ablauf des Fensters und Farben der Designs
- `PhotoImport.Preview.cs`: Hintergrund-Thread mit der Verbindung zum Gerät, Bilder für Vorschau und große Ansicht
- `PhotoImport.xaml`: Aufbau und Aussehen des Fensters
- `PhotoImport.Ui.cs`: Fotogitter und Cosmo-Animation
- `PhotoImport.Native.cs`: direkter Zugriff auf das Handy (nur lesend) und Ordnerdialog
- `tests/Core.Tests.ps1`: Tests der fertigen exe, ein lokaler Ordner spielt das Handy
- `tests/Phone.Tests.ps1`: Tests des Gerätezugriffs gegen ein simuliertes Android-Handy und iPhone (`SimulatedPhone.cs`)
- `tests/Programm.ps1`: kurze Namen für die Tests

Ohne Handy ausprobieren: `PhotoImport.exe -SourceFolder C:\Testbilder`

## Fehler melden

Unter [Issues](../../issues), am besten mit Windows-Version, Handymodell, Programmversion (Rechtsklick auf `PhotoImport.exe` > Eigenschaften > Details) und den roten Meldungen aus dem Protokollfeld. Issues sind öffentlich: bitte keine privaten Fotos oder Ordnernamen mitschicken.

Was sich geändert hat, steht in [CHANGELOG.md](CHANGELOG.md).

## Lizenz

Made by SommerLab19.

Der Code steht unter der [MIT-Lizenz](LICENSE). Cosmo ist das Maskottchen des Projekts. Die Bilder in `assets/cosmo` sind mit Unterstützung von KI entstanden und von der MIT-Lizenz ausgenommen: Sie dürfen unverändert zusammen mit PhotoImport weitergegeben, aber nicht für andere Projekte verwendet werden.

PhotoImport ist ein privates Projekt und steht in keiner Verbindung zu Apple oder Google. iPhone, iCloud und iTunes sind Marken von Apple Inc., Android ist eine Marke von Google LLC.

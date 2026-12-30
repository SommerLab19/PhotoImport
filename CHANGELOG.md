# Änderungen

## 1.2.0

- Bearbeitete Fotos: Auswahl zwischen beiden Fassungen, nur der neuen oder nur dem Original (bisher ein Häkchen, die Einstellung wird übernommen)
- Oberfläche komplett auf Englisch, umschaltbar oben rechts. Ohne eigene Wahl gilt die Sprache von Windows.
- Cosmo lässt sich beruhigen oder ausschalten, seine Hinweise bleiben sichtbar
- Der Knopf „Alles importieren“ nennt jetzt den Zeitraum, zum Beispiel „Alles ab 01.12.2026 importieren“
- Rückfrage, bevor eine geänderte Einstellung oder der Sprachwechsel eine geladene Vorschau verwirft. Die Änderung lässt sich dabei zurücknehmen.
- Cosmo weist darauf hin, wenn im Zielordner schon die andere Fassung (Original oder bearbeitet) eines Fotos liegt
- Behoben: Wer nach „… ausgewählte importieren“ sofort eine Einstellung änderte, konnte versehentlich alles importieren
- Behoben: Nach einem Fehler am Zielordner luden keine Vorschaubilder mehr, und die große Ansicht ging nicht auf
- Behoben: Beim Gerätewechsel mit den Pfeiltasten blieb die Vorschau des anderen Geräts stehen
- Englische Anleitung in `README.en.md`

*English: choose which version of edited photos to copy, complete English interface, calmer or no Cosmo, the import button names the chosen period, a question before a loaded preview is discarded, and a hint if the destination already has the other version of a photo.*

## 1.1.0

- PhotoImport ist jetzt ein fertig übersetztes Programm. Bisher startete die exe PowerShell-Skripte, was manche Virenscanner womöglich für verdächtig halten.
- Startet schneller und braucht weniger Arbeitsspeicher
- Bedienung, Dateinamen, Protokoll und Einstellungen bleiben gleich
- Aus dem Paket fallen `PhotoImport.ps1`, `PhotoImport.Core.psm1` und `PhotoImport.xaml` weg. Beim Aktualisieren am besten in einen neuen Ordner entpacken.

## 1.0.1

- Neuer Name des Herausgebers: SommerLab19 (vorher msommer19)
- README erklärt, warum es PhotoImport gibt
- Am Programm selbst ändert sich nichts

## 1.0.0

Erste öffentliche Version von PhotoImport by Cosmo für Windows 10 und 11 (64 Bit), Oberfläche auf Deutsch.

- Kopiert Fotos und Videos per USB vom iPhone oder Android-Handy. Vom Handy wird nur gelesen.
- Zeitraum wählbar, auf Wunsch ab dem letzten Import oder ab dem neuesten Foto der eigenen Sammlung
- Vorschau mit Auswahl, große Ansicht für Fotos und Videos
- Dateinamen mit Aufnahmezeit, Ablage in Monatsordnern, schon Importiertes wird übersprungen
- Sieben Designs, Fortschritt in der Taskleiste

Bekannte Grenzen:

- Getestet mit Windows 11 und einem einzigen iPhone. Android lief bisher nur gegen ein simuliertes Handy.
- Das Programm ist nicht signiert, Windows warnt deshalb wahrscheinlich beim ersten Start.
- Einzelne Dateien gibt das iPhone per USB nicht heraus. Das Programm nennt ihre Anzahl.
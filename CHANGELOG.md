# Änderungen

## 1.3.0

- Neue Ansicht „Sachlich“: Einstellungen links, Fotos rechts, neutrale Hinweise, ohne Cosmo und ohne Animationen. Umschaltbar oben rechts, auch mit geladener Vorschau. Alle Farben gelten in beiden Ansichten.
- Die bisherige Ansicht heißt „Klassisch“ und bleibt Standard
- „Über PhotoImport“ mit Version, Lizenz und Webseite: unten rechts auf „Made by SommerLab19“ klicken
- Klarer unterscheidbare Farben: „Wald“ (dunkelgrün), „Sand“ (warm, kräftiger als bisher) und „Beere“ (rosa). „Ozean“ und „Salbei“ entfallen, wer sie gewählt hatte, sieht die Farben von Windows.

*English: new “Plain” view with settings on the left and photos on the right, neutral messages, no Cosmo and no animations. Switch at the top right. Clearer colour themes: Forest, a stronger Sand and Berry replace Ocean, Sage and the old Sand. “Made by SommerLab19” at the bottom right opens the About window.*

## 1.2.1

Gefunden mit echten Dateien aus einem Android-Emulator (Android 17, Google Fotos):

- Behoben: Mit Google Fotos bearbeitete Kopien (`IMG_20261205_183010~2.jpg`) galten nicht als Bearbeitung. Die Auswahl „Bearbeitete Fotos“ und der Hinweis auf die andere Fassung wirken jetzt auch bei ihnen.
- Behoben: Solche Kopien konnten mit der Weltzeit statt der Ortszeit benannt werden, in Deutschland also ein oder zwei Stunden zu früh
- Behoben: Bei einem Zeitraum mit Enddatum fehlten Android-Fotos, die erst danach bearbeitet wurden

*English: fixes for photos edited with Google Photos on Android: they are recognised as edited versions, get the right time, and are no longer missing when they were edited after the chosen period.*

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
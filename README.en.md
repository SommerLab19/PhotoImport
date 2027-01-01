# PhotoImport by Cosmo

[Deutsche Fassung](README.md)

Copies photos and videos via USB from an iPhone or Android phone to a Windows PC, quickly and easily: from a date you choose, with a preview and neatly named by capture time. The phone is only read, nothing on it is changed or deleted. Everything stays on your PC, the program sends nothing to the internet.

![PhotoImport in English with a loaded preview](docs/english.png)

## Why PhotoImport exists

I always found importing photos from my phone to my PC annoying. So I built a program for it: no frills, fast, simple and with automatic sorting. Because it makes the job so much easier for me, I would like to share it with everyone.

## Requirements

- Windows 10 or 11, 64-bit. So far it has only been tested with Windows 11 and a single iPhone. **Android is new and has not been tried with a real phone yet, only with a simulated one and with files from an Android emulator.**
- A USB cable. iTunes is not needed, Windows brings everything else.
- For the large view of HEIC photos you may need the "HEIF Image Extensions" from the Microsoft Store. Importing works without them.

The interface is available in German and English. On first start it follows the Windows language, and you can switch it at the top right.

## Installation

1. Download `PhotoImport-….zip` from [Releases](../../releases) and **extract it completely**. `PhotoImport.exe` needs the `assets` folder next to it.
2. Start `PhotoImport.exe`.

The program is not signed, so Windows will probably warn you on first start ("Windows protected your PC"). "More info" and "Run anyway" take you further. If you would rather not do that, you can build the exe from the source code yourself, see below.

To uninstall, delete the folder and `%APPDATA%\PhotoImport`, which holds the settings.

## Once on the iPhone

- Settings > Apps > Photos > "Transfer to Mac or PC": **Keep Originals**
- If "Optimize iPhone Storage" is active for iCloud Photos, some originals exist only in iCloud. They do not arrive (completely) via USB. What helps: "Download and Keep Originals".

## Android

- After plugging it in, unlock the phone and set USB to **"File transfer"** (or "Transfer files", "MTP") in the notifications. Before that, Windows usually does not see the phone at all.
- `DCIM`, `Pictures` and `Movies` are searched, also on an SD card. Pictures that exist only in app folders (from WhatsApp, for example) are not included.
- The trash and hidden folders are left out.

## How to use it

1. Connect the phone via USB and unlock it. iPhone: tap "Trust". Android: choose "File transfer". It appears by itself, and Cosmo tells you as soon as it is unlocked.
2. Choose the destination folder and the period. Two buttons help with the start date:
   - "Since last import": the day of the newest photo this program has already brought into the destination.
   - "From newest photo": the day the newest photo in your collection was taken, no matter how it got there.

   The **collection** is the folder with your existing photos. It is only needed for "From newest photo" and is only read. Files are always copied to the destination. Without a collection, simply pick the date yourself.
3. Click "Load preview", deselect what you don't want and import. A click on a day heading deselects or selects the whole day. Or skip the preview and use "Import everything since …": this does not copy the whole phone, only the period you chose. The button names it.

If you change something that no longer matches a loaded preview (device, destination, period, videos, edited photos or the language), the program asks before discarding it. "Keep the preview" undoes the change.

**Several phones:** Use a separate destination folder for each one. "Since last import" goes by the newest photo in the destination, so photos from the other phone could be missed. For the same reason, "From newest photo" only fits if the collection comes from a single phone.

**Important:** Only delete photos from the phone once you have checked the copies on your PC and backed them up as well. Watch for red messages in the log at the bottom: sometimes a phone does not hand over individual files via USB, and they are then missing from the import.

Large view: double-click a picture, use the magnifier or press Enter. The arrow keys browse, the space bar deselects photos or pauses videos, Esc closes.

The taskbar icon shows the progress. After errors it stays red until you open the window.

At the top right you can set:

- View: Classic, or Plain without Cosmo ([picture](docs/plain.png))
- Theme: Like Windows, Light, Dark, Cosmos, Forest, Sand or Berry
- Cosmo: lively, calm (he stands still and only changes his pose) or off. His messages stay visible as a line of text. If animation effects are turned off in Windows, Cosmo is always calm.
- Language: German or English. The window reopens when you switch.

The program remembers all settings except the end date in `%APPDATA%\PhotoImport\settings.json`.

## Options

| Option | Default | Effect |
| --- | --- | --- |
| Sort into monthly folders | on | stores files in `2026-12`, otherwise everything in one folder |
| Include videos | on | normal videos |
| Open destination after import | off | shows the folder in Explorer once an import has finished and brought new files |
| Include short videos of Live Photos | off | the short clip that belongs to a Live Photo |
| View | Classic | "Plain" shows the settings on the left and the photos on the right, with neutral messages and without Cosmo. You can switch at any time, a loaded preview is kept. The colours apply to both views. |
| Edited photos | Original and edited version | "Edited version only" leaves out the original (`IMG_1234`) if `IMG_E1234` exists (Google Photos: `IMG_20261205_183010~2`). "Original only" leaves out the edited version instead. If only one of the two exists, it is always copied. This also applies to videos. If the destination already has the other version, Cosmo points it out in the preview, and the pictures are marked "edited here" or "original here". |

## Behaviour

- File names start with the capture time, e.g. `2026-12-01_14-03-22_IMG_1234.HEIC`. Sorted by name, every folder is in chronological order.
- The capture date comes from the metadata, otherwise the phone's file date is used. If that is missing too, a date in the file name counts (`IMG_20261205_183010.jpg`).
- Supported formats are HEIC, JPG, PNG, DNG, GIF, WebP, AVIF and TIFF as well as MOV, MP4, M4V and 3GP. Other formats, such as camera RAW files like CR3 or ARW, are skipped without a message.
- If there is not enough space in the destination, the import stops before anything is copied.
- `PhotoImport-Protokoll.txt` in the destination remembers what has already been imported ("Protokoll" is German for log, the name is the same in both languages). Photos you deleted on the PC therefore do not come back. Delete the file to check everything again.
- If the collection has year folders (`2026`), the newest one containing photos counts, including its subfolders. Other folders next to them are ignored, and so are pictures without a capture date (from WhatsApp, for example).
- The day of the newest photo is searched as well. The program does not notice which of those photos are already in the collection, only what is in the destination.
- The program recognizes the other version of a photo by the number in the file name and the day. It looks in the destination and its monthly folders, not in other subfolders.
- A video counts as a Live Photo video if there is a photo with the same number taken no more than 10 seconds apart.
- The first time a monthly folder is opened, the iPhone needs about 50 ms per file, after that it is almost instant. Folders outside the period are skipped.
- The whole last day counts for the end date. If it is empty, everything up to today is included.
- For the large view, the program copies visible photos to the temp folder in advance (about 1 GB at most) and deletes them when it closes. Videos are only loaded when you open them, large ones take a few seconds.
- If the destination folder does not exist yet, the import creates it. A hint below the field tells you so.
- Visible thumbnails are loaded first. Portrait photos appear sideways for a moment until their rotation has been read.
- Do not unplug the cable while copying. If the iPhone answers incorrectly afterwards, unplug it, plug it back in and start again. The program never keeps files of the wrong size.
- The iPhone does not hand over some individual files via USB: Windows sees them without a name, and even a direct read returns no content (checked with five MP4 videos without a date). The program shows how many there are in the log. What helps: download the file from iCloud.com, or open and duplicate it on the iPhone and import again (not tested).

## For developers

The source code and its comments are in German. To build, run `Erstellen.ps1`: it only needs the compiler that comes with Windows. `Erstellen.ps1 -Zip` also creates the package in `dist`. The tests are `tests/Core.Tests.ps1` and `tests/Phone.Tests.ps1`. All texts are bilingual in place: `T("German", "English")` in the code, `"German|English"` in the XAML file. The [German page](README.md) describes the individual files.

To try it without a phone: `PhotoImport.exe -SourceFolder C:\TestPictures`

## Reporting problems

Please use [Issues](../../issues), ideally with your Windows version, phone model, program version (right-click `PhotoImport.exe` > Properties > Details) and the red messages from the log. Issues are public: please do not include private photos or folder names.

The [changelog](CHANGELOG.md) is in German with a short English summary.

## License

Made by SommerLab19.

The code is under the [MIT License](LICENSE). Cosmo is the project's mascot. The pictures in `assets/cosmo` were created with the help of AI and are excluded from the MIT License: you may pass them on unchanged together with PhotoImport, but not use them for other projects.

PhotoImport is a private project and is not affiliated with Apple or Google. iPhone, iCloud and iTunes are trademarks of Apple Inc., Android is a trademark of Google LLC.

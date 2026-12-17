# Xbox Image Extractor (no-tracking fork)

A Windows app for Xbox 360 and original Xbox modding: open game ISOs, pull files out of them, find a game's Title ID, burn discs, and set up a softmod USB stick.

**What's different in this fork:** the original sends your PC's name, plus the ISOs you open and the games you download, to the developer's database every time it runs. This version sends nothing. See [Changes in this fork](#changes-in-this-fork).

<img width="1920" height="1039" alt="Xbox 360 ISO browser" src="https://github.com/user-attachments/assets/f1022ccc-9531-44c5-8fcc-898896402a42" />

## Download

Get the latest version from the **[Releases page](../../releases/latest)**. Unzip it and run `XboxImageExtractor.exe`. There's nothing to install.

Works on Windows 10 and 11 (64-bit).

## What it does

| Tab | What you can do |
| :--- | :--- |
| **Xbox 360 (XGD2/XGD3)** | Open an Xbox 360 ISO, browse its files, and extract a single file, a folder or the whole game. |
| **Classic Xbox (XISO)** | The same, for original Xbox ISOs. |
| **Games On Demand** | Read the Title ID and Media ID from a game's `default.xex`. Converting a full ISO to GOD format isn't built yet. |
| **Game Downloader** | Search Vimm's Lair for Xbox and Xbox 360 games and download them, with pause, resume and cancel. |
| **My Downloads** | See the games you downloaded with the app, then unpack one and open it in the right tab with one click. |
| **USB Softmod (RGH)** | Format a USB stick as FAT32 and copy softmod files onto it. |

It can also:

- **Burn** an extracted game folder to a DVD in a format RGH/JTAG consoles can read: right-click the folder and choose **Burn Folder to CD/DVD**.
- **Open a disc straight from your DVD drive** with **File → Open from DVD/CD Drive**. This needs administrator rights. Most PC drives can't read Xbox 360 game discs without modified firmware.
- **Make a folder for each game** when you extract to the top level of a USB drive, so the stick stays tidy.

Large ISOs extract quickly, and the window stays usable while they do.

## Quick start

1. **Open a game:** use **File → Open ISO Image…**, or go to the **Classic Xbox** tab for original Xbox games.
2. **Extract:** right-click a file or folder, choose **Extract…**, then pick where to save it.
3. **Download a game** (optional): in **Game Downloader**, type a name, pick a result, then click **Download Selected**. Files go to your `Downloads` folder.
4. **Unpack a download:** open **My Downloads** and click **Extract & Load ISO**.

## Before you use it

- **Formatting erases the USB stick.** The softmod tab lists only removable drives and asks before formatting, but check the drive letter anyway. Formatting needs administrator rights.
- **The softmod files aren't part of this app.** The app downloads them from the original author's GitHub when you click the button. They run on the Xbox, not on your PC.
- **Only download games you own.** The downloader uses Vimm's Lair. Whether downloading a game is legal where you live is up to you to check.
- **What the app connects to:** only Vimm's Lair (when you search or download) and GitHub (when you make a softmod USB). Nothing runs in the background.

## Changes in this fork

| | Original v1.2 | This fork |
| :--- | :--- | :--- |
| Sends your PC name, opened ISOs and downloaded games to a Firebase database | Every launch, with no option to turn it off | **Removed** |
| Everything else | — | Unchanged |

In code: `Core/Analytics.cs` and the seven calls to it are deleted. Nothing else changed in the program.

## Building from source

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

The app is written in C# with WinForms. It uses [SharpCompress](https://github.com/adamhathcock/sharpcompress) to unpack downloads.

## Credits

Xbox Image Extractor was created by **Dromex**. The original project is at [dromex1/XboxImageExtractor](https://github.com/dromex1/XboxImageExtractor). This fork only removes the analytics. All the features above are his work.

## License

MIT. See [LICENSE](LICENSE).

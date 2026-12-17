# Xbox Image Extractor (no-tracking fork)

A Windows app for Xbox 360 and original Xbox modding: open game ISOs, pull files out of them, find a game's Title ID, burn discs, and set up a softmod USB stick.

**What's different in this fork:** the original sends your PC's name, plus the ISOs you open and the games you download, to the developer's database every time it runs. This version sends nothing, and fixes a number of safety issues and bugs. See [Changes in this fork](#changes-in-this-fork).

![The Xbox 360 ISO tab with a game open](docs/screenshot.png)

## Download

Get the latest version from the **[Releases page](../../releases/latest)**. Unzip it and run `XboxImageExtractor.exe`. There's nothing to install.

Works on Windows 10 and 11 (64-bit).

## What it does

| Tab | What you can do |
| :--- | :--- |
| **Xbox 360 ISO** | Open an Xbox 360 ISO, browse its files, and extract a single file, a folder or the whole game. |
| **Original Xbox ISO** | The same, for original Xbox ISOs. |
| **Title ID** | Read the Title ID and Media ID from an Xbox 360 game (for example, Halo 3 is `4D5307E6`). |
| **Get Games** | Search Vimm's Lair for Xbox and Xbox 360 games and download them, with pause, resume and cancel. |
| **My Downloads** | See the games you downloaded with the app, then unpack one and open it in the right tab with one click. |
| **Softmod USB** | Set up a USB stick for BadUpdate, the exploit that runs homebrew on an unmodded Xbox 360, with the console steps on screen. |

It can also:

- **Burn** an extracted game folder to a DVD in a format modded consoles can read: right-click the folder and choose **Burn Folder to CD/DVD**. If you have more than one burner, it asks which one, and it checks for a blank disc with enough space first.
- **Open a disc straight from your DVD drive** with **File → Open from DVD/CD Drive**. This needs administrator rights. Most PC drives can't read Xbox 360 game discs without modified firmware.
- **Make a folder for each game** when you extract to the top level of a USB stick, with a short name the Xbox accepts ("Halo 3", not the full ISO name). It checks the stick has enough space first, and offers to open the folder when it's done.

Large ISOs extract quickly, and any extract can be stopped with **Cancel** in the status bar.

**Shortcuts:** click a column header to sort · double-click a folder to open it, or a game in Get Games to download it · drag an `.iso` onto the window to open it in the right tab · **Ctrl+O** open · **Ctrl+W** close the image · **F5** refresh the current list. The app remembers its window size and the folders you last used.

## Quick start

1. **Open a game:** use **File → Open ISO Image…**, or drag the `.iso` onto the window.
2. **Extract:** right-click a file or folder, choose **Extract…**, then pick where to save it.
3. **Download a game** (optional): in **Get Games**, type a name, then double-click a result. The **Downloads** button shows progress. Files go to your `Downloads` folder.
4. **Unpack a download:** open **My Downloads** and click **Extract & Load ISO**.

## Before you use it

- **Formatting erases the USB stick.** The softmod tab lists only removable drives and asks before formatting, but check the drive letter anyway. Formatting needs administrator rights.
- **The softmod files aren't part of this app.** The app downloads them (about 300 MB) from the original author's GitHub when you click the button. They run on the Xbox, not on your PC. BadUpdate doesn't stay installed, so the console steps are repeated after each restart. The on-screen steps follow BadUpdate's published guide; this fork hasn't tested them on a console.
- **Only download games you own.** The downloader uses Vimm's Lair. Whether downloading a game is legal where you live is up to you to check.
- **What the app connects to:** only Vimm's Lair (when you search, press **Browse full list**, or download) and GitHub (when you make a softmod USB). Opening a tab never connects to anything, and nothing runs in the background.
- **Running as administrator turns off drag-and-drop.** Formatting a USB stick and reading a disc directly need administrator rights, but Windows doesn't let you drag files from Explorer into a program running as administrator. Use **File → Open ISO Image…** instead.

## Changes in this fork

**Privacy.** The original v1.2 sends your PC's name, the ISOs you open and the games you download to a Firebase database on every launch, with no way to turn it off. That code (`Core/Analytics.cs` and its seven calls) is deleted.

**Safety fixes**

- USB formatting checks the stick again just before erasing it (same serial number and size), names it clearly in the warning, defaults to **No**, and never formats the drive the app runs from. exFAT sticks are now correctly offered FAT32 formatting.
- Files from an ISO, an archive or a download can't be written outside the folder you chose, whatever names they contain.
- A damaged ISO can no longer crash the app.
- Downloads never overwrite an existing file, and an interrupted download is never treated as finished.
- Closing the app during a burn, format or softmod install is refused. Closing during a download or extract cancels it cleanly first.

**Fixes and polish**

- The Title ID and Media ID were swapped. They're now correct.
- Extract and Burn work on the Classic Xbox tab without an Xbox 360 ISO open.
- Extract can be cancelled. Burning lets you pick the drive and checks the disc and free space first.
- Download Pause and Cancel keep working while another job runs, and there's one clear "complete" message.
- Errors are explained in plain words, and every message is in English.
- Drag-and-drop, keyboard shortcuts, remembered window size and folders.
- Help → About replaces the About Me tab.
- Clearer screens (v1.3.1): plain tab names, a file list with sizes and types, sortable columns, no layout cut off at the window edge, errors shown in place with Retry, and a progress bar only while something runs.
- Get Games no longer downloads the whole game list as soon as you open the tab.
- Runs on .NET 10, the current long-term version of .NET.

## Building from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

The app is written in C# with WinForms. It uses [SharpCompress](https://github.com/adamhathcock/sharpcompress) to unpack downloads.

## Credits

Xbox Image Extractor was created by **Dromex**. The original project is at [dromex1/XboxImageExtractor](https://github.com/dromex1/XboxImageExtractor). The features are his work. This fork removes the analytics and adds the fixes listed above.

## License

MIT. See [LICENSE](LICENSE).

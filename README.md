# Xbox Image Extractor (no-tracking fork)

A Windows app for Xbox 360 and original Xbox modding: open game ISOs, pull files out of them, find a game's Title ID, burn discs, and set up a softmod USB stick.

**What's different in this fork:** the original sends your PC's name, plus the ISOs you open and the games you download, to the developer's database every time it runs. This version sends nothing, and fixes a number of safety issues and bugs. See [Changes in this fork](#changes-in-this-fork).

![The Game page with Halo 3 open](docs/screenshot.png)

## Download

Download **`XboxImageExtractor.exe`** from the **[Releases page](../../releases/latest)** and run it. There's nothing to install or unzip, and it runs on any 64-bit Windows 10 or 11 PC. Each release lists its VirusTotal scan results.

Works on Windows 10 and 11 (64-bit).

## What it does

The app opens on **Home**, with the four main jobs one click away. The sidebar on the left takes you to each page.

| Page | What you can do |
| :--- | :--- |
| **Home** | Open a game, find games, make a softmod USB or burn a disc. Drop an ISO or a downloaded archive here, or reopen a recent game. |
| **Game** | Browse an Xbox or Xbox 360 game's files, see its Title ID and Media ID (with Copy buttons), and **Extract whole game…**, **Extract selected…** or **Burn to DVD…**. |
| **Get Games** | Find Xbox, Xbox 360 and Xbox 360 digital titles (including DLC) on Vimm's Lair, filter by system and region, and open a game's page in your browser to download it. |
| **My Downloads** | Add archives you downloaded (or drag them onto the window), then unpack one and open it on the Game page with one click. |
| **Softmod USB** | Set up a USB stick for BadUpdate, the exploit that runs homebrew on an unmodded Xbox 360, with the console steps on screen. |

It can also:

- **Burn** a game (or one of its folders) to a DVD in a format modded consoles can read, with **Burn to DVD…**. If you have more than one burner, it asks which one, and it checks for a blank disc with enough space first.
- **Open a disc straight from your DVD drive** with **File → Open disc drive**. This needs administrator rights. Most PC drives can't read Xbox 360 game discs without modified firmware.
- **Make a folder for each game** when you extract to the top level of a USB stick, with a short name the Xbox accepts ("Halo 3", not the full ISO name). Before copying to a USB stick it checks there's enough space, that no file is too big for a FAT32 stick, and that no name is too long for the Xbox (42 characters), then shows exactly which folder it will copy to. It offers to open the folder when it's done.

Large ISOs extract quickly, and any extract can be stopped with **Cancel** in the status bar.

**Shortcuts:** click a column header to sort · double-click a folder to open it, or a game in Get Games to open its page on Vimm's Lair · drag an `.iso` onto the window to open it · **Ctrl+O** open a game · **Ctrl+W** close it · **F5** refresh the current list. The app remembers its window size and the folders you last used.

## Quick start

1. **Open a game:** click **Open a game** on Home (or **Ctrl+O**), or drag the `.iso` onto the window.
2. **Extract:** click **Extract whole game…**, or pick a file or folder and click **Extract selected…**, then choose where to save it.
3. **Find a game** (optional): in **Get Games**, type a name, then double-click a result to open its page on Vimm's Lair and download it in your browser.
4. **Unpack a download:** drag the `.7z`, `.zip` or `.rar` onto the window (or use **Add file…** in **My Downloads**), then click **Unpack and open**.

## Before you use it

- **Formatting erases the USB stick.** The Softmod USB page lists only removable drives and asks before formatting, but check the drive letter anyway. Formatting needs administrator rights.
- **The softmod files aren't part of this app.** The app downloads them (about 300 MB) from the original author's GitHub when you click the button. They run on the Xbox, not on your PC. BadUpdate doesn't stay installed, so the console steps are repeated after each restart. The on-screen steps follow BadUpdate's published guide; this fork hasn't tested them on a console.
- **Only download games you own.** Get Games finds games on Vimm's Lair; the download itself happens on Vimm's site in your browser. Whether downloading a game is legal where you live is up to you to check.
- **Get Games is gentle with Vimm's Lair.** It sends one request at a time, about 4 seconds apart, and waits when Vimm asks it to slow down. The app comes with a ready-made list of every game (dated 17 Dec 2026, shown above the results), so searching works straight away without contacting Vimm. Press **Refresh list** now and then to pick up new games: that loads the whole list again (about 7 minutes for all three systems) and saves it on your PC, and the newer of your saved list and the included one is used.
- **DLC and add-ons aren't in the list.** Vimm's A–Z lists have games only. To find DLC such as map packs, use **Search Vimm's Lair directly** under the results.
- **The full list includes every disc.** Multi-disc games show each disc on its own row. **Vimm options…** picks which games the list includes (newest, oldest or all versions, and translated, prototype, demo, unlicensed and bonus disc releases); refresh the list after changing them. A search sent straight to Vimm (no saved list, or **Search Vimm's Lair directly**) shows only first discs.
- **What the app connects to:** only Vimm's Lair (when you search without a saved list, press **Browse full list** or **Refresh list**, or use **Search Vimm's Lair directly**) and GitHub (when you make a softmod USB). Opening a page never connects to anything, and nothing runs in the background.
- **Running as administrator turns off drag-and-drop.** Formatting a USB stick and reading a disc directly need administrator rights, but Windows doesn't let you drag files from Explorer into a program running as administrator. Use **File → Open ISO Image…** instead.

## Changes in this fork

**Privacy.** The original v1.2 sends your PC's name, the ISOs you open and the games you download to a Firebase database on every launch, with no way to turn it off. That code (`Core/Analytics.cs` and its seven calls) is deleted.

**Safety fixes**

- USB formatting checks the stick again just before erasing it (same serial number and size), names it clearly in the warning, defaults to **No**, and never formats the drive the app runs from. exFAT sticks are now correctly offered FAT32 formatting.
- Files from an ISO, an archive or a download can't be written outside the folder you chose, whatever names they contain.
- A damaged ISO can no longer crash the app.
- Closing the app during a burn, format or softmod install is refused. Closing during an extract cancels it cleanly first.

**Fixes and polish**

- The Title ID and Media ID were swapped. They're now correct.
- Extract and Burn work on the Classic Xbox tab without an Xbox 360 ISO open.
- Extract can be cancelled. Burning lets you pick the drive and checks the disc and free space first.
- Errors are explained in plain words, and every message is in English.
- Drag-and-drop, keyboard shortcuts, remembered window size and folders.
- Help → About replaces the About Me tab.
- A new layout (v1.4.0): a sidebar, a Home page with the main jobs and recent games, and one Game page with real Extract and Burn buttons, instead of seven tabs and a right-click menu.
- Clearer screens (v1.3.1): plain tab names, a file list with sizes and types, sortable columns, no layout cut off at the window edge, errors shown in place with Retry, and a progress bar only while something runs.
- Get Games no longer downloads the whole game list as soon as you open the tab.
- Get Games works with Vimm's Lair as it is now (v1.3.2): search works again, requests are spaced out, lists are saved, and Xbox 360 digital titles are included. Vimm now asks for a human check before a game's page, so the in-app downloader was replaced by **Open on Vimm's Lair**.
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

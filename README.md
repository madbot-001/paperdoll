<img src="src/Paperdoll.App/Assets/icon.svg" width="72" alt="">

# Paperdoll

A character editor for Space Station 14. You can make and edit characters without joining a
server, see them drawn the way the game draws them, and save them as the `.yml` file the lobby's
Import button takes.

![Paperdoll with a made-up Vulpkanin loaded on upstream Space Station 14](.github/screenshot.png)

<sub>A made-up character on upstream Space Station 14. The game sprites in the picture are from
[Space Station 14](https://github.com/space-wizards/space-station-14), CC-BY-SA 3.0 (each
sprite's `meta.json` there names its authors), and so is the picture.</sub>

Species, markings, colours, loadouts and traits are read from each fork's own repository, so the
choices match that fork. Wizden and Delta-V get the most attention, then upstream. Fork > Match
a Server loads the exact version a server runs, read from its public info page, since servers
often lag behind a fork's newest code.

Markings and species are shown as pictures to pick from (or as a table), Edit > Undo takes back
any change, and View > Technical details shows the ids, files and sprite paths behind each choice
for those who want them.

The preview can stand the character in a lit bar with selectable lighting moods (Normal, Dim, Red
Alert, Emergency Blue, Emergency Green), and extra room `.yml` files can be placed in the local
`rooms` folder (open and reload them from `Rooms` under the preview). Picture... makes a still or
animated PNG picture of the character to save or copy, and `File > Group Picture...` lines up
several characters' files side by side or stands them together in the bar, where each can be moved
to any open square, rotated, and timed on any frame, without changing any of the files.

The **Wardrobe** toolbar button opens a dress-up workspace to try on any of the fork's clothing
(grid or list, categories, `All slots` search, built-in outfits and local saved sets) without
changing the character; leaving it keeps the tried-on outfit on via the Preview's **Wardrobe** box.
Other tools include `File > Character Roster...` to browse a local folder of exports,
`File > Compare...` and `Fork > Preview on another fork...` for side-by-side diffs,
`Edit > Replace colour...` and saved colour palettes, and `Edit > Jump to...` (`Ctrl+K`).

Paperdoll only downloads game data. Your characters stay on your computer: nothing is uploaded or
shared, and it never reads other players' characters.

It's early. Most forks can be downloaded, previewed from all four sides, edited and exported:
Delta-V, upstream and others on the new appearance model, and Goob, Frontier, Starlight,
Monolith and others still on the old one, where characters are saved in the old shape those forks
expect. Einstein Engines, Misfits and RMC-14 aren't supported yet.

## Running it

From a build: download the one for your system from the Releases page, unpack it and run
`Paperdoll` (Linux, macOS) or `Paperdoll.exe` (Windows). Nothing else needs installing. 

`SHA256SUMS.txt` beside the builds lists each one's SHA-256 checksum, so you can check that a
download is the one built here, unchanged: `sha256sum -c SHA256SUMS.txt --ignore-missing` on Linux,
or compare with what `Get-FileHash` shows in PowerShell on Windows.

From source, with the .NET 10 SDK:

```sh
dotnet run --project src/Paperdoll.App
```

The first time, Paperdoll asks where to get a fork's files: a download, a copy or git clone of
the game on your computer, or a build the SS14 launcher already holds. Fork > Forks changes this
per fork later. Downloads go in `~/.local/share/Paperdoll/store` on Linux (your local application
data folder elsewhere), 10 to 30 MB per fork; a copy from the launcher takes about 200 MB. If you have git 2.45 or newer it's used; otherwise downloads go through the GitHub
API, which allows 60 requests an hour. File > Files on this computer shows where Paperdoll keeps
its files and how much room they take, and can clean up what old fork versions leave behind.

## Building and testing

```sh
dotnet build
dotnet test
```

`tools/publish.sh` makes the builds above in `publish/`, one per system. Pushing a version tag
(`v0.3.1`, the same as `<Version>` in `Directory.Build.props`) has GitHub test and build them and
make a draft release with the builds and their checksums, to be published by hand.

Some tests are skipped unless you ask for them. `PAPERDOLL_NETWORK_TESTS=1` runs the ones that
download from GitHub. Exported characters you put in `tests/private/` (ignored by git) are opened
and checked against their forks. `PAPERDOLL_SCREENSHOT_OUT=<folder>` saves a screenshot of the
window.

## Layout

- `src/Paperdoll.Core`: everything that isn't UI (fork downloads, prototypes, character rules,
  drawing, import and export)
- `src/Paperdoll.App`: the Avalonia desktop app
- `tests/`: unit tests, and tests that drive the window headlessly

## Licence

MIT, see [LICENSE](LICENSE). Some logic is ported from Space Station 14 and RobustToolbox, which
are MIT too; see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Not affiliated with Space Wizards or any fork. Sprites are downloaded from each fork when needed
and keep their own licences, listed in the Credits tab.

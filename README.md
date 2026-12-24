# Now Playing Card

A small Windows tray app that turns what you are playing in **Apple Music** or **Spotify** into an animated now-playing card for OBS:
album cover, song name and artist, on a background built from the cover's colors. No lyrics, no window, nothing to log in to.

- Long song and artist names scroll and loop.
- Three backgrounds: transparent, album color, or album color animated.
- Plays Apple Music's animated cover art when the album has one.
- The card fades out when nothing is playing.

## Install
**Option 1: download the app.** Go to the [Releases page](../../releases/latest) and download `NowPlayingCard.exe`. Nothing else to install.
Windows may show a blue "Windows protected your PC" screen because the app is not code-signed. Click **More info**, then **Run anyway**.

**Option 2: build it yourself with `build.bat`.**
1. Click **Code**, then **Download ZIP** (or clone the repo) and extract it.
2. Double-click **`build.bat`**. It installs the .NET 8 SDK if you don't have it, then builds the app.
3. Your app is `out\NowPlayingCard.exe`.

## Quick start
1. Run `NowPlayingCard.exe`. A small icon appears in the tray, next to the clock.
2. Right-click it and open **Source**. Pick **Apple Music** or **Spotify** (it remembers your choice), then play a song.
3. Double-click the icon, or right-click and choose **Copy OBS address**.
4. In OBS, add a **Browser** source, paste the address, and set the size to **960 x 300**. Any size with that shape works.

## Tray menu
| Item | What it does |
|---|---|
| Copy OBS address | Copies the browser source address. Double-clicking the icon does the same. |
| Preview in browser | Opens the card in your browser so you can see it. |
| Background | Transparent, Album color, or Album color, animated. Updates in OBS right away. |
| Animated cover art | On by default. Plays the looping cover video for albums that have one. |
| Source | Apple Music, Spotify, or Any media app (for example YouTube in a browser). |
| Start with Windows | Launches the app when you sign in. |
| Quit | Closes the app. |

To give one OBS source its own background, add `&bg=transparent`, `&bg=static` or `&bg=animated` to its address.

## Animated cover art
If an album has one of Apple Music's looping animated covers, it fades in over the still cover a few seconds after the song starts. Switch it off in the tray menu with **Animated cover art**.
The app finds the video through Apple's public album page, which is not an official API, so it could stop working if Apple changes the page.
Albums without an animated cover, and local or unreleased files, keep the still cover. It works with Spotify too, because the album is looked up by name in Apple's catalog. Videos are cached in `%AppData%\NowPlayingCard\motion`.

## For maintainers
Push a tag like `v1.0.0` (or run the Build workflow from the Actions tab) and GitHub builds `NowPlayingCard.exe` and attaches it to a release.

## Troubleshooting
- **Card is empty or never shows a song:** check **Source** in the tray menu matches the app you are playing in. Use **Any media app** if unsure. The Spotify web player is not supported, only the desktop app.
- **No animated cover on an album that should have one:** open `http://localhost:8765/api/debug` in your browser and read `motionLog`. It says whether the album lookup, the page, or the download failed.
- **Card is cut off in OBS:** set the browser source to 960 x 300.
- **Address does not load:** the app uses the first free port from 8765 up. Copy the address again from the tray menu after it starts.
- **Settings file:** your choices are saved in `%AppData%\NowPlayingCard\settings.json`.

## Change the look
Put a file named `nowplaying.html` next to `NowPlayingCard.exe` and it replaces the built-in card. Start from the copy in this folder.
The page reads `/api/now` (title, artist, album, pos, dur, playing, art) twice a second.

## Needs
Windows 10 (1809 or newer) or Windows 11, and the Apple Music app for Windows or the Spotify desktop app.

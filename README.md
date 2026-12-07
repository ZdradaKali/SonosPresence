# Sonos Presence

Show what your Sonos system is playing as your Discord status (Rich Presence), with the cover, title, artist, album and progress bar.

Small Windows tray app, a single `.exe` with nothing to install (.NET Framework 4.8 is built into Windows 10 and 11). It reads playback from your speakers on the local network and talks to the Discord desktop app on your PC. No Sonos account, no Discord token, no server.

> The interface is in French for now. Translations are welcome.

![Discord card preview](docs/discord-preview.png)

## Features

- **Instant updates**: the speakers notify the app on every play, pause or track change (UPnP events), with polling as a fallback.
- **Live preview** of the Discord card in the app window, exactly as your friends will see it.
- **Covers**: looked up as an already-public image (Spotify, Deezer, Apple Music / iTunes). No image is ever uploaded anywhere. Title and cover are sent together on track change.
- **"Listen on Spotify / Apple Music / Deezer" button** on the card (visible to others, not on your own profile).
- **Auto room mode**: follows the room that most recently started playing; rooms can be excluded (e.g. the TV).
- **Groups**: grouped rooms are followed through their coordinator, and the group name ("Kitchen + Living room") is shown when hovering the cover.
- **Radios**: station name shown, no fake progress bar. TV and line-in sources are never published as a song.
- **Tray menu**: current track in the tooltip, switch room or stop sharing in one click. Quitting removes the card from Discord.
- Choose what shows under your name: title, artist, or both. Optional pause card. Optional start with Windows.

![Settings window](docs/window.png)

## Install

1. Download `SonosPresence.exe` from the [latest release](../../releases/latest) and put it anywhere (for example `%LOCALAPPDATA%\SonosPresence`).
2. Make sure the **Discord desktop app** is running, with *Settings → Activity Privacy → Share your detected activities* turned on. The browser version of Discord does not work.
3. Run `SonosPresence.exe`. On first launch Windows may ask to allow it on **private networks**: accept, that is what makes updates instant.
4. Play something on your Sonos.

If the speakers are not found (VPN, several network cards), enter the IP of any speaker in the advanced settings.

## Discord application

The card is published through a Discord application ID. A default one is set, so it works out of the box. To use your own (for your own name or icon), create an application on the [Discord Developer Portal](https://discord.com/developers/applications) and paste its *Application ID* in the advanced settings. No secret or token is needed.

## Privacy

- Sonos: only read requests (`GetZoneGroupState`, `GetTransportInfo`, `GetPositionInfo`, `GetMediaInfo`) and a subscription to playback events. The app never changes volume, queue, playback or groups.
- Covers from your speakers stay in a local cache (`%LOCALAPPDATA%\SonosPresence\cache`, 7 days, 200 images max).
- To find a public cover, only the track's public ID, or the artist and album name, is sent to Spotify, Deezer or Apple depending on the service. Those services also see your IP address.
- Settings and log: `%APPDATA%\SonosPresence`. The log contains no track titles and no account parameters.

## Build from source

On Windows, no SDK needed:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

This builds `bin\SonosPresence.exe` and `bin\Tests.exe`, then runs the tests. The code targets C# 5 so it compiles with the `csc.exe` shipped with .NET Framework. Each push is built and tested by GitHub Actions. Bumping the version in `src/App.cs` publishes a new release with the `.exe`.

## Limits

- The local Sonos protocol is not Sonos's official cloud API: a firmware update could change it (see [SoCo](https://github.com/SoCo/SoCo), the reference implementation).
- A track with no public cover (local files, some radios) shows without an image.
- Discord may truncate long texts, and how the card looks depends on the Discord client.

## Credits

- Pause, speaker and radio icons: [Twemoji](https://github.com/jdecked/twemoji) by jdecked, CC-BY 4.0, via jsDelivr.
- Not affiliated with, endorsed by, or sponsored by Sonos, Inc. or Discord Inc.

## License

[MIT](LICENSE)

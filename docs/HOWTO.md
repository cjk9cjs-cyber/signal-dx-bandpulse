# Signal DX BandPulse — How to use

BandPulse shows which bands are busiest near you.

## First start

1. Enter your Maidenhead grid (4 or 6 characters). A 6-character grid places the radius more accurately.
2. Choose miles or kilometers, then a radius up to 10500 miles or 17000 kilometers.
3. Optionally enter your callsign. DX Feeds stay off until a callsign is set.

## Main window

- Bands are ranked by unique active stations in the selected window (15, 30, or 60 minutes). One loud receiver does not dominate the ranking.
- Each band shows unique stations, spot count, typical SNR, typical and max distance, and a rising/falling trend. The top band is highlighted.
- View can be **Heard in my area** (receiver nearby), **Sent from my area** (sender nearby), or **Both**.
- Mode filter limits the ranking to All, FT8, FT4, CW, and other common modes.
- Click a band to see the spot table: UTC, call, grid, flag, dB, miles, bearing, mode, and source.
- The side panel breaks the selected band down by continent and compass direction.
- NOAA K-index and solar flux appear in the header when that source is on.

## Settings

- **Station** — grid, callsign, distance unit, radius, and a band-opening alert.
- **Display** — Dark or Light theme, wanted alerts, and new-country alerts after a log import.
- **Sources** — PSK Reporter and NOAA are on by default. DX Feeds are optional. Enable Reverse Beacon Network or the NC7J cluster, or add your own host and port, including a local CW Skimmer at `127.0.0.1:7300`. Feeds log in with your callsign and never post spots.
- **Wanted** — call, state, or country. Matching rows can play the alert sound.
- **Continents** — hide PSK spots from checked continents.
- **Log** — import one or more `.adi` / `.adif` files. After import, the spot table can mark new country, new on band, new grid, or worked, and the ranking can show needed countries. **Needed only** filters the ranking. Clear removes the imported log.
- **About** — version, data credits, the startup update toggle, and Check for updates. On Windows, Download & install update fetches the verified Setup installer.

## Status

The status bar reports loading, live, empty, offline, and reconnecting states. PSK Reporter reconnects automatically. The HTTP query used for a quick start runs at most once every five minutes, including across restarts. Recent spots are cached so a restart is not empty.

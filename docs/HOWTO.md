# Signal DX BandPulse — How to use

BandPulse shows which amateur bands are busiest near your station right now. It watches live spots, counts unique stations inside your radius, and ranks the bands so you can see where the activity is.

In the app, click **How-to** on the toolbar. That opens this guide. A PDF copy is included with the Windows installer and the Linux build.

## Install

**Windows.** Run `BandPulse-1.0.4-Setup.exe` if you have the installer. You can also run `BandPulse.exe` from the published folder. BandPulse does not need a separate .NET install when you use the published build.

**Linux.** Unpack `BandPulse-1.0.4-linux-x64.tar.gz` and run `./BandPulse`. The how-to guide is in the `Docs` folder next to the program.

Your settings, wanted list, spot cache, and imported log stay in the local application-data folder `SignalDxBandPulse`. On Windows that is under `%LocalAppData%`. Uninstalling the program does not have to erase that folder.

## First setup

The first time BandPulse starts, it asks where you are operating.

1. Enter your Maidenhead grid. Four characters work. Six characters, such as `EM48ab`, place the radius more accurately.
2. Choose miles or kilometers, then a radius.
3. Enter your callsign if you want DX Feeds. Those feeds log in with your callsign and never post spots. Leave the callsign blank if you only want PSK Reporter.

Click **Start**. You can change the grid, callsign, radius, and units later from the toolbar or from **Settings → Station**.

BandPulse remembers the main window size, position, and whether it was maximized. If that monitor is gone, the window opens on a visible screen.

## Toolbar controls

| Control | What it does |
| --- | --- |
| Grid | Your home Maidenhead grid. Ranking and distance are measured from this square. |
| Radius | How far from your grid a station or receiver can be and still count as nearby. |
| mi / km | Distance unit for the radius, the band rows, and the spots table. |
| Time | How far back to count activity: **5 min**, **10 min**, **15 min**, **30 min**, or **60 min**. Hover the control for the same reminder. |
| Mode | Limits the ranking to All, FT8, FT4, CW, RTTY, SSB, WSPR, JS8, or PSK. |
| View | **Heard in my area**, **Sent from my area**, or **Both**. |
| Apply | Saves the toolbar choices and restarts the live sources with the new grid, radius, and filters. |
| Settings | Station, display, sources, QRZ, wanted list, continents, and About. |
| Log | Import an ADIF log, see the record count and last import, or clear the imported log. |
| How-to | Opens this guide. |
| Update | Appears only when a newer published release is found. |

Click **Apply** after you change the grid, radius, unit, time, mode, or view. The band list refreshes on its own every few seconds.

## What a band row means

Each row is one band. Bands are ranked by unique stations, not by how many times one station was heard. One loud receiver does not push a band to the top.

Example: `42 stn    310 spots    SNR -8    collecting    dist 850/3,200 mi`

- **42 stn** — unique stations on that band in the selected time range, inside your view and radius.
- **310 spots** — individual reports. The same station can produce many spots.
- **SNR -8** — typical signal report on that band, in dB. This is the median of the reports that included an SNR.
- **dist 850/3,200 mi** — median distance, then the farthest distance, from your grid to the stations on that band. Hover the distance for: “Median and farthest distance from your grid to the stations on this band.” If the unit is kilometers, the row shows km.
- **collecting**, **rising**, **falling**, or **steady** — the trend. See below.
- **DX Feeds 3** — how many DX Feed spots on that band passed the DX Feed scope. This count does not change the PSK ranking.
- **needed 2** — after you import a log, how many countries on that band are still needed.
- **TOP** — the band with the most unique stations.

The bar under the row is the number of unique stations compared with the top band. Hover the bar for: “Unique stations relative to the top band.” Click a band to select it. The selected band’s bar turns gold in the dark theme, and a contrasting brown-gold in the light theme. The spot table below shows that band.

### Trend

Right after startup, every band says **collecting**. For **15 min**, **30 min**, and **60 min**, BandPulse waits until it has about 10 minutes of live PSK Reporter coverage from this run. For **5 min** or **10 min**, it waits only until that shorter window is covered. Cached spots and the one-time HTTP startup query are not used for the trend, because they do not cover the same stations as the live feed.

After that, BandPulse compares unique stations in two equal back-to-back slices of the covered time. A small change stays **steady**. The later slice has to move by more than about 20 percent, and by at least 3 stations, before the row says **rising** or **falling**.

## Radius and units

The radius is stored in miles even when the toolbar shows kilometers. The choices go up to 10,500 miles or 17,000 kilometers. A large radius, or a radius that covers a very large number of grid squares, uses the whole live feed and then keeps the spots inside the radius.

A 6-character grid measures distance from the center of that small square. A 4-character grid uses the center of the larger square.

## View and mode

**Heard in my area** counts a PSK Reporter spot when the receiver is inside your radius. That answers “what are stations near me hearing?”

**Sent from my area** counts a spot when the transmitting station is inside your radius. That answers “who near me is being heard?”

**Both** keeps a spot if either end is inside the radius.

The mode filter applies to the ranking and to the spot table. **All** shows every mode BandPulse recognizes.

## Spots table

Click a band to fill the table. Columns are UTC, call, grid, country, dB, distance, bearing, mode, source, and log mark.

The country column shows the flag and the country name together. A long name is shortened with an ellipsis. Hover the cell to read the full name. For the United States and Canada, the name can include the state or province when BandPulse knows it.

A `~` after a call means the location is approximate. That usually happens on a DX Feed spot whose spotter has no grid.

You can rearrange the table:

- Drag a column border to change the width.
- Click a column header to sort the current view. Click the same header again to return to the default order. In All, the default order is the mixed feed order.
- Drag a column header to change the order.
- Right-click a header to move the column left or right, show or hide columns, or reset the layout.
- At least one column stays visible.

The layout is saved shortly after you change a column width, order, or visibility, and again when the window closes. A forced close still keeps the last saved layout. Live refreshes do not put the columns back to the defaults.

The **Log** column stays hidden until you import an ADIF log. After import it appears, unless you hide it yourself from the header menu. Hover the Log header for that reminder.

Double-click a spot to look up the call. With a QRZ login saved, BandPulse shows the in-app details. Without a login, it opens the QRZ page in your default browser. Right-click a row for **QRZ details** and **Open QRZ in browser**.

## Where signals come from

The panel on the right lists continent counts and direction counts for the selected band. It uses the same spots as the table. On a wide window the panel starts open. On a smaller window it starts closed so the spots table keeps the width. Click **Details** to show or hide it. Drag the splitter to make an open panel a little wider or narrower. The last spots-table column stretches to fill any leftover width.

## DX Feeds

DX Feeds are optional. They listen to public spotting networks. They do not transmit and they do not post your spots.

1. Set your callsign. A feed will not log in without one.
2. Open **Settings → Sources** and turn on **DX Feeds**.
3. The first time you turn DX Feeds on, Reverse Beacon Network and the NC7J cluster are enabled unless you have already saved a server choice. You can uncheck either one. You can also add another host and port, including a local CW Skimmer at `127.0.0.1:7300`.
4. Click **Save**. The feeds start without restarting BandPulse.

**DX Feed scope** decides which cluster spots appear:

- **Nearby spotter** — the station that posted the spot is near you.
- **Same country** — the spotter is nearby, or in your country.
- **Same continent** — the spotter is nearby, or on your continent.

Most cluster spots do not include a grid. BandPulse then estimates the spotter from the callsign. For a US call, that estimate is the call area, not one point in the middle of the country. The call is marked with `~`, and the nearby test is widened so a short radius does not hide every approximate spotter. Treat those distances as a region, not as a precise location.

The status bar shows whether each feed is connecting or live, and how many cluster spots arrived. If spots arrived but none are in the table, the status line says they did not match the current scope, time range, or mode. A local CW Skimmer that is not running shows “waiting for CW Skimmer”, and BandPulse checks again about once a minute.

Only one program can usually log in to a cluster with the same callsign. If BandPulse says the login was refused because the call already has a session, close the other program that is using that call, or wait and let BandPulse reconnect.

## QRZ lookup

Double-click a spot to look up that callsign. Right-click the row for two choices: **QRZ details** and **Open QRZ in browser**.

**Open QRZ in browser** always works. BandPulse opens `https://www.qrz.com/db/` plus the callsign in your default browser.

**QRZ details** shows the in-app record: name, QTH, state, country, grid, photo, and the other fields QRZ returns. That window also has an **Open in browser** button. In-app details need a QRZ login and a QRZ XML subscription.

To save a login, open **Settings → QRZ**, enter the username and password, click **Test**, then **Save**. The password is stored separately from `settings.json`, protected for your Windows or Linux user account. Leave the password box empty later to keep the saved password.

If no login is saved, double-click opens the browser page. **QRZ details** then explains that a login and XML subscription are required.

**Fill missing DX Feed grids from QRZ** is off by default. Turn it on only if you want BandPulse to look up cluster calls that have no grid. Those lookups are cached and limited to about one every 3 seconds.

A portable ending such as `/P`, `/M`, or `/QRP` is dropped, so `K1ABC/P` looks up `K1ABC`. A slash that is part of the call, such as `W1AW/KL7`, is kept and encoded in the web address. A `~` after an approximate call is ignored.

Above the spots table, **Source** can show All, only PSK Reporter, or only DX Feeds. A single-source filter stays newest first. **All** gives each active feed a fair share, mixes those rows so the top is a blend, and keeps each feed's own rows newest first. New spots from every active feed move into that feed's place at the top. Choose **DX Feeds** when you want only cluster and RBN rows. The table shows at most 400 rows.

## ADIF log

Click **Log** on the toolbar, then **Import ADIF…**, and choose one or more `.adi` or `.adif` files. The status bar shows how many records were imported, or the error if the import failed. Nothing about the log appears until a file is imported.

The Log window also shows the record count and the last import time.

After import:

- The **Log** column appears in the spots table and can mark **New country**, **New on band**, **New grid**, or **Worked**.
- The band row can show how many countries on that band are still needed.
- **Needed only** appears on the toolbar and hides spots you have already accounted for.
- **Settings → Display** can play a sound once for each new country and band. Spots already on screen when you import a log, or when BandPulse starts, stay silent.

**Clear imported log** asks you to confirm, then removes the imported records. It does not change your radio or your original ADIF file.

## Wanted list and alerts

Open **Settings → Wanted** and add a call, a state, or a country. A matching spot is highlighted in the table. If the wanted alert is on, BandPulse plays a short sound once for each wanted station and band. Later spots for that same station and band stay silent.

**Settings → Station** has a band-opening alert. Turn it on, enter a band such as `20m`, and enter a station count. BandPulse alerts you when that band reaches the count.

Wanted alerts and new-country alerts can be turned off under **Settings → Display**.

## Continent filter

**Settings → Continents** hides PSK Reporter spots from the continents you check. DX Feed spots follow the DX Feed scope instead. Clear a continent to show it again.

## Themes

**Settings → Display** chooses Dark or Light. The selected band bar is gold on the dark theme and a darker gold-brown on the light theme, so it stays visible.

## Solar numbers

When NOAA is on, the header shows the planetary K-index and the solar flux. Those numbers are global NOAA values. They do not change the ranking. Turn NOAA off under **Settings → Sources** if you do not want them.

K and SFI are colored separately. While a value is waiting or unavailable, it stays muted gray.

- **K index:** below 3 is green (**quiet**), 3 to below 5 is gold (**unsettled**), and 5 and up is red (**storm**).
- **SFI:** 120 and up is green (**good**), 90 to below 120 is gold (**fair**), and below 90 is red (**poor**).

Hover K or SFI to see the condition word, the NOAA observation time, and when BandPulse last checked. BandPulse reads the newest NOAA planetary K reading and the newest 2800 MHz solar-flux reading. NOAA is fetched when the app starts and again every 5 minutes. If a fetch fails, BandPulse keeps the last good numbers, shows unavailable only when it has never received a reading, and retries in 30 seconds.

## Local conditions estimate

Near the solar numbers, BandPulse shows whether your home grid is in **Day**, **Grayline**, or **Night**, plus sunrise and sunset in UTC. Grayline is the short period around sunrise and sunset, when the sun is within 6° of the horizon.

Under the header, an **Estimate** strip rates four band groups: **80–40**, **30–20**, **17–15**, and **12–10**. Each group is **Good**, **Fair**, or **Poor**, colored green, gold, or red. The estimate uses SFI, K index, sun elevation at your grid, season and hemisphere, and geomagnetic latitude, because a K storm hits higher latitudes harder. Hover a group for the inputs behind that rating.

This is a local operating estimate, not a forecast and not a guarantee of an opening. Live spots still decide the band ranking. The estimate updates when you change the grid, when new NOAA numbers arrive, and every 3 minutes while BandPulse is open.

## Updates

**Settings → About** shows the logo, version, version date, copyright, website, GitHub link, how-to guide, and data-source credits. **Check for updates automatically on startup** is on by default. **Check for updates** looks at GitHub Releases, and **Download & install update** appears when a newer release is found.

On Windows, if a newer release is found, the toolbar shows **Update**. BandPulse downloads the Setup installer, checks the SHA-256 digest, and then starts the installer. On Linux, the release page opens instead. If no public release is available yet, the check fails quietly and BandPulse keeps running.

## Status bar

The bottom line shows whether BandPulse is connecting, live, reconnecting, or offline, plus your grid, radius, and spot count. The right side shows each source.

PSK Reporter reconnects on its own. The HTTP query used for a quick start runs at most once every five minutes, including across restarts. Recent spots are cached, so a restart is not empty. The cache is only a head start. The trend still waits for live coverage.

## Troubleshooting

**The first-run window keeps asking for a grid.** Enter a 4- or 6-character Maidenhead grid, such as `EM48` or `EM48ab`. Letters I and beyond, and digits outside the Maidenhead pattern, are rejected.

**No bands appear.** Confirm the grid, click Apply, and wait for spots. A short radius and **Heard in my area** can be quiet if few receivers near you are reporting. Try **Both**, a longer time range, or a larger radius.

**Every band says collecting.** That is normal after startup or after the live feed reconnects, until the trend has enough live coverage. A 15, 30, or 60 minute window waits about 10 minutes. A 5 or 10 minute window waits only for that shorter time.

**DX Feeds stay off or say to set a callsign.** Enter your callsign in Settings → Station, turn DX Feeds on, enable at least one server, and save.

**DX Feeds are live, but the table shows only PSK Reporter rows.** Read the status line. The cluster spots may be outside the time range, the mode filter, or the DX Feed scope. Approximate spotters are marked `~`. If the login was refused, another session is using that callsign.

**A cluster login is refused.** Close other programs logged in with the same call, then save Settings again or wait for the reconnect.

**QRZ lookup does not open a browser.** On Windows, set a default browser. On Linux, BandPulse tries `xdg-open`, then `gio open`. Install one of those if neither is present.

**QRZ details stay empty or say the login failed.** In-app details need a QRZ XML subscription, not only a free QRZ account. Check the username and password with **Settings → QRZ → Test**. The browser page still works without that subscription.

**The How-to button does nothing.** The guide should be in the `Docs` folder next to the program: `BandPulse-HOWTO.pdf`, or `HOWTO.md` if the PDF is not there. Reinstall or unpack the build again if that folder is missing.

**Settings seem to have reset.** BandPulse reads `%LocalAppData%\SignalDxBandPulse` on Windows, or the matching local application-data folder on Linux. Starting a second copy with a different data folder will not show the first copy’s settings.

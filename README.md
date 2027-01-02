# Signal DX BandPulse

<p align="center">
  <img src="docs/BandPulse.png" width="128" height="128" alt="Signal DX BandPulse logo"/>
</p>

Windows and Linux desktop app that shows which amateur bands are most active near your station right now. Current version: **v1.0.3**.

**Download:** [BandPulse-Setup.exe](https://github.com/cjk9cjs-cyber/signal-dx-bandpulse/releases/latest/download/BandPulse-Setup.exe) · [BandPulse.exe](https://github.com/cjk9cjs-cyber/signal-dx-bandpulse/releases/latest/download/BandPulse.exe) · [BandPulse-HOWTO.pdf](https://github.com/cjk9cjs-cyber/signal-dx-bandpulse/releases/latest/download/BandPulse-HOWTO.pdf) · [All releases](https://github.com/cjk9cjs-cyber/signal-dx-bandpulse/releases)

**Operator guide:** [docs/HOWTO.md](docs/HOWTO.md). In the app, click **How-to**. The Windows installer and the Linux build include the guide, and a PDF copy when it has been generated.

BandPulse ranks bands by unique stations heard in your area, using live PSK Reporter spots. The Time control chooses how far back to count activity: 5 min, 10 min, 15 min, 30 min, or 60 min. NOAA SWPC solar numbers sit in the header as context. Optional DX Feeds can add CW/RTTY cluster spots without changing the PSK ranking. Double-click a spot to open in-app QRZ details when a QRZ login is saved, or the QRZ page in the default browser when it is not. In-app details need a QRZ XML subscription.

![Signal DX BandPulse showing band rankings for grid EM48](docs/screenshot.png)

## Run

```powershell
dotnet run --project src\BandPulse.App\BandPulse.App.csproj
```

First launch asks for your Maidenhead grid. Settings, wanted list, spot cache, and any imported ADIF log live under the local application-data folder `SignalDxBandPulse`.

## Windows build

```powershell
.\scripts\build-windows.ps1
```

Output: `artifacts\publish\win-x64\BandPulse.exe`

If Inno Setup 6 is installed:

```powershell
.\scripts\build-installer.ps1
```

## Linux publish

```powershell
.\scripts\publish-linux.ps1
```

## Tests

```powershell
dotnet test
```

## Data credits

Data from PSK Reporter by Philip Gladstone. Live spots from mqtt.pskreporter.info by Tom Fanning M0LTE. Solar data from NOAA SWPC. Country flags are the Digi Decoder PNG set; most match Flagcdn.com / Flagpedia.net. The UI uses Cascadia Mono. See THIRD-PARTY-NOTICES.md.

## Updates

On Windows, BandPulse can check GitHub Releases at startup (Settings → About has the toggle and a Check for updates button). When a newer release is found, the toolbar shows an Update badge. One-click install downloads `BandPulse-<version>-Setup.exe`, verifies the SHA-256 digest, then launches the installer. On Linux the release page opens instead. If the public repository has no release yet, the check fails quietly.

The updater expects the release workflow to attach:

- `BandPulse-<version>-Setup.exe`
- `BandPulse-Setup.exe`
- `BandPulse-<version>.exe`
- `BandPulse.exe`
- `BandPulse-HOWTO.pdf`
- `BandPulse-<version>-linux-x64.tar.gz`
- `SHA256SUMS.txt` with GNU `sha256sum` lines (`<64 hex>  <filename>`)

The updater installs from a Setup file. The standalone `BandPulse.exe` is a separate download and is not used for updates.

GitHub also publishes each asset digest as `sha256:<64 hex>`, which the updater prefers.

Copyright © 2026 CJ Schmit / SchmitForge Digital — K9CJS

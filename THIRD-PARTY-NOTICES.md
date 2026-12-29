# Third-party notices

Signal DX BandPulse uses the following third-party data, libraries, and artwork.

## PSK Reporter

Spot data comes from PSK Reporter, created by Philip Gladstone.
https://pskreporter.info/

The live MQTT feed at mqtt.pskreporter.info is operated by Tom Fanning, M0LTE.

BandPulse identifies itself as `SignalDXBandPulse` on the optional HTTP bootstrap query and does not poll that endpoint more often than once every five minutes.

## NOAA Space Weather Prediction Center

Planetary K-index and F10.7 solar flux are read from the public NOAA SWPC JSON services.
https://services.swpc.noaa.gov/

## Reverse Beacon Network and DX clusters

Optional DX Feeds connect as a receive-only telnet client. Reverse Beacon Network spots are provided by the Reverse Beacon Network. Cluster nodes are operated independently by their owners. BandPulse logs in with the callsign saved in Settings and never posts spots.

## flag-icons

Country flag SVGs are from flag-icons by Panayiotis Lipiridis, MIT License.
https://github.com/lipis/flag-icons

The MIT license text is included at `src/BandPulse.App/Assets/Flags/LICENSE`.

## NuGet packages

- Avalonia UI — MIT
- MQTTnet — MIT
- Svg.Skia / SkiaSharp — MIT
- xunit — Apache-2.0 (tests only)

## Original artwork and audio

`wanted-alert.wav` is an original SchmitForge Digital / K9CJS asset reused from Signal DX Digi Decoder. The BandPulse logo (`BandPulse.svg`, `BandPulse.png`, `BandPulse.ico`) is original artwork for this app.

## Not bundled

This repository does not include CALL3.TXT or the Digi Decoder flag PNG set. Callsign-to-grid lookup falls back to a decoded Maidenhead grid or a prefix approximation. US state names from a grid are omitted unless a redistributable boundary file is added later.

Signal DX Digi Decoder does not include a LICENSE file. This repository likewise does not add one.

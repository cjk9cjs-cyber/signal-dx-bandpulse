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

## Country flags

BandPulse ships the same flag PNG set used by Signal DX Digi Decoder (`Assets/Flags`). Digi Decoder's git history adds those files in the Band Activity flags commit and later Scotland and prefix-fix commits, without naming an upstream package.

247 of the 248 PNGs are byte-identical to the 40-pixel-wide PNGs served by Flagcdn.com. Flagpedia.net, which operates Flagcdn, says those images are based on vector files from Wikimedia Commons and asks for a backlink to https://flagpedia.net. The Scotland flag (`gb-sct.png`, 80×48) is the Digi Decoder file and did not match the current Flagcdn Scotland PNGs checked for this notice.

https://flagcdn.com/
https://flagpedia.net/

## Cascadia Mono

The UI uses Cascadia Mono, the same family Digi Decoder requests (`Cascadia Mono, Consolas, Courier New`). Digi Decoder does not bundle font files. BandPulse includes Cascadia Mono Regular, SemiBold, and Bold from Microsoft's Cascadia Code release v2407.24 so Linux can use the same face. The fonts are licensed under the SIL Open Font License 1.1. The license text is at `src/BandPulse.App/Assets/Fonts/OFL.txt`.

https://github.com/microsoft/cascadia-code

## NuGet packages

- Avalonia UI — MIT
- MQTTnet — MIT
- xunit — Apache-2.0 (tests only)

## Original artwork and audio

`wanted-alert.wav` is an original SchmitForge Digital / K9CJS asset reused from Signal DX Digi Decoder. The BandPulse logo (`BandPulse.svg`, `BandPulse.png`, `BandPulse.ico`) is original artwork for this app.

## Not bundled

This repository does not include CALL3.TXT. Callsign-to-grid lookup falls back to a decoded Maidenhead grid or a prefix approximation. US state names from a grid are omitted unless a redistributable boundary file is added later.

Signal DX Digi Decoder does not include a LICENSE file. This repository likewise does not add one.

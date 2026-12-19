# Third-party notices

## xbox-cloud-save-downloader

SanLauncher's Xbox cloud save reader (`src/SanLauncher/Xbox/XboxAuth.cs` and `XboxCloud.cs`) is a C# port
of the sign-in and read-only Connected Storage protocol from
[ardax12/xbox-cloud-save-downloader](https://github.com/ardax12/xbox-cloud-save-downloader)
(commit `22a115878fec89010f3fd988666d2f5b2bcd273b`).

```
MIT License

Copyright (c) 2026 Arda Günaydın

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## VIctory-NVIDIA

SanLauncher does not include VIctory. It starts a `victory.exe` the user points to, or clones and
builds [trustno1-coder/VIctory-NVIDIA](https://github.com/trustno1-coder/VIctory-NVIDIA)
(GPL-3.0) from source on the user's machine. The save container layout SanLauncher reads and writes
follows VIctory's `crates/victory-hle/src/modules/xgamesave.rs`.

## GSAP

`src/SanLauncher/ui/vendor/gsap.min.js` is GSAP 3.15.1 by GreenSock (now part of Webflow), used for
the UI's animations under GSAP's "Standard 'no charge' license": https://gsap.com/standard-license

## Liquid Glass UI

`src/SanLauncher/ui/vendor/liquid-glass.js` and `liquid-glass.css` are built from Liquid Glass UI by
Bilal Abdullah Gürşen, MIT license (https://github.com/bilalgursen/liquid-glass), commit eb79ea7, with
React and React DOM by Meta (MIT) and Tailwind CSS utilities (MIT) inside. How to rebuild them:
`tools/liquid-glass/README.md`. The page wave of its `glass-sweep.ts` includes Jakub Antalik's
Distortion Waves (MIT) and an effect ported from glimm (glimm.dev, MIT, Noman Ijaz), as credited there.

## QR Code Generator

`src/SanLauncher/ui/vendor/qrcode.js` is qrcode-generator 1.4.4 by Kazuhiko Arase, MIT license
(https://github.com/kazuhikoarase/qrcode-generator). It draws the donation page's QR code from the address
text. "QR Code" is a registered trademark of DENSO WAVE INCORPORATED.

## Fonts and icons

- `src/SanLauncher/ui/fonts/inter.woff2`: Inter by Rasmus Andersson, SIL Open Font License 1.1
  (https://github.com/rsms/inter). Latin subset as served by Google Fonts.
- `src/SanLauncher/ui/fonts/limelight.woff2`: Limelight by Eduardo Tunni, SIL Open Font License 1.1
  (https://fonts.google.com/specimen/Limelight). Used for the SanLauncher name in the logo.
- `src/SanLauncher/ui/solar.js`: icons from Solar Icon Set by 480 Design, CC BY 4.0
  (https://www.figma.com/community/file/1166831539721848736), Bold style; plus the Xbox logo from
  Simple Icons, CC0 1.0 (https://simpleicons.org): the Xbox, GitHub, GameBanana, Discord, YouTube, Ko-fi,
  PayPal, Pix, Visa, Mastercard, Tether and Solana logos. The LivePix logo (`ui/img/livepix.svg`) comes from livepix.gg and
  only marks the button that leads there. All of these are trademarks of their owners; SanLauncher is not
  affiliated with any of them.

## Microsoft Edge WebView2

The UI runs in the Microsoft Edge WebView2 Runtime (part of Windows 10/11) through the
`Microsoft.Web.WebView2` NuGet package (Microsoft, BSD-style license).

## Game art

No game art, logos or files are included in this repository or in SanLauncher.exe.
- **Official artwork**: when enabled (Settings, on by default), SanLauncher reads Rockstar Games'
  public page https://www.rockstargames.com/VI/media/artwork-wallpapers and downloads the artwork
  from Rockstar's servers into the user's own cache (`%LOCALAPPDATA%\SanLauncher\art`), as a browser
  would, to show it as the background. © Rockstar Games; SanLauncher credits it on screen.
- **The game tile and splash** are read from the user's own copy of the game (`xbs_logo_480.png`,
  `xbs_splash.png`).
- **Extra backgrounds** come from an optional folder of the user's own images.

# Barcode Creator

Makes Code 128 barcodes for kit numbers, plus saved "wildcard" barcodes.

- Type a kit number (digits only) and get two kit barcodes: each is a prefix with the kit number added after it.
- Wildcards hold any value you set (up to 30 keyboard characters) and are remembered.
- On Android, a wildcard can also be filled by scanning a barcode with the camera.

Everything runs on the device, and nothing you enter or scan is sent anywhere. The original Android app
has no internet permission at all. The hybrid app uses the internet for one thing only: downloading its own
updates from this repository's GitHub releases (see [RELEASING.md](RELEASING.md)). Android's cloud backup is
turned off for both, so what they save on the phone is not copied to its Google account.

## Projects

The solution (`BarcodeLOC.slnx`) holds separate, independent apps:

| Folder | What it is |
| --- | --- |
| `BarcodeLOC/` | The original **Windows** app (WPF). |
| `BarcodeLOC.Android/` | The original **Android** app (.NET for Android, native screens). App ID `com.barcodeloc.app`. |
| `BarcodeLOC.Hybrid/` | A **.NET MAUI Blazor Hybrid** app: one project that builds for both Android and Windows, with the screens written in Blazor. App ID `com.barcodeloc.hybrid`. |
| `BarcodeLOC.Hybrid.Tests/` | Tests for the hybrid app (run on any OS). |

Each app is built, installed and updated on its own and keeps its own saved wildcards.
Because the hybrid app has its own app ID, it installs next to the original Android app instead of
replacing it. Both show up as "Barcode Creator" on the phone; the hybrid one has the dark barcode icon.

The original Windows and Android apps keep their original behaviour (fixed kit barcode prefixes, a fixed
three wildcards, and on Android camera scanning for Wildcard 3 only); open the solution in Visual Studio and
build them as before.

## The hybrid app (BarcodeLOC.Hybrid)

Same features as the original apps, with the kit barcode prefixes and the wildcards under your control.
Tap a barcode to change it; Enter saves, Esc cancels, and the Android back button closes the dialog.

- **Kit barcodes:** tap either box at the top to set the text that goes in front of the kit number (any keyboard
  text, up to 20 characters); the dialog shows what the barcode will read. No prefixes are built in: a new install
  starts with both boxes empty, so set them once. Clear empties a box again.
- Swipe between the wildcards (or use the arrows). Every wildcard is set the same way: on Android, scan a
  barcode with the camera or type a value; on Windows, type a value.
- **+ Add wildcard**, next to the carousel title, adds one at the end and opens it straight away.
  A new wildcard left empty is dropped again, so cancelling costs nothing. Up to 20 are kept.
- **Delete** in the dialog removes that wildcard; the last one left can only be cleared, not deleted.
- The kit barcode prefixes and the wildcards are saved on the device (for wildcards: the values and how many
  there are). Installing this update over an older build keeps the wildcards that were already there.
- **Updates (Android):** released versions update themselves from this repository's GitHub releases, like an app
  from the Play Store: a banner offers a new version, **Check for updates** at the bottom checks right away, and on
  Android 12 and newer updates install in the background. How to publish a version: [RELEASING.md](RELEASING.md).

```
BarcodeLOC.Hybrid/
  Barcodes/                     Code 128 encoder and the kit/wildcard rules (plain C#)
  Services/                     storage for wildcards and kit barcode prefixes, camera scanner interface, back button
  Updates/                      self-updating: the signed update file, downloads, and the update flow (plain C#)
  Components/                   the user interface (Blazor/Razor)
    Pages/Home.razor            the main screen
    BarcodeCard.razor           one barcode panel
    ValueEditor.razor           the dialog for changing a wildcard or a kit barcode prefix
    UpdatePanel.razor           the update banner, and the panel shown while an update installs
  wwwroot/                      page shell, styles (app.css) and drawing/input helpers (js/app.js)
  Platforms/Android/            Android start-up, the camera scanner (ScanActivity.cs) and the updater (AndroidUpdater.cs)
  Platforms/Windows/            Windows start-up
  Resources/                    app icon and splash screen
```

The barcodes are drawn on a canvas at the screen's real pixel size, with every bar a whole number
of pixels wide, so they stay sharp enough to scan from the screen.

### What you need

- Windows PC with **Visual Studio 2026** and the **.NET Multi-platform App UI development** workload
  (this installs the .NET 10 SDK and the Android SDK).
  Command line only: install the .NET 10 SDK, then `dotnet workload install maui`.
- Phones: Android 7.0 or newer with an up-to-date *Android System WebView* (updated through the Play Store).
- PCs: Windows 10 version 1809 or newer, or Windows 11 (the Edge WebView2 runtime they include is used).

### Run it while developing

Open `BarcodeLOC.slnx` in Visual Studio, set **BarcodeLOC.Hybrid** as the startup project, choose
**Windows Machine** or your Android phone/emulator in the run target list, and press F5.

On Android, these Debug builds install as a separate app, **Barcode Creator (test)**, next to the released one,
so testing never replaces the release on a phone or its saved data. They don't look for updates.

### Build the Android app (.apk)

To get a new version onto your phones, publish a release instead (see [RELEASING.md](RELEASING.md)): GitHub
builds and signs it, and the phones update themselves. To build an APK by hand:

```bash
dotnet publish BarcodeLOC.Hybrid/BarcodeLOC.Hybrid.csproj -f net10.0-android -c Release
```

The installable file is `BarcodeLOC.Hybrid/bin/Release/net10.0-android/publish/com.barcodeloc.hybrid-Signed.apk`.
Copy it to the phone and open it (allow "install unknown apps" for your file manager when asked),
or with the phone connected over USB:

```bash
adb install -r BarcodeLOC.Hybrid/bin/Release/net10.0-android/publish/com.barcodeloc.hybrid-Signed.apk
```

A hand-built APK is signed with the PC's own debug key unless you configure another one, and is version 1.0.0
unless you add `-p:Version=X.Y.Z`. Android only installs it over an earlier build with the same key and a lower
version.

### Build the Windows app

```bash
dotnet publish BarcodeLOC.Hybrid/BarcodeLOC.Hybrid.csproj -f net10.0-windows10.0.19041.0 -c Release -r win-x64 -p:SelfContained=true -p:WindowsAppSDKSelfContained=true
```

Copy the whole `BarcodeLOC.Hybrid/bin/Release/net10.0-windows10.0.19041.0/win-x64/publish/` folder to the PC
and run `BarcodeLOC.Hybrid.exe`. Nothing needs to be installed: .NET and the Windows App SDK are inside the folder.
The first time it runs, it copies in any wildcards saved by the original Windows app on that PC
(`%LOCALAPPDATA%\BarcodeLOC\wildcards.json`); it only reads that file, so the original app is unaffected.

### Tests

```bash
dotnet test BarcodeLOC.Hybrid.Tests
```

They check the Code 128 encoder (every generated barcode is decoded again with ZXing), the kit barcode
and wildcard rules, saving and loading the kit barcode prefixes and the wildcards (as they are added and deleted),
and updating: the signed update file is checked, a download with the wrong fingerprint is thrown away, and the
banner and update panel go through the right steps.

### Troubleshooting

- **Android shows a blank white screen:** update *Android System WebView* (and Chrome) from the Play Store.
- **Updates don't arrive, or won't install:** see Troubleshooting in [RELEASING.md](RELEASING.md).
- **Build error NU1605 (package downgrade) after a Visual Studio update:** raise the version of
  `Microsoft.AspNetCore.Components.WebView` in `BarcodeLOC.Hybrid.csproj` to the one named in the error.
  It is pinned to pick up a security fix in a package Blazor depends on.

## License

Copyright (c) 2026 Anthony Cubillas. All rights reserved; see [LICENSE](LICENSE).
Third-party components and their licenses are listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

# Barcode Creator

Makes Code 128 barcodes for kit numbers, plus three saved "wildcard" barcodes.
One .NET MAUI Blazor Hybrid app for **Android** and **Windows**.

- Type a kit number (digits only) and get two barcodes: `KITWA<number>` and `KITIN<number>`.
- Three wildcards hold any value you set (up to 30 keyboard characters) and are remembered.
  Swipe between them (or use the arrows) and tap one to change it.
- On Android, Wildcard 3 can also be filled by scanning a barcode with the camera.

Everything runs on the device. There are no online services, and the Android app does not
request internet permission, so it cannot send anything off the phone.

## Project layout

```
BarcodeLOC/                     the app (one project for Android and Windows)
  Barcodes/                     Code 128 encoder and the kit/wildcard rules (plain C#)
  Services/                     wildcard storage, camera scanner interface, back button
  Components/                   the user interface (Blazor/Razor)
    Pages/Home.razor            the main screen
    BarcodeCard.razor           one barcode panel
    WildcardEditor.razor        the "change wildcard" dialog
  wwwroot/                      page shell, styles (app.css) and drawing/input helpers (js/app.js)
  Platforms/Android/            Android start-up and the camera scanner (ScanActivity.cs)
  Platforms/Windows/            Windows start-up
  Resources/                    app icon and splash screen
BarcodeLOC.Tests/               tests (run on any OS)
```

The barcodes are drawn on a canvas at the screen's real pixel size, with every bar a whole number
of pixels wide, so they stay sharp enough to scan from the screen.

## What you need

- Windows PC with **Visual Studio 2026** and the **.NET Multi-platform App UI development** workload
  (this installs the .NET 10 SDK and the Android SDK).
  Command line only: install the .NET 10 SDK, then `dotnet workload install maui`.
- Phones: Android 7.0 or newer with an up-to-date *Android System WebView* (updated through the Play Store).
- PCs: Windows 10 version 1809 or newer, or Windows 11 (the Edge WebView2 runtime they include is used).

## Run it while developing

Open `BarcodeLOC.slnx` in Visual Studio, choose **Windows Machine** or your Android phone/emulator
in the run target list, and press F5.

## Build the Android app (.apk)

```bash
dotnet publish BarcodeLOC/BarcodeLOC.csproj -f net10.0-android -c Release
```

The installable file is `BarcodeLOC/bin/Release/net10.0-android/publish/com.barcodeloc.app-Signed.apk`.
Copy it to the phone and open it (allow "install unknown apps" for your file manager when asked),
or with the phone connected over USB:

```bash
adb install -r BarcodeLOC/bin/Release/net10.0-android/publish/com.barcodeloc.app-Signed.apk
```

**Updating phones that have the old Android app:** this version uses the same app ID
(`com.barcodeloc.app`) and a higher version number (2), so it installs over the old app and keeps the
saved wildcards. Android only allows that when both were signed with the same key. Release builds are
signed with the PC's own debug key unless you configure another one, so build on the same PC that built
the old app. If Android says the app conflicts with an existing one, uninstall the old app first
(the wildcards then have to be entered again).

## Build the Windows app

```bash
dotnet publish BarcodeLOC/BarcodeLOC.csproj -f net10.0-windows10.0.19041.0 -c Release -r win-x64 -p:SelfContained=true -p:WindowsAppSDKSelfContained=true
```

Copy the whole `BarcodeLOC/bin/Release/net10.0-windows10.0.19041.0/win-x64/publish/` folder to the PC
and run `BarcodeLOC.exe`. Nothing needs to be installed: .NET and the Windows App SDK are inside the folder.
The first time it runs, it copies the wildcards saved by the old Windows app
(`%LOCALAPPDATA%\BarcodeLOC\wildcards.json`), if there are any.

## Tests

```bash
dotnet test BarcodeLOC.Tests
```

They check the Code 128 encoder (every generated barcode is decoded again with ZXing), the kit number
and wildcard rules, and saving/loading wildcards, including reading the old apps' saved values.

## Troubleshooting

- **Android shows a blank white screen:** update *Android System WebView* (and Chrome) from the Play Store.
- **Blank screen only in Release builds, while Debug works:** Debug builds automatically get internet
  permission (Visual Studio needs it to debug), Release builds do not. The app's pages are served from
  inside the app and should not need it; if a particular phone does, add
  `<uses-permission android:name="android.permission.INTERNET" />` to
  `Platforms/Android/AndroidManifest.xml`. The app still makes no network requests.
- **Build error NU1605 (package downgrade) after a Visual Studio update:** raise the version of
  `Microsoft.AspNetCore.Components.WebView` in `BarcodeLOC.csproj` to the one named in the error.
  It is pinned to pick up a security fix in a package Blazor depends on.

## License

Copyright (c) 2026 Anthony Cubillas. All rights reserved; see [LICENSE](LICENSE).
Third-party components and their licenses are listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

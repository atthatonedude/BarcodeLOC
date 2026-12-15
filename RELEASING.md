# Releasing Barcode Creator to your phones

The hybrid app (`BarcodeLOC.Hybrid`) updates itself on Android, much like an app from the Play Store, from
this repository's GitHub Releases page. No server and no Google account are needed.

## How it works

1. **You publish a version**: push a version tag, or run the Release workflow on GitHub (see below).
2. **GitHub builds it** (`.github/workflows/release.yml`): runs the tests, builds the APK, signs it with your
   Android key, and publishes it as a release of this repository, with a small `update.json` that says which
   version it is. `update.json` is signed with your update key.
3. **The phones find it**:
   - when the app is opened (at most every 6 hours), and twice a day in the background;
   - right away when you tap **Check for updates** at the bottom of the app.
4. **The phones install it**:
   - When the app is open, a banner offers the update: **Update** installs it, **Later** hides it until the next
     version (or the next **Check for updates**).
   - In the background, on Android 12 and newer, the new version installs without a tap, as long as the app isn't
     on screen.
   - On Android 11 and older, Android always asks before installing; the banner offers the update when the app is
     next opened.
   - The first time, Android asks you to allow Barcode Creator to install apps (**Install unknown apps**). Allow it
     once; after that it isn't asked again.
   - A **required** update covers the app until it is installed (for when an old version must not be used any more).

**Safety.** A phone only installs an update when all of these hold:
- `update.json` is signed with your update-signing key, whose public half is built into the app;
- the APK's size and SHA-256 fingerprint match what `update.json` says;
- Android checks that the APK is signed with the same Android key as the installed app.

So nobody else can push an update to your phones, even with access to the download. The app only downloads:
nothing you enter, and nothing about the phone, is sent anywhere.

Only Release builds look for updates. Visual Studio's Debug builds (F5) never do, and they install as a separate
app, **Barcode Creator (test)**, so testing never replaces the released app on a phone or touches its saved data.

## One-time setup

On your PC, with the latest code of this repository:

1. Optional but easiest: install the [GitHub CLI](https://cli.github.com) and sign in with `gh auth login`, so the
   script can save the secrets for you.
2. Run the setup script from the repository folder:

   ```bash
   powershell -ExecutionPolicy Bypass -File tools\setup-release-keys.ps1
   ```

   It asks whether to sign releases with your **Visual Studio key**: the key that signed the app already on your
   phones.
   - **Yes (recommended here):** phones update over the app they already have, and keep their saved wildcards and
     kit barcode prefixes. The script copies that key into your key folder.
   - **No:** it creates a new release key, a little safer because its password is yours rather than the well-known
     `android`. Phones then uninstall the app once and install the first release by hand (saved data is lost
     that one time).

   It also creates the **update-signing key**, writes its public half to `update-public-key.pem`, and saves the
   secrets `ANDROID_KEYSTORE_BASE64`, `ANDROID_KEYSTORE_PASSWORD`, `UPDATE_SIGNING_KEY` and the variable
   `ANDROID_KEY_ALIAS` in the repository's **Settings → Secrets and variables → Actions**. Without the GitHub CLI
   it lists what to add there by hand.
3. Commit and push `update-public-key.pem`. It is meant to be public.
4. **Back up the key folder** (`%USERPROFILE%\BarcodeLOC-keys`) somewhere safe, such as a password manager or a USB
   drive. Never commit it or share it. If the keys are lost, the phones can't be updated any more: each one needs
   the app uninstalled and installed again by hand.

## Publishing a version

Versions are `major.minor.patch`, such as `1.1.0`, and each release must be higher than the last.

- **From your PC:** tag the commit and push the tag. The tag message becomes the "what's new" text on the phones.

  ```bash
  git tag -a v1.1.0 -m "Kit barcode prefixes can be set"
  ```

  ```bash
  git push origin v1.1.0
  ```

- **From GitHub:** **Actions → Release → Run workflow**. Enter the version (or leave it empty to add 1 to the last
  number) and what changed.

To make an update **required**, put `[required]` in the tag message, or tick **Required** when running the
workflow. Phones below that version must install it before the app can be used again.

The run takes several minutes. Then the release appears under **Releases** on the repository page, and phones pick it
up as described above.

## The first release on each phone

Phones only start updating themselves once they run a release build. Install the first release by hand:

1. On the phone, open this repository's **Releases** page in the browser and download `BarcodeCreator-<version>.apk`
   from the newest release.
2. Open the downloaded file and install it. Allow your browser or file manager to install apps if Android asks.
   - If you set up with the **Visual Studio key**, it installs over the app you have, keeping its data.
   - With a **new key**, first uninstall Barcode Creator, then install it.
3. Open Barcode Creator. The bottom of the screen now shows **Check for updates**.

## Troubleshooting

- **The Release workflow says "Release setup is incomplete":** run the setup script (above), and check the secrets
  under **Settings → Secrets and variables → Actions**.
- **"The UPDATE_SIGNING_KEY secret does not match update-public-key.pem":** the committed public key and the secret
  come from different key pairs. Run the setup script again: it keeps your keys and saves the matching secret.
- **"Android refused the update because it isn't signed with the same key":** the phone has an app signed with a
  different Android key (for example built on another PC). Uninstall it and install the newest release by hand.
- **"Android blocked the update":** on Samsung phones, turn off **Auto Blocker** (Settings → Security and privacy →
  Auto Blocker), or allow Barcode Creator to install apps when asked.
- **Play Protect warns about the app:** apps installed from outside the Play Store can trigger this. Choose to
  install anyway (or **More details → Install anyway**).
- **Nothing happens on Android 11 or older:** those versions always ask before installing; open the app and tap
  **Update** in the banner.
- **Visual Studio's F5 put a second app on the phone:** that is **Barcode Creator (test)**, the Debug build. It is
  separate on purpose; uninstall it whenever you like.

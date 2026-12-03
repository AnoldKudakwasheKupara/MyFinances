# MyFinances for Android: the APK

One file, `MyFinances.apk`. Copy it to a phone, install it, sign in, and
it syncs with the website. After that it keeps itself up to date, the
same way Fiscal Star does: no Play Store needed.

## Installing it on a phone

1. Get `MyFinances.apk` onto the phone: from
   `MyFinances/wwwroot/app/MyFinances.apk` over USB, WhatsApp, email or
   Google Drive, or by opening `https://myfinances-rm5j.onrender.com/app/MyFinances.apk`
   in the phone's browser once the website is live.
2. Tap the file. Android asks once to allow installing from that app
   (Files, Chrome…): allow it, then tap **Install**.
3. Open MyFinances and sign in with your website account. The website's
   address is built in, so there is nothing to set up.

## How updates reach phones

- The app asks the website for `app/latest.json` when it opens, when it
  comes back to the front, and at most every six hours.
- If that file lists a higher version, the app downloads the new APK in
  the background and checks its SHA-256 fingerprint against the one in
  `latest.json`. A damaged or altered download is thrown away.
- When the download is ready, the dashboard (or the sign-in page) shows
  **Install**. Tapping it opens Android's "Do you want to update this
  app?"; one tap on **Update** and it's done. Data and the sign-in stay.
- The first update on each phone, Android asks once to "Allow from this
  source" for MyFinances.
- Android never lets an app replace itself without that one tap; only
  the Play Store can.
- **Settings → App version** shows the version and has **Check for updates**.

## Releasing a new version

```powershell
powershell -File scripts\release-apk.ps1
```

It raises the version (1.0 → 1.1, and the build number by one), builds
the APK for `https://myfinances-rm5j.onrender.com`, signs it, and writes
`MyFinances/wwwroot/app/MyFinances.apk` and `latest.json`. Then commit
and push; when Render has redeployed, every phone picks it up.

- A particular version: `-Version 2.0`.
- Another website: `-Server https://…` (the address is built into the APK).

## The signing key

Every version must be signed with the same key, or phones refuse the
update. It was made once with `scripts\android-signing-key.ps1` and lives
**outside the repository**, in `%USERPROFILE%\.myfinances`:

| File | What |
| --- | --- |
| `myfinances-upload.keystore` | The key |
| `signing.json` | Where it is, its alias and its password |

**Back up that folder** (a password manager, a USB stick). If it's lost,
phones can only get new versions by uninstalling the app first, which
loses anything not yet synced. `release-apk.ps1` reads it by itself.

## What it needs from the website

- The website must be live, over https, with this version deployed:
  the app API and `app/` files only exist from this branch on. Until
  then the APK installs and opens, but can't sign in or sync.
- `app/latest.json` and the APK are served with `Cache-Control: no-cache`
  so phones always see the newest version.
- The APK is about 28 MB and is committed with each release, so the
  repository grows by that much per version.

## Google Play, later

The same release build also makes an `.aab` for Google Play if you ever
want the Play Store: a developer account (one-off US$25), **Create app**
with package `com.myfinances.app`, then upload the `.aab` under
**Testing → Internal testing**. Not needed for the APK route above.

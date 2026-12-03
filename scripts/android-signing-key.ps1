# Makes the key that signs the MyFinances APK, once per app, ever.
#
# Every version of the APK must be signed with this same key, or phones
# refuse the update. It is kept OUTSIDE this repository, in
#   %USERPROFILE%\.myfinances\myfinances-upload.keystore
# with its random password in signing.json next to it. Back up that
# folder (a password manager, a USB stick): lose it and phones can only
# get a new version by uninstalling the app first.
#
#   powershell -File scripts\android-signing-key.ps1
#
# scripts\release-apk.ps1 then finds the key by itself.

param(
	[string]$Folder = "$HOME\.myfinances",
	[string]$Alias = "myfinances-upload"
)

$ErrorActionPreference = "Stop"

$keystore = Join-Path $Folder "myfinances-upload.keystore"
$settings = Join-Path $Folder "signing.json"

if (Test-Path $keystore) {
	Write-Host "There is already a key at $keystore. Not replacing it."
	exit 1
}

$keytool = (Get-Command keytool -ErrorAction SilentlyContinue).Source
if (-not $keytool -and $env:JAVA_HOME) { $keytool = Join-Path $env:JAVA_HOME "bin\keytool.exe" }
if (-not $keytool) {
	$keytool = Get-ChildItem "C:\Program Files\Microsoft\jdk-*\bin\keytool.exe", "C:\Program Files\Java\*\bin\keytool.exe" -ErrorAction SilentlyContinue |
		Select-Object -First 1 -ExpandProperty FullName
}
if (-not $keytool) { throw "keytool not found: install JDK 17 or set JAVA_HOME." }

New-Item -ItemType Directory -Force $Folder | Out-Null

# A long random password, never shown: it only ever lives in signing.json.
$bytes = New-Object byte[] 24
[Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
$password = [Convert]::ToBase64String($bytes).Replace("+", "x").Replace("/", "y").Replace("=", "")

$env:MYFINANCES_NEW_KEY_PASSWORD = $password
# keytool reports progress on stderr, which Windows PowerShell 5 would
# otherwise treat as a failure.
$ErrorActionPreference = "Continue"
try {
	& $keytool -genkeypair -keystore $keystore -alias $Alias -keyalg RSA -keysize 4096 -validity 10000 `
		-dname "CN=MyFinances, O=MyFinances" `
		-storepass:env MYFINANCES_NEW_KEY_PASSWORD -keypass:env MYFINANCES_NEW_KEY_PASSWORD 2>&1 | Out-Null
}
finally {
	Remove-Item Env:\MYFINANCES_NEW_KEY_PASSWORD -ErrorAction SilentlyContinue
	$ErrorActionPreference = "Stop"
}

if (-not (Test-Path $keystore)) { throw "keytool did not make the key." }

@{ keystore = $keystore; alias = $Alias; password = $password } | ConvertTo-Json | Set-Content $settings -Encoding UTF8

# Only this Windows user may read the folder.
icacls $Folder /inheritance:r /grant:r "$($env:USERNAME):(OI)(CI)F" | Out-Null

Write-Host "Made the signing key in $Folder. Back up that folder; it is not in the repository."

# Builds a new version of the MyFinances APK and puts it on the website,
# where phones find it and update themselves.
#
#   powershell -File scripts\release-apk.ps1            # next version, e.g. 1.0 -> 1.1
#   powershell -File scripts\release-apk.ps1 -Version 2.0
#
# What it does:
#   1. Raises the version in MyFinances.Mobile.csproj (the whole number
#      phones compare goes up by one every time).
#   2. Builds the APK for the live website (-Server), signed with the key
#      from scripts\android-signing-key.ps1.
#   3. Copies it to MyFinances\wwwroot\app\MyFinances.apk and writes
#      app\latest.json with its version and SHA-256.
# Then commit and push: once the website redeploys, every installed app
# downloads the new version within a few hours and offers Install.
#
# The same file is the one to copy to a new phone the first time.

param(
	[string]$Version,
	[string]$Server = "https://myfinances-rm5j.onrender.com",
	[string]$KeyFolder = "$HOME\.myfinances"
)

$ErrorActionPreference = "Stop"

$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root "MyFinances.Mobile\MyFinances.Mobile.csproj"
$appFolder = Join-Path $root "MyFinances\wwwroot\app"
$signing = Join-Path $KeyFolder "signing.json"

if (-not (Test-Path $signing)) {
	throw "No signing key in $KeyFolder. Run scripts\android-signing-key.ps1 once first (or restore the backed-up folder)."
}

$key = Get-Content $signing -Raw | ConvertFrom-Json

# ---------- 1. The next version ----------

[xml]$xml = Get-Content $project -Raw -Encoding UTF8
$code = [int]($xml.Project.PropertyGroup.ApplicationVersion | Where-Object { $_ } | Select-Object -First 1)
$display = [string]($xml.Project.PropertyGroup.ApplicationDisplayVersion | Where-Object { $_ } | Select-Object -First 1)

$newCode = $code + 1

if (-not $Version) {
	$parts = $display.Split(".")
	$parts[-1] = [string]([int]$parts[-1] + 1)
	$Version = $parts -join "."
}

# Read and write as UTF-8: Windows PowerShell 5 would otherwise read it
# as the ANSI code page and every release would garble any non-ASCII text.
$text = Get-Content $project -Raw -Encoding UTF8
$text = $text -replace "<ApplicationVersion>\d+</ApplicationVersion>", "<ApplicationVersion>$newCode</ApplicationVersion>"
$text = $text -replace "<ApplicationDisplayVersion>[^<]+</ApplicationDisplayVersion>", "<ApplicationDisplayVersion>$Version</ApplicationDisplayVersion>"
[IO.File]::WriteAllText($project, $text, (New-Object System.Text.UTF8Encoding $false))

Write-Host "MyFinances $Version ($newCode) for $Server"

# ---------- 2. Build and sign ----------

$env:MYFINANCES_KEY_PASSWORD = $key.password
$out = Join-Path ([IO.Path]::GetTempPath()) "myfinances-apk-$newCode"

try {
	dotnet publish $project -c Release -f net10.0-android `
		-p:AndroidPackageFormats=apk `
		"-p:MyFinancesServer=$Server" `
		"-p:MYFINANCES_KEYSTORE=$($key.keystore)" `
		"-p:MYFINANCES_KEY_ALIAS=$($key.alias)" `
		-o $out

	if ($LASTEXITCODE -ne 0) { throw "The build failed." }
}
finally {
	Remove-Item Env:\MYFINANCES_KEY_PASSWORD -ErrorAction SilentlyContinue
}

$apk = Get-ChildItem $out -Filter "*-Signed.apk" | Select-Object -First 1
if (-not $apk) { throw "No signed APK in $out." }

# ---------- 3. On the website ----------

New-Item -ItemType Directory -Force $appFolder | Out-Null
$target = Join-Path $appFolder "MyFinances.apk"
Copy-Item $apk.FullName $target -Force

$sha = (Get-FileHash $target -Algorithm SHA256).Hash.ToLowerInvariant()

@{
	android = [ordered]@{
		versionCode = $newCode
		version = $Version
		path = "MyFinances.apk"
		sha256 = $sha
	}
} | ConvertTo-Json | Set-Content (Join-Path $appFolder "latest.json") -Encoding ASCII

Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue

$size = [math]::Round((Get-Item $target).Length / 1MB, 1)
Write-Host ""
Write-Host "Ready: $target ($size MB)"
Write-Host "Copy that file to a phone to install it. Commit and push to put it on the website; installed apps update themselves."

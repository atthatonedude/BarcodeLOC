<#
.SYNOPSIS
  One-time setup of the keys releases are signed with. Run it on your PC, from the repository folder:

      powershell -ExecutionPolicy Bypass -File tools\setup-release-keys.ps1

.DESCRIPTION
  1. Android signing key. Every APK is signed with it, and Android only installs an update over the app if it is
     signed with the same key. By default the script offers your Visual Studio key (the one that signed the app
     already on your phones), so those phones update without reinstalling. Or it creates a new release key.
  2. Update-signing key. The app only accepts an update.json signed with it, so nobody else can push an update to
     your phones. Its public half is written to update-public-key.pem in the repository: commit that file.
  3. Saves both keys, and the keystore password, as GitHub Actions secrets of the repository (needs the GitHub CLI,
     gh, installed and signed in; otherwise it tells you what to add by hand).

  The private keys are kept in a folder OUTSIDE the repository (default: %USERPROFILE%\BarcodeLOC-keys).
  BACK THAT FOLDER UP somewhere safe. If a key is lost, every phone needs a manual reinstall.
  Running the script again keeps existing keys and just saves the secrets again.

.PARAMETER AndroidKeystore
  Use this keystore instead of asking (for example a release key you already have).

.PARAMETER NewKey
  Create a new release key instead of offering the Visual Studio key.
#>
param(
    [string] $KeyFolder = (Join-Path $env:USERPROFILE 'BarcodeLOC-keys'),
    [string] $Repo = 'atthatonedude/BarcodeLOC',
    [string] $AndroidKeystore,
    [string] $AndroidKeyAlias,
    [switch] $NewKey
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

function Read-Secret([string] $Prompt) {
    $secure = Read-Host -AsSecureString $Prompt
    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try { [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
}

function Find-Keytool {
    $found = Get-Command keytool -ErrorAction SilentlyContinue
    if ($found) { return $found.Source }
    $candidates = @()
    if ($env:JAVA_HOME) { $candidates += Join-Path $env:JAVA_HOME 'bin\keytool.exe' }
    $candidates += Get-ChildItem 'C:\Program Files\Android\openjdk\*\bin\keytool.exe', 'C:\Program Files\Microsoft\jdk-*\bin\keytool.exe' -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending | ForEach-Object { $_.FullName }
    foreach ($candidate in $candidates) { if (Test-Path $candidate) { return $candidate } }
    throw 'keytool.exe was not found. It comes with the JDK Visual Studio installs for Android (C:\Program Files\Android\openjdk).'
}

# Runs a program with its output hidden and returns whether it succeeded. (Windows PowerShell would otherwise
# treat anything the program writes to stderr as a script error.)
function Test-Command([scriptblock] $Command) {
    $saved = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { & $Command *> $null; return $LASTEXITCODE -eq 0 }
    catch { return $false }
    finally { $ErrorActionPreference = $saved }
}

function Test-KeystorePassword([string] $Path, [string] $Alias, [string] $Password) {
    $keytool = Find-Keytool
    $env:BARCODELOC_KEY_PASSWORD = $Password
    try { return Test-Command { & $keytool -list -keystore $Path -alias $Alias -storepass:env BARCODELOC_KEY_PASSWORD } }
    finally { Remove-Item Env:BARCODELOC_KEY_PASSWORD -ErrorAction SilentlyContinue }
}

New-Item -ItemType Directory -Force -Path $KeyFolder | Out-Null
$savedChoice = Join-Path $KeyFolder 'android-key.txt'   # remembers which key was chosen (alias), no secrets

# ---- 1. Android signing key ----
Write-Host "`n1. Android signing key" -ForegroundColor Cyan
$studioKeystore = Join-Path $env:LOCALAPPDATA 'Xamarin\Mono for Android\debug.keystore'
$studioBackup = Join-Path $KeyFolder 'visual-studio-debug.keystore'
$releaseKeystore = Join-Path $KeyFolder 'barcodeloc-release.keystore'
$password = $null

if ($AndroidKeystore) {
    $keystore = (Resolve-Path $AndroidKeystore).Path
    if (-not $AndroidKeyAlias) { $AndroidKeyAlias = 'barcodeloc' }
}
elseif (Test-Path $studioBackup) {
    Write-Host "Keeping the Visual Studio key chosen earlier: $studioBackup"
    $keystore = $studioBackup; $AndroidKeyAlias = 'androiddebugkey'; $password = 'android'
}
elseif (Test-Path $releaseKeystore) {
    Write-Host "Keeping the existing release key: $releaseKeystore"
    $keystore = $releaseKeystore; $AndroidKeyAlias = 'barcodeloc'
}
else {
    $useStudio = $false
    if (-not $NewKey -and (Test-Path $studioKeystore)) {
        Write-Host 'Your Visual Studio key signed the Barcode Creator already installed on your phones.'
        Write-Host 'Signing releases with it lets those phones update without reinstalling, so their saved wildcards'
        Write-Host 'and kit barcode prefixes are kept.'
        Write-Host 'A new release key is a little safer (its password is yours, not the well-known "android"),'
        Write-Host 'but phones then have to uninstall the app once and install the first release by hand.'
        $answer = Read-Host 'Use the Visual Studio key? [Y/n]'
        $useStudio = ($answer -eq '' -or $answer -match '^[Yy]')
    }

    if ($useStudio) {
        # A copy in the key folder, so it survives a reinstall of Visual Studio; back it up with the rest.
        Copy-Item $studioKeystore $studioBackup
        $keystore = $studioBackup; $AndroidKeyAlias = 'androiddebugkey'; $password = 'android'
        Write-Host "Copied the Visual Studio key to $studioBackup"
    }
    else {
        $keystore = $releaseKeystore; $AndroidKeyAlias = 'barcodeloc'
        do {
            $password = Read-Secret 'Choose a password for the new release key (at least 8 characters)'
            $confirm = Read-Secret 'Type it again'
            if ($password -ne $confirm) { Write-Host 'The passwords are different. Try again.' -ForegroundColor Yellow }
            elseif ($password.Length -lt 8) { Write-Host 'Use at least 8 characters.' -ForegroundColor Yellow }
        } while ($password -ne $confirm -or $password.Length -lt 8)

        $env:BARCODELOC_KEY_PASSWORD = $password
        try {
            & (Find-Keytool) -genkeypair -keystore $keystore -storetype PKCS12 -alias $AndroidKeyAlias `
                -keyalg RSA -keysize 4096 -validity 36500 -dname 'CN=Barcode Creator' -storepass:env BARCODELOC_KEY_PASSWORD
            if ($LASTEXITCODE -ne 0) { throw 'keytool could not create the keystore.' }
        }
        finally { Remove-Item Env:BARCODELOC_KEY_PASSWORD -ErrorAction SilentlyContinue }
        Write-Host "Created $keystore"
    }
}

if (-not $password) { $password = Read-Secret "Password of $keystore" }
if (-not (Test-KeystorePassword $keystore $AndroidKeyAlias $password)) {
    throw "The password is wrong, or the keystore has no key named '$AndroidKeyAlias'."
}
Set-Content -Path $savedChoice -Value "keystore=$keystore`r`nalias=$AndroidKeyAlias"

# ---- 2. Update-signing key ----
Write-Host "`n2. Update-signing key" -ForegroundColor Cyan
$privateKey = Join-Path $KeyFolder 'update-signing-private.pem'
$publicKey = Join-Path $root 'update-public-key.pem'
$releaseTool = Join-Path $root 'tools\ReleaseTool'
if (Test-Path $privateKey) {
    Write-Host "Keeping the existing key: $privateKey"
    & dotnet run --project $releaseTool -- public-key --private $privateKey --public $publicKey
}
else {
    & dotnet run --project $releaseTool -- keygen --private $privateKey --public $publicKey
}
if ($LASTEXITCODE -ne 0) { throw 'The release tool failed (is the .NET 10 SDK installed?).' }

# ---- 3. GitHub secrets ----
Write-Host "`n3. GitHub secrets for $Repo" -ForegroundColor Cyan
$keystoreBase64 = [Convert]::ToBase64String([IO.File]::ReadAllBytes($keystore))
$secrets = [ordered]@{
    ANDROID_KEYSTORE_BASE64   = $keystoreBase64
    ANDROID_KEYSTORE_PASSWORD = $password
    UPDATE_SIGNING_KEY        = (Get-Content $privateKey -Raw)
}

$gh = Get-Command gh -ErrorAction SilentlyContinue
$ghReady = $false
if ($gh) { $ghReady = Test-Command { & $gh.Source auth status } }

function Set-GitHubSecret([string] $Name, [string] $Value) {
    # Passed through a temporary file so no character in the value can be mangled on the command line.
    $file = [IO.Path]::GetTempFileName()
    try {
        [IO.File]::WriteAllText($file, $Value)
        $process = Start-Process -FilePath $gh.Source -ArgumentList @('secret', 'set', $Name, '--repo', $Repo) `
            -RedirectStandardInput $file -NoNewWindow -Wait -PassThru
        if ($process.ExitCode -ne 0) { throw "Saving the secret $Name failed." }
    }
    finally { Remove-Item $file -Force -ErrorAction SilentlyContinue }
}

if ($ghReady) {
    foreach ($name in $secrets.Keys) { Set-GitHubSecret $name $secrets[$name] }
    & $gh.Source variable set ANDROID_KEY_ALIAS --repo $Repo --body $AndroidKeyAlias
    if ($LASTEXITCODE -ne 0) { throw 'Saving the variable ANDROID_KEY_ALIAS failed.' }
    Write-Host 'Secrets saved.'
}
else {
    $base64File = Join-Path $KeyFolder 'android-keystore.base64.txt'
    [IO.File]::WriteAllText($base64File, $keystoreBase64)
    Write-Host 'The GitHub CLI (gh) is not installed or not signed in, so add these by hand at' -ForegroundColor Yellow
    Write-Host "  https://github.com/$Repo/settings/secrets/actions"
    Write-Host "  Secret ANDROID_KEYSTORE_BASE64   = the contents of $base64File"
    Write-Host '  Secret ANDROID_KEYSTORE_PASSWORD = the keystore password'
    Write-Host "  Secret UPDATE_SIGNING_KEY        = the contents of $privateKey"
    Write-Host "  Variable (Variables tab) ANDROID_KEY_ALIAS = $AndroidKeyAlias"
    Write-Host "Then delete $base64File."
}

Write-Host "`nDone. Next:" -ForegroundColor Green
Write-Host '  - Commit and push update-public-key.pem (it is meant to be public).'
Write-Host "  - Back up $KeyFolder somewhere safe, such as a password manager or a USB drive."
Write-Host '    Never commit it or share it.'

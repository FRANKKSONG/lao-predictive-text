# Builds release\PredictiveText.exe (+ signed uiAccess build in release\uiaccess) and the installer (which also uninstalls).
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$dotnet = "C:\Program Files\dotnet\dotnet.exe"
# ReadyToRun: the app's code comes precompiled, so .NET doesn't compile it in memory as it runs (less memory, faster start).
$common = @('-c', 'Release', '-r', 'win-x64', '--self-contained', 'false', '-p:PublishSingleFile=true', '-p:PublishReadyToRun=true', '-p:DebugType=none',
            '-p:UseSharedCompilation=false', '-nologo', '-v', 'q')
New-Item -ItemType Directory -Force "$root\installer" | Out-Null

# Self-signed code-signing certificate, created once and kept (private key non-exportable) in your user store.
# Windows only runs a uiAccess app whose signature chains to a certificate in Trusted Root.
$subject = 'CN=Predictive Text (self-signed)'
$cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert | Where-Object Subject -eq $subject | Sort-Object NotAfter -Descending | Select-Object -First 1
if (-not $cert) {
    $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject $subject -CertStoreLocation Cert:\CurrentUser\My `
        -NotAfter (Get-Date).AddYears(10) -KeyExportPolicy NonExportable -KeyUsage DigitalSignature -HashAlgorithm SHA256
}
Export-Certificate -Cert $cert -FilePath "$root\installer\PredictiveText-Certificate.cer" | Out-Null
function Sign($file) {
    $r = Set-AuthenticodeSignature -FilePath $file -Certificate $cert -HashAlgorithm SHA256
    if (-not $r.SignerCertificate) { throw "signing failed: $file $($r.StatusMessage)" }
}

& $dotnet publish "$root\source\PredictiveText.csproj" @common -o "$root\release"
if ($LASTEXITCODE) { throw "app build failed" }
& $dotnet publish "$root\source\PredictiveText.csproj" @common -p:UiAccess=true -o "$root\release\uiaccess"
if ($LASTEXITCODE) { throw "uiAccess build failed" }
Sign "$root\release\PredictiveText.exe"
Sign "$root\release\uiaccess\PredictiveText.exe"

# The Office add-in (office\) is on hold: not built into the installer (Frank, 2026-12-02).

$tmp = Join-Path $env:TEMP "pt-setup-build"
# Setup runs on .NET Framework 4.8 (in every Windows 10/11) and installs .NET 8 for the app when it is missing.
& $dotnet build "$root\setup\Setup.csproj" -c Release -p:DebugType=none -p:UseSharedCompilation=false -nologo -v q -o $tmp
if ($LASTEXITCODE) { throw "setup build failed" }
Sign "$tmp\PredictiveText-Setup.exe"

$ver = (Get-Item "$root\release\PredictiveText.exe").VersionInfo.ProductVersion -replace '\+.*$', ''
# An older installer may still be open (locked): leave it, it is cleaned up next time.
Get-ChildItem "$root\installer\PredictiveText-Setup-*.exe" | ForEach-Object { try { Remove-Item $_.FullName -ErrorAction Stop } catch { } }
Copy-Item "$tmp\PredictiveText-Setup.exe" "$root\installer\PredictiveText-Setup-$ver.exe" -Force
Remove-Item $tmp -Recurse -Force
& $dotnet build-server shutdown | Out-Null
Get-ChildItem "$root\release", "$root\release\uiaccess", "$root\installer" -File | Select-Object FullName, Length

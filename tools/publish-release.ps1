# Publishes the current build to GitHub: commits and pushes the code, then makes a release with the installer.
# Testers' apps find it there and offer the update. Run ONLY when Frank says to ship a version; everyday test builds
# stay on this PC.
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\publish-release.ps1 -Notes "What changed"
param([string]$Notes = "")
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$gh = 'C:\Program Files\GitHub CLI\gh.exe'
Set-Location $root

$ver = ([xml](Get-Content "$root\source\PredictiveText.csproj")).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$setup = Get-ChildItem "$root\installer\PredictiveText-Setup-$ver*.exe" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $setup) { throw "No installer for ${ver}: run tools\build.ps1 first." }
$sig = Get-AuthenticodeSignature $setup.FullName
if (-not $sig.SignerCertificate) { throw "The installer isn't signed." }

git add -A
git diff --cached --quiet
if ($LASTEXITCODE) { git commit -m "Beta $ver" }
git tag -f "v$ver"
git push origin main
git push -f origin "v$ver"

if (-not $Notes) { $Notes = "ຄໍານໍາ Beta $ver" }
& $gh release create "v$ver" $setup.FullName --title "ຄໍານໍາ Beta $ver" --notes $Notes --latest
Write-Host "Released v$ver with $($setup.Name)"

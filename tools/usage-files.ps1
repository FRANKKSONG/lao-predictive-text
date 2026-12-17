# Makes the tiny files whose GitHub download counts tell how many PCs use the app (source\UsageCount.cs).
# Only adds files that are missing: replacing one would set its count back to 0. Run by publish-release.ps1.
param([Parameter(Mandatory)][string]$Version, [string]$Repo = 'FRANKKSONG/lao-predictive-text')
$ErrorActionPreference = 'Stop'
$gh = 'C:\Program Files\GitHub CLI\gh.exe'
$tag = 'usage-count'
$tags = & $gh release list --repo $Repo --limit 100 --json tagName --jq '.[].tagName'
if ($LASTEXITCODE) { throw "Couldn't read the releases." }
if ($tags -notcontains $tag) {
    & $gh release create $tag --repo $Repo --prerelease --latest=false --title 'Usage counter (nothing to download here)' `
        --notes 'The app downloads these tiny files so their download counts show how many PCs use it: once per install, once per version and once a week. No name, no ID, nothing typed. Turn it off in Settings > General > Count this PC. To get the app, use the newest Beta release.'
    if ($LASTEXITCODE) { throw "Couldn't make the $tag release." }
}
$have = @(& $gh release view $tag --repo $Repo --json assets --jq '.assets[].name')
if ($LASTEXITCODE) { throw "Couldn't read the $tag release." }
$names = @('install.txt', "version-$Version.txt")
$monday = (Get-Date).Date
while ($monday.DayOfWeek -ne 'Monday') { $monday = $monday.AddDays(-1) }
foreach ($i in 0..52) {
    # ISO week: the week belongs to the year its Thursday is in.
    $thursday = $monday.AddDays(7 * $i + 3)
    $names += 'week-{0}-W{1:00}.txt' -f $thursday.Year, [int][math]::Ceiling($thursday.DayOfYear / 7)
}
$dir = Join-Path ([IO.Path]::GetTempPath()) 'pt-usage-files'
New-Item -ItemType Directory -Force $dir | Out-Null
$new = @($names | Where-Object { $have -notcontains $_ } | ForEach-Object {
    $f = Join-Path $dir $_
    [IO.File]::WriteAllText($f, 'ok')
    $f
})
if ($new.Count) { & $gh release upload $tag @new --repo $Repo; if ($LASTEXITCODE) { throw 'Uploading the counter files failed.' } }
Write-Host "Counter files: $($new.Count) added, $($have.Count) already there."

# How many PCs use the app: reads GitHub's download counters (see source\UsageCount.cs).
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\usage.ps1
param([string]$Repo = 'FRANKKSONG/lao-predictive-text')
$gh = 'C:\Program Files\GitHub CLI\gh.exe'
$all = (& $gh api "repos/$Repo/releases?per_page=100") -join "`n" | ConvertFrom-Json
$count = $all | Where-Object tag_name -eq 'usage-count'
function Read-Count($name) { ($count.assets | Where-Object name -eq $name).download_count }
"PCs that installed it:   $(Read-Count 'install.txt')"
"Used it, by week:"
$count.assets | Where-Object { $_.name -like 'week-*' -and $_.download_count } | Sort-Object name -Descending | Select-Object -First 8 |
    ForEach-Object { "  $($_.name -replace '^week-|\.txt$')   $($_.download_count)" }
"PCs per version:"
$count.assets | Where-Object { $_.name -like 'version-*' -and $_.download_count } | Sort-Object name -Descending | Select-Object -First 8 |
    ForEach-Object { "  $($_.name -replace '^version-|\.txt$')   $($_.download_count)" }
"Installer downloads:"
$all | Where-Object tag_name -ne 'usage-count' | Select-Object -First 8 |
    ForEach-Object { "  $($_.tag_name)   $(($_.assets | Where-Object name -like '*.exe' | Measure-Object download_count -Sum).Sum)" }

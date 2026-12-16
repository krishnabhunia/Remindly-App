$setup = (Get-Item "out/installer/Remindly_$env:PACKAGE_VERSION.exe").FullName
$dir = "$env:RUNNER_TEMP\RemindlyInstalled"
$data = "$env:RUNNER_TEMP\installer-data"
# Isolate installer tests from live GitHub updates. Setup relaunches with the default
# data directory, so seed both disposable runner profiles before starting either copy.
foreach ($profile in @($data, (Join-Path $env:LOCALAPPDATA 'Remindly'))) {
  New-Item -ItemType Directory -Path $profile -Force | Out-Null
  '{"settings":{"updateAutoCheck":false}}' | Set-Content (Join-Path $profile 'remindly-data.json') -Encoding utf8
}
function Running { @(Get-Process -Name Remindly -ErrorAction SilentlyContinue).Count -gt 0 }
# Waits for THIS process only (Start-Process -Wait would also wait for the Remindly that Setup restarts).
function RunAndWait([string]$file, [string[]]$argv, [int]$seconds = 300) {
  $proc = Start-Process $file -ArgumentList $argv -WindowStyle Hidden -PassThru
  if (-not $proc.WaitForExit($seconds * 1000)) { $proc.Kill(); throw "$([IO.Path]::GetFileName($file)) timed out after $seconds s" }
  return $proc.ExitCode
}

# 1. Fresh per-user install
$code = RunAndWait $setup @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/CURRENTUSER', '/NORESTART', "/DIR=$dir", '/TASKS=', "/LOG=$env:RUNNER_TEMP\setup1.log")
if ($code -ne 0) { Get-Content "$env:RUNNER_TEMP\setup1.log" -Tail 60; throw "install failed ($code)" }
if (-not (Test-Path "$dir\Remindly.exe")) { throw "Remindly.exe not installed" }
$marker = (Get-ItemProperty 'HKCU:\Software\Remindly').InstallDir
if ($marker.TrimEnd('\') -ne $dir.TrimEnd('\')) { throw "InstallDir marker '$marker' <> '$dir'" }
Write-Host "installed to $dir"

# 2. Start it (hidden in the tray) and run Setup again: it must detect the running copy,
#    close it, update in the background and start it again.
Start-Process "$dir\Remindly.exe" -ArgumentList @('--tray', '--data-dir', $data) -WindowStyle Hidden | Out-Null
$t = 0; while (-not (Running) -and $t -lt 60) { Start-Sleep 1; $t++ }
if (-not (Running)) { throw "installed Remindly did not start" }
Start-Sleep 5
$before = (Get-Process -Name Remindly | Select-Object -First 1).Id
$code = RunAndWait $setup @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/CURRENTUSER', '/NORESTART', "/DIR=$dir", '/TASKS=', '/REMINDLYUPDATE=1', '/RELAUNCH=tray', "/LOG=$env:RUNNER_TEMP\setup2.log")
Get-Content "$env:RUNNER_TEMP\setup2.log" | Select-String -Pattern 'Remindly' | ForEach-Object { $_.Line }
if ($code -ne 0) { throw "update-while-running failed ($code)" }
if (-not (Select-String -Path "$env:RUNNER_TEMP\setup2.log" -Pattern 'previous Remindly is running' -Quiet)) { throw "Setup did not detect the running copy" }
$t = 0; while (-not (Running) -and $t -lt 60) { Start-Sleep 1; $t++ }
if (-not (Running)) { throw "Setup did not restart Remindly after the update" }
$after = (Get-Process -Name Remindly | Select-Object -First 1).Id
if ($after -eq $before) { throw "Remindly was not restarted (same process $before)" }
Write-Host "update while running: closed pid $before, restarted as pid $after"

# 2a. Downgrade and back (issue #12). An installed copy downgrades by running the chosen older version's own Setup
#     with the same switches Remindly uses (no /DIR and no /CURRENTUSER: Setup has to find this install by itself).
#     The newest published release older than this build is the older version; then this build is installed again.
$repo = if ($env:GITHUB_REPOSITORY) { $env:GITHUB_REPOSITORY } else { 'krishnabhunia/remindly-app' }
$selfSwitches = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/REMINDLYUPDATE=1', '/RELAUNCH=tray')
function InstalledVersion { $v = [version](Get-Item "$dir\Remindly.exe").VersionInfo.FileVersion; "$($v.Major).$($v.Minor).$($v.Build)" }
function WaitOtherProcess([int]$oldId, [int]$seconds = 90) {
  $t = 0
  while ($t -lt $seconds) {
    $now = @(Get-Process -Name Remindly -ErrorAction SilentlyContinue | ForEach-Object { $_.Id })
    if ($now.Count -gt 0 -and $now -notcontains $oldId) { return $true }
    Start-Sleep 1; $t++
  }
  return $false
}
$thisVersion = [version]$env:BASE_VERSION
if ((InstalledVersion) -ne $thisVersion.ToString(3)) { throw "the installed Remindly.exe says $(InstalledVersion), not $($thisVersion.ToString(3))" }
$tags = $null
foreach ($try in 1..3) {
  # Every page: each PR build publishes a prerelease, so the newest 100 releases can all be prereleases.
  $tags = gh api --paginate "repos/$repo/releases?per_page=100" --jq '.[] | select(.draft == false and .prerelease == false) | .tag_name'
  if ($LASTEXITCODE -eq 0 -and $tags) { break }
  Start-Sleep (10 * $try)
}
if (-not $tags) { throw "the list of published releases could not be read from GitHub" }
$older = @($tags | Where-Object { $_ -match '^v\d+\.\d+\.\d+$' } | ForEach-Object { [version]$_.Substring(1) } |
  Where-Object { $_ -lt $thisVersion } | Sort-Object -Descending)[0]
if (-not $older) { throw "no published release is older than $thisVersion, so the downgrade cannot be tested" }
$olderName = $older.ToString(3)
$olderDir = "$env:RUNNER_TEMP\older-release"
New-Item -ItemType Directory -Path $olderDir -Force | Out-Null
foreach ($try in 1..3) {
  gh release download "v$olderName" --repo $repo --pattern "Remindly_$olderName.zip" --dir $olderDir --clobber
  if ($LASTEXITCODE -eq 0) { break }
  Start-Sleep (10 * $try)
}
if (-not (Test-Path "$olderDir\Remindly_$olderName.zip")) { throw "Remindly_$olderName.zip could not be downloaded from release v$olderName" }
Expand-Archive "$olderDir\Remindly_$olderName.zip" -DestinationPath $olderDir -Force
$olderSetup = "$olderDir\windows-x64\Remindly_$olderName.exe"
if (-not (Test-Path $olderSetup)) { throw "release v$olderName has no windows-x64\Remindly_$olderName.exe" }

if (-not (Running)) { throw "Remindly is not running before the downgrade" }
$before = (Get-Process -Name Remindly | Select-Object -First 1).Id
$code = RunAndWait $olderSetup ($selfSwitches + "/LOG=$env:RUNNER_TEMP\setup-downgrade.log")
if ($code -ne 0) { Get-Content "$env:RUNNER_TEMP\setup-downgrade.log" -Tail 60; throw "downgrade to $olderName failed ($code)" }
if ((InstalledVersion) -ne $olderName) { throw "after the downgrade Remindly.exe says $(InstalledVersion), not $olderName" }
$marker = Get-ItemProperty 'HKCU:\Software\Remindly'
if ($marker.InstallDir.TrimEnd('\') -ne $dir.TrimEnd('\')) { throw "the downgrade installed to '$($marker.InstallDir)', not to '$dir'" }
if ($marker.Version -ne $olderName) { throw "after the downgrade the Version marker says '$($marker.Version)', not '$olderName'" }
if (-not (WaitOtherProcess $before)) { throw "the older Setup did not restart Remindly after the downgrade" }
Start-Sleep 5
$base = Join-Path $env:LOCALAPPDATA 'Remindly'
if (-not (Select-String -Path "$base\remindly.log" -Pattern "Remindly $olderName starting (installed)" -SimpleMatch -Quiet)) {
  Get-Content "$base\remindly.log" -Tail 30; throw "the older copy ($olderName) did not start as an installed copy" }
$kept = Get-Content (Join-Path $base 'remindly-data.json') -Raw | ConvertFrom-Json
if ($kept.settings.updateAutoCheck -ne $false) { throw "the downgrade did not keep the data file: updateAutoCheck is '$($kept.settings.updateAutoCheck)'" }
Write-Host "downgrade: $($thisVersion.ToString(3)) -> $olderName by the older version's own Setup, restarted, data file kept"

# ...and back up: this build's Setup over the older copy, the way the older copy updates itself.
$before = (Get-Process -Name Remindly | Select-Object -First 1).Id
$code = RunAndWait $setup ($selfSwitches + "/LOG=$env:RUNNER_TEMP\setup-back.log")
if ($code -ne 0) { Get-Content "$env:RUNNER_TEMP\setup-back.log" -Tail 60; throw "update back from $olderName failed ($code)" }
if ((InstalledVersion) -ne $thisVersion.ToString(3)) { throw "after updating back Remindly.exe says $(InstalledVersion), not $($thisVersion.ToString(3))" }
if (-not (WaitOtherProcess $before)) { throw "Setup did not restart Remindly after updating back from $olderName" }
Start-Sleep 5
Write-Host "update back: $olderName -> $($thisVersion.ToString(3)), restarted"

# 2b. Profiles (one window per Google ID): a second profile is its own process, the same profile started twice is
#     not, and Setup closes every open profile and reopens the same set.
$base = Join-Path $env:LOCALAPPDATA 'Remindly'
function Count { @(Get-Process -Name Remindly -ErrorAction SilentlyContinue).Count }
function WaitCount([int]$n, [int]$seconds = 90) { $t = 0; while ((Count) -ne $n -and $t -lt $seconds) { Start-Sleep 1; $t++ }; return (Count) -eq $n }
function LogHits([string]$log, [string]$pattern) { if (Test-Path $log) { @(Select-String -Path $log -Pattern $pattern -SimpleMatch).Count } else { 0 } }
'{"version":1,"profiles":[{"id":"default","name":"Personal"},{"id":"work","name":"Work"}]}' | Set-Content (Join-Path $base 'profiles.json') -Encoding utf8
New-Item -ItemType Directory -Path "$base\profiles\work" -Force | Out-Null
'{"settings":{"updateAutoCheck":false}}' | Set-Content "$base\profiles\work\remindly-data.json" -Encoding utf8
if ((Count) -ne 1) { throw "expected the first profile to be running alone, found $(Count) processes" }
Start-Process "$dir\Remindly.exe" -ArgumentList @('--profile', 'work', '--tray') -WindowStyle Hidden | Out-Null
if (-not (WaitCount 2)) { throw "starting the Work profile did not give a second Remindly process (found $(Count))" }
Start-Sleep 5
if (-not (Test-Path "$base\profiles\work\remindly.log")) { throw "the Work profile did not write its own log in its own folder" }
if ((LogHits "$base\profiles\work\remindly.log" 'profile=work') -lt 1) { throw "the Work profile's start-up line does not name the profile" }
# The same profile again: it brings the running window forward and ends; no third process.
$code = RunAndWait "$dir\Remindly.exe" @('--profile', 'work', '--tray') 120
if ($code -ne 0) { throw "second start of the Work profile ended with $code" }
Start-Sleep 3
if ((Count) -ne 2) { throw "starting the Work profile twice changed the process count to $(Count)" }
Write-Host "profiles: Personal and Work run as two processes; a second start of Work does not add one"

$oldIds = @(Get-Process -Name Remindly | ForEach-Object { $_.Id })
$reopenedBefore = LogHits "$base\remindly.log" 'Reopened after the update:'
$code = RunAndWait $setup @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/CURRENTUSER', '/NORESTART', "/DIR=$dir", '/TASKS=', '/REMINDLYUPDATE=1', '/RELAUNCH=tray', "/LOG=$env:RUNNER_TEMP\setup3.log")
if ($code -ne 0) { Get-Content "$env:RUNNER_TEMP\setup3.log" -Tail 60; throw "update with two profiles open failed ($code)" }
if (-not (WaitCount 2 120)) { Get-Content "$base\remindly.log" -Tail 40; throw "after the update $(Count) Remindly processes run; both profiles should be back" }
Start-Sleep 5
$newIds = @(Get-Process -Name Remindly | ForEach-Object { $_.Id })
foreach ($id in $newIds) { if ($oldIds -contains $id) { throw "process $id survived the update" } }
if ((LogHits "$base\remindly.log" 'Reopened after the update:') -le $reopenedBefore) { Get-Content "$base\remindly.log" -Tail 40; throw "the first start after the update did not reopen the noted profiles" }
$line = (Select-String -Path "$base\remindly.log" -Pattern 'Reopened after the update:' -SimpleMatch | Select-Object -Last 1).Line
if ($line -notmatch 'default' -or $line -notmatch 'work') { throw "not both profiles were reopened: $line" }
if ((LogHits "$base\profiles\work\remindly.log" 'Exit: asked to exit') -lt 1) { throw "the Work profile was not asked to save and close by Setup" }
Write-Host "profiles: Setup closed both profiles and reopened the same set — $line"
$workExits = LogHits "$base\profiles\work\remindly.log" 'Exit: asked to exit'

# 3. Uninstall (closes the running copy first)
$unins = Get-ChildItem $dir -Filter 'unins*.exe' | Select-Object -First 1
# The uninstaller copies itself to %TEMP% and returns at once; wait until the files are gone.
$code = RunAndWait $unins.FullName @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART')
$t = 0; while ((Test-Path "$dir\Remindly.exe") -and $t -lt 60) { Start-Sleep 1; $t++ }
Start-Sleep 3
if (Test-Path "$dir\Remindly.exe") { throw "uninstall left Remindly.exe behind" }
if (Running) { throw "uninstall left Remindly running" }
# Both profiles must have been asked to save and close (not ended by force).
if ((LogHits "$base\profiles\work\remindly.log" 'Exit: asked to exit') -le $workExits) { throw "uninstall did not ask the Work profile to save and close" }
Write-Host "uninstall OK"

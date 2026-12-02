param(
    [Parameter(Mandatory=$true)][string]$SetupPath,
    [Parameter(Mandatory=$true)][string]$TestRoot,
    [Parameter(Mandatory=$true)][string]$PayloadDirectory
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$TestRoot = [IO.Path]::GetFullPath($TestRoot)
$artifacts = [IO.Path]::GetFullPath((Join-Path $root '.agent-artifacts')) + [IO.Path]::DirectorySeparatorChar
if (-not $TestRoot.StartsWith($artifacts, [StringComparison]::OrdinalIgnoreCase)) { throw 'Verification must remain under .agent-artifacts.' }
if ((Split-Path -Leaf $SetupPath) -notmatch '^ImageView-\d+\.\d+\.\d+-Validation-Setup\.exe$') { throw 'Only the isolated Validation-Setup profile may run in this test.' }
if (Test-Path -LiteralPath $TestRoot) { throw 'TestRoot must be a new directory.' }
New-Item -ItemType Directory -Path $TestRoot | Out-Null
$checks = New-Object System.Collections.Generic.List[string]
function Check([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
    $checks.Add($Message)
}
function Run-Checked([string]$Executable, [string[]]$Arguments) {
    $process = Start-Process -FilePath $Executable -ArgumentList $Arguments -PassThru
    if (-not $process.WaitForExit(120000)) { throw "Process did not finish: $Executable . It was not force-closed." }
    if ($process.ExitCode -ne 0) { throw "Process failed ($($process.ExitCode)): $Executable" }
}
$app = Join-Path $TestRoot 'app'
$globalDesktop = Join-Path ([Environment]::GetFolderPath('Desktop')) 'ImageView.lnk'
$globalStart = Join-Path ([Environment]::GetFolderPath('Programs')) 'ImageView/ImageView.lnk'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{62320920-1AF3-45F0-B5C8-713D0D1C95EB}_is1'
function Snapshot([string]$Path) {
    if (Test-Path -LiteralPath $Path -PathType Leaf) { return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash }
    return '<absent>'
}
$desktopBefore = Snapshot $globalDesktop
$startBefore = Snapshot $globalStart
$registryBefore = if (Test-Path $uninstallKey) { (Get-ItemProperty $uninstallKey | Out-String) } else { '<absent>' }
$arguments = @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/SP-','/LANG=chinesesimplified',('/DIR="' + $app + '"'),'/TASKS=desktopicon',('/LOG="' + (Join-Path $TestRoot 'install.log') + '"'))
Run-Checked $SetupPath $arguments
Check (Test-Path (Join-Path $app 'ImageView.exe')) 'Application was installed into the isolated folder'
foreach ($name in @('ImageView.exe','USER_GUIDE.zh-CN.md','START_HERE.txt','THIRD-PARTY-NOTICES.txt','DOTNET-THIRD-PARTY-NOTICES.txt','INSTALLATION.zh-CN.txt','INNO-SETUP-LICENSE.txt','.imageview-install-id')) {
    $expected = (Get-FileHash -LiteralPath (Join-Path $PayloadDirectory $name) -Algorithm SHA256).Hash
    Check ((Get-FileHash -LiteralPath (Join-Path $app $name) -Algorithm SHA256).Hash -eq $expected) "Installed bytes match: $name"
}
$shell = New-Object -ComObject WScript.Shell
foreach ($name in @('Desktop/ImageView.lnk','StartMenu/ImageView.lnk','StartMenu/Uninstall ImageView.lnk')) {
    $path = Join-Path $TestRoot "shortcuts/$name"
    Check (Test-Path -LiteralPath $path) "Shortcut exists: $name"
    $shortcut = $shell.CreateShortcut($path)
    $target = if ($name -like '*Uninstall*') { Join-Path $app 'unins000.exe' } else { Join-Path $app 'ImageView.exe' }
    Check ($shortcut.TargetPath -eq $target) "Shortcut target matches: $name"
    Check ($shortcut.WorkingDirectory -eq $app) "Shortcut working directory matches: $name"
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($shortcut)
}
[void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell)
# Preserve a user-owned file through reinstall and uninstall. No recursive directory deletion is used.
$canary = Join-Path $app 'user-image-preservation.txt'
[IO.File]::WriteAllText($canary, 'User-owned file: installer must not remove this.')
$arguments[-1] = '/LOG="' + (Join-Path $TestRoot 'reinstall.log') + '"'
Run-Checked $SetupPath $arguments
Check (Test-Path $canary) 'Reinstallation preserves user-owned files'
$viewOutput = Join-Path $TestRoot 'installed-app-check'
& (Join-Path $app 'ImageView.exe') '--viewing-test' '--output' $viewOutput | Out-Host
Check ($LASTEXITCODE -eq 0 -and (Test-Path (Join-Path $viewOutput 'result.json'))) 'Installed application starts and passes folder-navigation checks'
Run-Checked (Join-Path $app 'unins000.exe') @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',('/LOG="' + (Join-Path $TestRoot 'uninstall.log') + '"'))
Check (-not (Test-Path (Join-Path $app 'ImageView.exe'))) 'Uninstaller removes installed application'
Check (Test-Path $canary) 'Uninstaller preserves user-owned files'
foreach ($name in @('Desktop/ImageView.lnk','StartMenu/ImageView.lnk','StartMenu/Uninstall ImageView.lnk')) {
    Check (-not (Test-Path (Join-Path $TestRoot "shortcuts/$name"))) "Uninstaller removes its own shortcut: $name"
}
# A portable directory without our marker must never be overwritten.
$portableCanary = Join-Path $TestRoot 'portable-canary'
New-Item -ItemType Directory -Path $portableCanary | Out-Null
$portableExe = Join-Path $portableCanary 'ImageView.exe'
[IO.File]::WriteAllText($portableExe, 'Existing portable file: do not overwrite.')
$canaryHash = (Get-FileHash -LiteralPath $portableExe -Algorithm SHA256).Hash
$rejected = Start-Process -FilePath $SetupPath -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/SP-','/LANG=chinesesimplified',('/DIR="' + $portableCanary + '"'),('/LOG="' + (Join-Path $TestRoot 'portable-rejection.log') + '"')) -PassThru
if (-not $rejected.WaitForExit(120000)) { throw 'Portable conflict check did not finish.' }
Check ($rejected.ExitCode -ne 0) 'Installer rejects an existing portable directory'
Check ((Get-FileHash -LiteralPath $portableExe -Algorithm SHA256).Hash -eq $canaryHash) 'Rejected installation leaves the portable executable unchanged'
Check (-not (Test-Path (Join-Path $portableCanary '.imageview-install-id'))) 'Rejected installation does not claim ownership of portable files'
Check ((Snapshot $globalDesktop) -eq $desktopBefore) 'Real desktop shortcut is unchanged'
Check ((Snapshot $globalStart) -eq $startBefore) 'Real Start Menu shortcut is unchanged'
$registryAfter = if (Test-Path $uninstallKey) { (Get-ItemProperty $uninstallKey | Out-String) } else { '<absent>' }
Check ($registryAfter -eq $registryBefore) 'Real uninstall registration is unchanged'
[ordered]@{ Passed = $true; Profile = 'isolated paths; CreateUninstallRegKey=no'; Checks = $checks.ToArray(); ProductionInstallationNotExecuted = $true } | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $TestRoot 'result.json') -Encoding UTF8
Write-Host "Installer verification passed: $($checks.Count) checks. No real shortcut or uninstall registration was changed." -ForegroundColor Green

param([Parameter(Mandatory=$true)][string]$ExecutablePath)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$ExecutablePath = (Resolve-Path -LiteralPath $ExecutablePath).Path
$stage = Join-Path $root ('.agent-artifacts/shell-startup-' + [guid]::NewGuid().ToString('N'))
$images = Join-Path $stage 'images with spaces'
$cwd = Join-Path $stage 'unrelated-working-directory'
New-Item -ItemType Directory -Force -Path $images,$cwd | Out-Null
Add-Type -AssemblyName System.Drawing
foreach ($name in @('1.png','2.png','10.png')) {
    $bitmap = New-Object Drawing.Bitmap(64,48)
    try { $bitmap.Save((Join-Path $images $name),[Drawing.Imaging.ImageFormat]::Png) } finally { $bitmap.Dispose() }
}
# Unicode directory and file names exercise the exact quoted Windows association command shape.
$unicode = ([char]0x56FE).ToString() + ([char]0x7247).ToString()
$unicodeImages = Join-Path $stage $unicode
Copy-Item -LiteralPath $images -Destination $unicodeImages -Recurse
$cases = @($images,$unicodeImages)
$before = $env:IMAGEVIEW_STARTUP_TEST_OUTPUT
try {
    for ($i=0; $i -lt $cases.Count; $i++) {
        $result = Join-Path $stage "result-$i.json"
        $env:IMAGEVIEW_STARTUP_TEST_OUTPUT = $result
        $image = Join-Path $cases[$i] '2.png'
        $process = Start-Process -FilePath $ExecutablePath -ArgumentList @(('"' + $image + '"'),'--verify-shell-startup') -WorkingDirectory $cwd -PassThru
        if (-not $process.WaitForExit(45000)) { throw 'Startup navigation test timed out; the process was not force-closed.' }
        if ($process.ExitCode -ne 0 -or -not (Test-Path $result)) { throw "Startup navigation failed: $result" }
        $data = Get-Content -LiteralPath $result -Raw | ConvertFrom-Json
        if (-not $data.passed) { throw "Startup navigation failed: $($data.error)" }
        Write-Host "PASS normal process startup, quoted image path, neighboring files, Left/Right keys: $image"
    }
} finally { $env:IMAGEVIEW_STARTUP_TEST_OUTPUT = $before }
Write-Host "Shell startup regression passed without changing file associations. Results: $stage"

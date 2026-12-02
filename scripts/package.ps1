param(
    [switch]$VerifyUI
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
function Invoke-DotNet {
    param([string[]]$Arguments)
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet command failed (exit $LASTEXITCODE)." }
}
try {
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
        throw 'Packaging requires the .NET 9 SDK or newer. Install from https://dotnet.microsoft.com/download . End users do not need it.'
    }
    $sdks = & dotnet --list-sdks
    if (-not ($sdks | Where-Object { $_ -match '^(9|[1-9][0-9])\.' })) { throw '.NET SDK 9 or newer is required on the BUILD computer.' }
    $artifact = Join-Path $root '.agent-artifacts'
    $release = Join-Path $root 'local-only/release'
    [xml]$project = Get-Content -LiteralPath (Join-Path $root 'src/ImageView.App/ImageView.App.csproj')
    $version = [string]$project.Project.PropertyGroup.Version
    if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid application version.' }
    $stage = Join-Path $artifact ('package-' + [guid]::NewGuid().ToString('N'))
    $publish = Join-Path $stage 'publish'
    $portable = Join-Path $stage "ImageView-$version-win-x64"
    New-Item -ItemType Directory -Force -Path $artifact,$release,$portable | Out-Null
    Write-Host '[1/4] Build and run core tests...'
    Invoke-DotNet -Arguments @('build','ImageView.sln','-c','Release','--nologo')
    Invoke-DotNet -Arguments @('run','--project','tests/ImageView.Core.Tests/ImageView.Core.Tests.csproj','-c','Release','--no-build')
    Invoke-DotNet -Arguments @('run','--project','tests/ImageView.Integration.Tests/ImageView.Integration.Tests.csproj','-c','Release','--no-build')
    Write-Host '[2/4] Publish Windows x64 self-contained executable...'
    Invoke-DotNet -Arguments @('publish','src/ImageView.App/ImageView.App.csproj','-c','Release','-r','win-x64','--self-contained','true','-p:PublishSingleFile=true','-p:IncludeNativeLibrariesForSelfExtract=true','-p:EnableCompressionInSingleFile=true','-p:DebugType=None','-p:DebugSymbols=false','-o',$publish)
    Copy-Item (Join-Path $publish 'ImageView.exe') $portable
    Copy-Item (Join-Path $root 'docs/USER_GUIDE.zh-CN.md') (Join-Path $portable 'USER_GUIDE.zh-CN.md')
    Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.txt') $portable
    $nugetHome = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget/packages' }
    $runtimeNotices = Join-Path $nugetHome 'microsoft.netcore.app.runtime.win-x64'
    $notice = Get-ChildItem $runtimeNotices -Directory -Filter '9.*' | Sort-Object { [version]$_.Name } -Descending | ForEach-Object { Join-Path $_.FullName 'THIRD-PARTY-NOTICES.TXT' } | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $notice) { throw 'Runtime third-party notices were not found in the NuGet runtime package.' }
    Copy-Item $notice (Join-Path $portable 'DOTNET-THIRD-PARTY-NOTICES.txt')
    Copy-Item (Join-Path $root 'docs/START_HERE.txt') (Join-Path $portable 'START_HERE.txt')
    & (Join-Path $root 'scripts/verify-shell-startup.ps1') -ExecutablePath (Join-Path $portable 'ImageView.exe')
    if (-not $?) { throw 'Shell startup navigation verification failed.' }
    if ($VerifyUI) {
        Write-Host '[3/4] Verify the packaged app with actual GUI interactions (keep desktop unlocked)...'
        $uiOutput = Join-Path $artifact ('packaged-ui-' + [guid]::NewGuid().ToString('N'))
        & (Join-Path $portable 'ImageView.exe') '--smoke-test' '--output' $uiOutput | Out-Host
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path (Join-Path $uiOutput 'result.json'))) { throw "Packaged GUI verification failed. See $uiOutput . Native mouse input requires an unlocked interactive desktop; otherwise run ImageView.exe --smoke-test --output <folder> directly." }
        & (Join-Path $portable 'ImageView.exe') '--viewing-test' '--output' ($uiOutput + '-viewing') | Out-Host
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path (Join-Path ($uiOutput + '-viewing') 'result.json'))) { throw "Viewing responsiveness verification failed. See $uiOutput-viewing" }
    } else { Write-Host '[3/4] GUI verification skipped. Use scripts/package.ps1 -VerifyUI to enable.' }
    Write-Host '[4/4] Create portable folder, ZIP and SHA256...'
    $destination = Join-Path $release "ImageView-$version-win-x64"
    # Copy known deliverables individually; do not rename directories which may be open in an editor.
    # Keep the previous executable as a timestamped backup, and preserve unrelated files.
    if (Test-Path (Join-Path $destination 'ImageView.exe')) {
        $backup = Join-Path $artifact ('previous-release-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
        Copy-Item $destination $backup -Recurse
    }
    New-Item -ItemType Directory -Force -Path $destination | Out-Null
    Get-ChildItem $portable -File | ForEach-Object { Copy-Item $_.FullName (Join-Path $destination $_.Name) -Force }
    $zip = Join-Path $release "ImageView-$version-win-x64.zip"
    if (Test-Path $zip) { Copy-Item $zip (Join-Path $artifact ('previous-package-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff') + '.zip')) }
    Compress-Archive -LiteralPath $destination -DestinationPath $zip -CompressionLevel Optimal -Force
    $exeHash = Get-FileHash (Join-Path $destination 'ImageView.exe') -Algorithm SHA256
    $zipHash = Get-FileHash $zip -Algorithm SHA256
    @("$($exeHash.Hash)  ImageView-$version-win-x64/ImageView.exe", "$($zipHash.Hash)  ImageView-$version-win-x64.zip") | Set-Content (Join-Path $release 'SHA256SUMS.txt') -Encoding ASCII
    Write-Host "Done: $zip" -ForegroundColor Green
    Write-Host 'The portable executable includes .NET. No runtime installation is needed on the destination PC.'
} catch {
    Write-Host "Packaging failed: $($_.Exception.Message)" -ForegroundColor Red
    Write-Host $_.ScriptStackTrace
    exit 1
}

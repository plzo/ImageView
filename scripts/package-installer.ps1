param(
    [string]$PortableDirectory,
    [string]$CompilerPath,
    [switch]$VerifyInstaller
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$toolVersion = '6.7.3'
$toolHash = 'F780898E402FF80612CC8D9FCB8C6E02932BD1CB4C900FFDAA31F9341CFB49F4'
$languageCommit = '6ef32198ef1f7b7b375cd4b6b90896c2a58eb4c2'
$languageHash = 'E0B0B350E2245F3C5E65586DFE43D574F6E7F06F2261149ABA284954B3FC9A8D'
function Assert-Hash([string]$Path, [string]$Expected) {
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $Expected) { throw "SHA256 mismatch: $Path" }
}
function Download-Checked([string]$Url, [string]$Path, [string]$Expected) {
    # Downloads are data only, each in its own new directory; scripts run from the project root.
    $dir = Split-Path -Parent $Path
    New-Item -ItemType Directory -Path $dir | Out-Null
    & curl.exe --fail --location --retry 2 --max-time 180 --output $Path $Url
    if ($LASTEXITCODE -ne 0) { throw "Download failed: $Url" }
    Assert-Hash $Path $Expected
}
function Invoke-Compiler([string[]]$Arguments) {
    & $script:compiler @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Installer compilation failed (exit $LASTEXITCODE)." }
}
try {
    [xml]$project = Get-Content -LiteralPath (Join-Path $root 'src/ImageView.App/ImageView.App.csproj')
    $version = [string]$project.Project.PropertyGroup.Version
    if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'The application version must be x.y.z.' }
    if (-not $PortableDirectory) { $PortableDirectory = Join-Path $root "local-only/release/ImageView-$version-win-x64" }
    $PortableDirectory = (Resolve-Path -LiteralPath $PortableDirectory).Path
    $names = @('ImageView.exe','USER_GUIDE.zh-CN.md','START_HERE.txt','THIRD-PARTY-NOTICES.txt','DOTNET-THIRD-PARTY-NOTICES.txt')
    foreach ($name in $names) { if (-not (Test-Path -LiteralPath (Join-Path $PortableDirectory $name) -PathType Leaf)) { throw "Missing portable deliverable: $name . Build the portable edition first." } }
    $fileVersion = (Get-Item -LiteralPath (Join-Path $PortableDirectory 'ImageView.exe')).VersionInfo.FileVersion
    if ($fileVersion -ne "$version.0") { throw "Portable EXE version $fileVersion does not match $version.0" }
    $before = @{}
    foreach ($name in $names) { $before[$name] = (Get-FileHash -LiteralPath (Join-Path $PortableDirectory $name) -Algorithm SHA256).Hash }
    $portableZip = $PortableDirectory + '.zip'
    $zipBefore = if (Test-Path -LiteralPath $portableZip -PathType Leaf) { (Get-FileHash -LiteralPath $portableZip -Algorithm SHA256).Hash } else { $null }
    $artifact = Join-Path $root '.agent-artifacts'
    $stage = Join-Path $artifact ('installer-build-' + [guid]::NewGuid().ToString('N'))
    $payload = Join-Path $stage 'payload'
    $out = Join-Path $stage 'output'
    New-Item -ItemType Directory -Force -Path $payload,$out | Out-Null
    foreach ($name in $names) { Copy-Item -LiteralPath (Join-Path $PortableDirectory $name) -Destination $payload }
    Copy-Item -LiteralPath (Join-Path $root 'docs/INSTALLATION.zh-CN.txt') -Destination $payload
    [IO.File]::WriteAllText((Join-Path $payload '.imageview-install-id'), '{62320920-1AF3-45F0-B5C8-713D0D1C95EB}', [Text.Encoding]::ASCII)
    Write-Host '[1/4] Preserve the portable edition and stage only official deliverables...'
    # Never include wildcard files from the portable folder (for example user images or logs).
    $cache = Join-Path $artifact "installer-tools-$toolVersion-verified-v2"
    if (-not $CompilerPath) {
        if (-not (Test-Path -LiteralPath $cache)) {
            $id = [guid]::NewGuid().ToString('N')
            $download = Join-Path $artifact "installer-download-$id/package.nupkg"
            Download-Checked "https://api.nuget.org/v3-flatcontainer/tools.innosetup/$toolVersion/tools.innosetup.$toolVersion.nupkg" $download $toolHash
            $extract = Join-Path $artifact "installer-extracted-$id"
            New-Item -ItemType Directory -Path $extract | Out-Null
            Add-Type -AssemblyName System.IO.Compression.FileSystem
            [IO.Compression.ZipFile]::ExtractToDirectory($download, $extract)
            foreach ($binary in @('ISCC.exe','ISCmplr.dll','ISPP.dll')) {
                $sig = Get-AuthenticodeSignature (Join-Path $extract "tools/$binary")
                if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'CN=Pyr' ) { throw "Unexpected Inno Setup signature: $binary" }
            }
            $manifest = Get-ChildItem $extract -File -Recurse | ForEach-Object { [pscustomobject]@{ Path = $_.FullName.Substring($extract.Length + 1); Hash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash } }
            $manifest | ConvertTo-Json | Set-Content (Join-Path $extract 'verified-files.json') -Encoding ASCII
            Move-Item -LiteralPath $extract -Destination $cache
        }
        $manifest = Get-Content (Join-Path $cache 'verified-files.json') -Raw | ConvertFrom-Json
        foreach ($item in $manifest) { Assert-Hash (Join-Path $cache $item.Path) $item.Hash }
        $CompilerPath = Join-Path $cache 'tools/ISCC.exe'
    }
    $script:compiler = (Resolve-Path -LiteralPath $CompilerPath).Path
    $compilerDir = Split-Path -Parent $compiler
    # Explicit compiler overrides are still required to carry valid upstream signatures.
    if ($compiler -notlike '*ISCC.exe') { throw 'Expected an ISCC.exe compiler.' }
    foreach ($binary in @('ISCC.exe','ISCmplr.dll','ISPP.dll')) {
        $sig = Get-AuthenticodeSignature (Join-Path $compilerDir $binary)
        if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'CN=Pyr') { throw "Unexpected compiler signature: $binary" }
    }
    $innoLicense = Join-Path $compilerDir 'license.txt'
    if (-not (Test-Path $innoLicense)) { throw 'Inno Setup license.txt must be present beside the tools directory.' }
    Copy-Item -LiteralPath $innoLicense -Destination (Join-Path $payload 'INNO-SETUP-LICENSE.txt')
    $languageDir = Join-Path $artifact 'installer-language-verified'
    $chinese = Join-Path $languageDir 'ChineseSimplified.isl'
    if (-not (Test-Path $chinese)) {
        $downloadLanguage = Join-Path $artifact ('installer-language-download-' + [guid]::NewGuid().ToString('N') + '/ChineseSimplified.isl')
        Download-Checked "https://raw.githubusercontent.com/jrsoftware/issrc/$languageCommit/Files/Languages/ChineseSimplified.isl" $downloadLanguage $languageHash
        New-Item -ItemType Directory -Force -Path $languageDir | Out-Null
        Copy-Item -LiteralPath $downloadLanguage -Destination $chinese
    }
    Assert-Hash $chinese $languageHash
    Write-Host '[2/4] Compile a Chinese/English per-user installer...'
    $common = @("/DPayloadDir=$payload", "/DOutputDir=$out", "/DAppVersion=$version", "/DChineseMessages=$chinese", "/DAppIcon=$(Join-Path $root 'src/ImageView.App/Assets/ImageView.ico')")
    $source = Join-Path $root 'installer/ImageView.iss'
    Invoke-Compiler -Arguments ($common + @($source))
    $setupName = "ImageView-$version-win-x64-Setup.exe"
    $setup = Join-Path $out $setupName
    if ($VerifyInstaller) {
        Write-Host '[3/4] Verify an isolated installer profile (no real shortcuts or uninstall registration)...'
        $testRoot = Join-Path $stage 'verification'
        $validationOut = Join-Path $stage 'validation-output'
        New-Item -ItemType Directory -Force -Path $validationOut | Out-Null
        $validationArgs = $common | Where-Object { $_ -notlike '/DOutputDir=*' }
        Invoke-Compiler -Arguments ($validationArgs + @("/DOutputDir=$validationOut", "/DValidationRoot=$testRoot", $source))
        & (Join-Path $root 'scripts/verify-installer.ps1') -SetupPath (Join-Path $validationOut "ImageView-$version-Validation-Setup.exe") -TestRoot $testRoot -PayloadDirectory $payload
        if (-not $?) { throw 'Isolated installer verification failed.' }
    } else { Write-Host '[3/4] Installation test skipped. Use -VerifyInstaller for isolated install/uninstall verification.' }
    foreach ($name in $names) { Assert-Hash (Join-Path $PortableDirectory $name) $before[$name] }
    if ($zipBefore) { Assert-Hash $portableZip $zipBefore }
    Write-Host '[4/4] Publish the installer separately; leave the portable ZIP unchanged...'
    $release = Join-Path $root 'local-only/release/installer'
    New-Item -ItemType Directory -Force -Path $release | Out-Null
    $destination = Join-Path $release $setupName
    if (Test-Path $destination) { Copy-Item -LiteralPath $destination -Destination (Join-Path $stage ('previous-' + $setupName)) }
    Copy-Item -LiteralPath $setup -Destination $destination -Force
    Copy-Item -LiteralPath (Join-Path $root 'docs/INSTALLATION.zh-CN.txt') -Destination $release -Force
    $hash = (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash
    "$hash  $setupName" | Set-Content (Join-Path $release 'SHA256SUMS.txt') -Encoding ASCII
    [ordered]@{ Version = $version; Setup = $setupName; SetupSHA256 = $hash; PortableSource = $PortableDirectory; PayloadSHA256 = $before; PortableZipSHA256 = $zipBefore; CompilerVersion = $toolVersion; CompilerPackageSHA256 = $toolHash; ChineseSourceCommit = $languageCommit; ValidationExecuted = [bool]$VerifyInstaller } | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $release 'BUILD-INFO.json') -Encoding UTF8
    Write-Host "Done: $destination" -ForegroundColor Green
    Write-Host 'Portable files were verified unchanged. The installer does not force a default viewer.'
} catch {
    Write-Host "Installer packaging failed: $($_.Exception.Message)" -ForegroundColor Red
    Write-Host $_.ScriptStackTrace
    exit 1
}

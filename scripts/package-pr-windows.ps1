<#
.SYNOPSIS
  Packages a complete runnable Windows x64 test bundle (app + patched OTD daemon + UX +
  OpenTabletArtist.Dynamics + offline Windows Ink & VMulti) for CI / PR build artifacts.
#>
[CmdletBinding()]
param(
    [string]$PublishRoot = 'publish/pr-win-x64',
    [string]$TempRoot = $env:RUNNER_TEMP,
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$RuntimeIdentifier = 'win-x64'
)

$ErrorActionPreference = 'Stop'
$isArm64 = $RuntimeIdentifier -eq 'win-arm64'
$repo = Split-Path -Parent $PSScriptRoot
if (-not $TempRoot) { $TempRoot = [System.IO.Path]::GetTempPath() }

if (-not (Test-Path (Join-Path $PublishRoot 'OpenTabletArtist.exe'))) {
    & (Join-Path $PSScriptRoot 'verify-publish-layout.ps1') -OutputPath $PublishRoot -RuntimeIdentifier $RuntimeIdentifier
    if ($LASTEXITCODE -ne 0) { throw "verify-publish-layout.ps1 failed ($LASTEXITCODE)." }
}

$rev = (git -C (Join-Path $repo 'external/OpenTabletDriver') rev-parse --short=8 HEAD).Trim()
$daemonDest = Join-Path $PublishRoot 'Daemon'
New-Item -ItemType Directory -Force $daemonDest | Out-Null

foreach ($proj in @(
    'external/OpenTabletDriver/OpenTabletDriver.Daemon/OpenTabletDriver.Daemon.csproj',
    'external/OpenTabletDriver/OpenTabletDriver.UX.Wpf/OpenTabletDriver.UX.Wpf.csproj'
)) {
    & dotnet publish (Join-Path $repo $proj) `
        -c Release -r $RuntimeIdentifier --no-self-contained `
        -p:PublishSingleFile=true -p:PublishTrimmed=false -p:DebugType=embedded `
        -p:PublishReferencesDocumentationFiles=false `
        -p:SuppressNETCoreSdkPreviewMessage=true `
        -p:VersionSuffix="-$rev" -p:SourceRevisionId="$rev" `
        -o $daemonDest
    if ($LASTEXITCODE -ne 0) { throw "Publish failed for $proj ($LASTEXITCODE)." }
}

& dotnet build (Join-Path $repo 'plugins/OpenTabletArtist.Dynamics/OpenTabletArtist.Dynamics.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw "OpenTabletArtist.Dynamics build failed ($LASTEXITCODE)." }

$dynamicsDest = Join-Path $PublishRoot 'BundledPlugins/OpenTabletArtistDynamics'
New-Item -ItemType Directory -Force $dynamicsDest | Out-Null
Copy-Item (Join-Path $repo 'plugins/OpenTabletArtist.Dynamics/bin/Release/net10.0/OpenTabletArtist.Dynamics.dll') $dynamicsDest

$tmp = Join-Path $TempRoot ("ota-pr-win-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force $tmp | Out-Null
try {
    if (-not $isArm64) {
        $pluginRepoRef = '8c626d2f5064d39c6d2a656ba096ea13654818e0'
        Invoke-WebRequest "https://github.com/OpenTabletDriver/Plugin-Repository/archive/$pluginRepoRef.zip" -OutFile "$tmp/pr.zip"
        Expand-Archive "$tmp/pr.zip" "$tmp/pr" -Force

        [xml]$otdProps = Get-Content (Join-Path $repo 'external/OpenTabletDriver/Directory.Build.props')
        $baseVer = ($otdProps.Project.PropertyGroup.VersionBase | Where-Object { $_ } | Select-Object -First 1).Trim()
        if ([string]::IsNullOrWhiteSpace($baseVer)) {
            throw "Could not read VersionBase from external/OpenTabletDriver/Directory.Build.props."
        }
        $parts = @(($baseVer -replace '^v', '' -replace '-.*$', '').Split('.'))
        while ($parts.Count -lt 4) { $parts += '0' }
        $otd = [version]($parts -join '.')

        $candidates = Get-ChildItem "$tmp/pr" -Recurse -Filter WindowsInk.json | ForEach-Object {
            $j = Get-Content $_.FullName -Raw | ConvertFrom-Json
            if (-not $j.SupportedDriverVersion) { return }
            $min = [version]$j.SupportedDriverVersion
            $max = if ($j.MaxSupportedDriverVersion) { [version]$j.MaxSupportedDriverVersion } else { $null }
            if ($min.Major -eq $otd.Major -and $min.Minor -eq $otd.Minor -and $min.Build -le $otd.Build -and ($null -eq $max -or $max -ge $otd)) {
                [pscustomobject]@{ File = $_; Json = $j; Version = [version]$j.PluginVersion }
            }
        }
        $pick = $candidates | Sort-Object Version -Descending | Select-Object -First 1
        if (-not $pick) { throw "No compatible Windows Ink plugin found in $pluginRepoRef for OTD $otd." }

        Invoke-WebRequest $pick.Json.DownloadUrl -OutFile "$tmp/winink.zip"
        $actualWinInk = (Get-FileHash "$tmp/winink.zip" -Algorithm SHA256).Hash
        if (-not $pick.Json.SHA256 -or $actualWinInk -ne $pick.Json.SHA256.ToUpperInvariant()) {
            throw "Windows Ink archive digest mismatch: expected $($pick.Json.SHA256), got $actualWinInk"
        }
        $winInkDest = Join-Path $PublishRoot 'BundledPlugins/WindowsInk'
        New-Item -ItemType Directory -Force $winInkDest | Out-Null
        Expand-Archive "$tmp/winink.zip" $winInkDest -Force
        Copy-Item $pick.File.FullName (Join-Path $winInkDest 'metadata.json')
    }

    & dotnet build (Join-Path $repo 'plugins/WindowsPenPointer/WindowsPenPointer.csproj') -c Release
    if ($LASTEXITCODE -ne 0) { throw "plugins/WindowsPenPointer build failed ($LASTEXITCODE)." }
    $wppDest = Join-Path $PublishRoot 'BundledPlugins/WindowsPenPointer'
    New-Item -ItemType Directory -Force $wppDest | Out-Null
    Copy-Item (Join-Path $repo 'plugins/WindowsPenPointer/bin/Release/net10.0/WindowsPenPointer.dll') $wppDest
    Copy-Item (Join-Path $repo 'plugins/WindowsPenPointer/metadata.json') (Join-Path $wppDest 'metadata.json')

    if (-not $isArm64) {
        $vmultiUrl = 'https://github.com/X9VoiD/vmulti-bin/releases/download/v1.0/VMulti.Driver.zip'
        $vmultiSha = 'CC34F74A6BEE7F3D1FDC3C10AAE27118A359F56A51DE2F5965B7D0D3E353D3A1'
        $bundledDest = Join-Path $PublishRoot 'Bundled'
        New-Item -ItemType Directory -Force $bundledDest | Out-Null
        $vmultiZip = Join-Path $bundledDest 'VMulti.Driver.zip'
        Invoke-WebRequest -Uri $vmultiUrl -OutFile $vmultiZip
        $actualVmulti = (Get-FileHash $vmultiZip -Algorithm SHA256).Hash
        if ($actualVmulti -ne $vmultiSha) {
            throw "VMulti archive digest mismatch: expected $vmultiSha, got $actualVmulti"
        }
        Set-Content -Path (Join-Path $bundledDest 'VMulti.Driver.zip.sha256') -Value $actualVmulti -NoNewline
    }

    Get-ChildItem $PublishRoot -Recurse -Filter *.pdb | Remove-Item -Force

    $smokeData = Join-Path $tmp 'userdata'
    New-Item -ItemType Directory -Force $smokeData | Out-Null
    $prevLocal = $env:LOCALAPPDATA
    $prevOta = $env:OTA_APPDATA
    try {
        $env:LOCALAPPDATA = $smokeData
        $env:OTA_APPDATA = $smokeData
        $exe = Resolve-Path (Join-Path $PublishRoot 'OpenTabletArtist.exe')
        $report = Join-Path $tmp 'bundle-verification.txt'
        $p = Start-Process -FilePath $exe -ArgumentList '--verify-bundle', $report -Wait -PassThru -WindowStyle Hidden
        if (-not (Test-Path $report)) {
            throw "The packaged app produced no report (exit $($p.ExitCode))."
        }
        Get-Content $report | Write-Host
        if ($p.ExitCode -ne 0) {
            throw "Packaged-bundle smoke test failed (exit $($p.ExitCode))."
        }
    }
    finally {
        $env:LOCALAPPDATA = $prevLocal
        $env:OTA_APPDATA = $prevOta
    }

    $daemonExe = Resolve-Path (Join-Path $PublishRoot 'Daemon/OpenTabletDriver.Daemon.exe')
    $daemonVer = & $daemonExe --version 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw "Packaged daemon failed --version ($LASTEXITCODE): $daemonVer"
    }
    Write-Host "Packaged Windows test bundle verified ($daemonVer)."
}
finally {
    if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}
exit 0

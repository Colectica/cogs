param(
    [string] $ToolDirectory,
    [string] $ManifestPath = (Join-Path $PSScriptRoot '../tools.json')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-GraphvizVersion([string] $Executable) {
    $banner = (& $Executable -V 2>&1 | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or $banner -notmatch '\bgraphviz\s+version\s+(\d+)\.(\d+)(?:\.(\d+))?(?=\s|\(|$)') {
        throw "Cannot determine Graphviz version from '$Executable': $banner"
    }
    $patch = if ($Matches[3]) { $Matches[3] } else { '0' }
    return [version]::Parse("$($Matches[1]).$($Matches[2]).$patch")
}

function Select-GraphvizFallback($Tools, [string] $Platform, [string] $UbuntuRelease) {
    if ($Platform -eq 'windows') { return $Tools.graphvizFallbacks.windows }
    if ($Platform -ne 'ubuntu') { throw "No Graphviz fallback is configured for platform '$Platform'." }
    $entry = $Tools.graphvizFallbacks.ubuntu.PSObject.Properties[$UbuntuRelease]
    if (-not $entry) {
        throw "No matching Graphviz fallback is configured for Ubuntu '$UbuntuRelease'; refusing to install a package from another release."
    }
    return $entry.Value
}

function Assert-GraphvizChecksum([string] $Path, [string] $Expected) {
    if ($Expected -notmatch '^[0-9a-fA-F]{64}$' -or (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $Expected) {
        throw "Graphviz fallback SHA-256 verification failed for '$Path'."
    }
}

# Separate selection from installation so both package-manager and fallback paths
# can be exercised without installing tools into the test machine.
function Resolve-Graphviz([string] $Executable, $Tools, [string] $Platform,
    [string] $UbuntuRelease, [scriptblock] $InstallFallback) {
    $minimum = [version]::Parse($Tools.graphvizMinimum)
    $version = Get-GraphvizVersion $Executable
    if ($version -ge $minimum) { return $Executable }
    Write-Host "Graphviz $version is below $minimum; selecting the official release fallback."
    $asset = Select-GraphvizFallback $Tools $Platform $UbuntuRelease
    $replacement = & $InstallFallback $asset
    $version = Get-GraphvizVersion $replacement
    if ($version -lt $minimum) { throw "Graphviz fallback supplied $version; expected $minimum or later." }
    return $replacement
}

function New-GraphvizLauncher([string] $Directory, [string] $Executable,
    [string] $LibraryDirectory, [string] $PluginDirectory) {
    # Only the child process sees these paths. Do not export LD_LIBRARY_PATH or
    # GVBINDIR into the workflow, or mix distro and fallback Graphviz plugins.
    # POSIX single-quoted words preserve spaces, quotes and shell metacharacters.
    $quote = { param([string] $Value); "'" + $Value.Replace("'", "'\''") + "'" }
    $launcher = Join-Path $Directory 'dot'
    $script = @(
        '#!/bin/sh'
        '# COGS private Graphviz fallback; system packages remain untouched.'
        ('export LD_LIBRARY_PATH=' + (& $quote $LibraryDirectory))
        ('export GVBINDIR=' + (& $quote $PluginDirectory))
        ('exec ' + (& $quote $Executable) + ' "$@"')
        ''
    ) -join "`n"
    [IO.File]::WriteAllText($launcher, $script, [Text.UTF8Encoding]::new($false))
    & chmod 755 $launcher | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Cannot make the private Graphviz launcher executable.' }
    return $launcher
}

function Set-GraphvizJpegPreference([string] $CachePath) {
    # dot -c writes this private cache. Prefer GD's JPEG encoder while retaining
    # Cairo drawing: Ubuntu 26.04's GDK/Glycin encoder can return empty JPEGs.
    # Plugin quality is a selection priority, not image/compression quality.
    # Change only these three device entries, never image loaders or other formats.
    $text = [IO.File]::ReadAllText($CachePath)
    $gd = [regex]::Matches($text, '(?m)^\S+[ \t]+gd[ \t]+\{\r?\n(?<body>[\s\S]*?)^\}')
    if ($gd.Count -ne 1) { throw 'The private Graphviz cache must contain exactly one GD plugin.' }
    $jpeg = [regex]::new('(?m)^(?<prefix>[ \t]+(?<format>jpe|jpeg|jpg):cairo[ \t]+)-?\d+(?<suffix>[ \t]*\r?)$')
    $devices = @([regex]::Matches($gd[0].Groups['body'].Value,
        '(?m)^[ \t]+device[ \t]+\{\r?\n(?<entries>[\s\S]*?)^[ \t]+\}') |
        Where-Object { $jpeg.IsMatch($_.Groups['entries'].Value) })
    if ($devices.Count -ne 1) { throw 'The private Graphviz cache lacks an unambiguous GD/Cairo JPEG device.' }
    $entries = $devices[0].Groups['entries']
    $formats = @($jpeg.Matches($entries.Value) | ForEach-Object { $_.Groups['format'].Value } | Sort-Object)
    if (($formats -join ',') -cne 'jpe,jpeg,jpg') {
        throw 'The private Graphviz cache must have working GD/Cairo entries for jpe, jpeg and jpg.'
    }
    $offset = $gd[0].Groups['body'].Index + $entries.Index
    # Outrank all competing JPEG entries. Exclude the entries being changed so
    # applying this preference twice is idempotent, including after dot -c.
    $remaining = $text.Substring(0, $offset) + $jpeg.Replace($entries.Value, '') +
        $text.Substring($offset + $entries.Length)
    $priority = 10
    foreach ($entry in [regex]::Matches($remaining, '(?m)^[ \t]+(?:jpe|jpeg|jpg)(?::\S+)?[ \t]+(?<quality>-?\d+)[ \t]*\r?$')) {
        $quality = [int]::Parse($entry.Groups['quality'].Value, [Globalization.CultureInfo]::InvariantCulture)
        if ($quality -eq [int]::MaxValue) { throw 'Cannot give GD JPEG precedence over the existing plugin priority.' }
        $priority = [Math]::Max($priority, $quality + 1)
    }
    $replacement = $jpeg.Replace($entries.Value, {
        param($match)
        $match.Groups['prefix'].Value + $priority.ToString([Globalization.CultureInfo]::InvariantCulture) + $match.Groups['suffix'].Value
    })
    $updated = $text.Substring(0, $offset) + $replacement + $text.Substring($offset + $entries.Length)
    [IO.File]::WriteAllText($CachePath, $updated, [Text.UTF8Encoding]::new($false))
}

function Install-GraphvizFallback($Asset, [string] $Platform, [string] $Directory) {
    $directoryPath = [IO.Path]::GetFullPath($Directory)
    [IO.Directory]::CreateDirectory($directoryPath) | Out-Null
    $archive = Join-Path $directoryPath ([IO.Path]::GetFileName(([uri]$Asset.url).AbsolutePath))
    Invoke-WebRequest -Uri $Asset.url -OutFile $archive
    Assert-GraphvizChecksum $archive $Asset.sha256
    if ($Platform -eq 'windows') {
        $destination = Join-Path $directoryPath 'fallback'
        Expand-Archive -LiteralPath $archive -DestinationPath $destination -Force
        $executables = @(Get-ChildItem -LiteralPath $destination -Filter dot.exe -File -Recurse)
        if ($executables.Count -ne 1) { throw 'The Graphviz archive must contain exactly one dot.exe.' }
        return $executables[0].FullName
    }
    # The official CMake package has no dependency declarations. GD supplies
    # JPEG encoding; GDK remains available for other formats/image loading.
    # Install only the supporting distro runtime, never the official .deb:
    # it overlaps files owned by Ubuntu's split Graphviz library packages.
    & sudo apt install --yes libgtk-3-bin libgd3 | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Graphviz supporting runtime installation failed with exit $LASTEXITCODE." }
    # A fresh root prevents stale plugins/cache entries on repeated invocations.
    $destination = Join-Path $directoryPath ('fallback-' + [guid]::NewGuid().ToString('N'))
    & dpkg-deb --extract $archive $destination | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Graphviz fallback extraction failed with exit $LASTEXITCODE." }
    $files = @(Get-ChildItem -LiteralPath $destination -File -Recurse)
    $executables = @($files | Where-Object { $_.FullName.Replace('\', '/') -match '/bin/dot$' })
    if ($executables.Count -ne 1) { throw 'The Graphviz package must contain exactly one dot executable.' }
    # Discover both ordinary and multiarch library layouts in the verified asset.
    $libraries = @($files | Where-Object { $_.Name -like 'libgvc.so*' } |
        Select-Object -ExpandProperty DirectoryName -Unique)
    $plugins = @($files | Where-Object { $_.Name -like 'libgvplugin_core.so*' } |
        Select-Object -ExpandProperty DirectoryName -Unique)
    if ($libraries.Count -ne 1 -or $plugins.Count -ne 1) {
        throw 'The Graphviz package must contain one core library directory and one plugin directory.'
    }
    $launcher = New-GraphvizLauncher $destination $executables[0].FullName $libraries[0] $plugins[0]
    # GVBINDIR directs both plugin loading and cache creation into the private
    # tree. Configure as the current user, not root, before exposing COGS_DOT.
    & $launcher -c | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Graphviz plugin configuration failed.' }
    $caches = @(Get-ChildItem -LiteralPath $plugins[0] -File |
        Where-Object { $_.Name -match '^config\d+$' -and $_.Length -gt 0 })
    if ($caches.Count -eq 0) { throw 'Graphviz did not create a private plugin cache.' }
    foreach ($cache in $caches) { Set-GraphvizJpegPreference $cache.FullName }
    return $launcher
}

function Test-GraphvizFormats([string] $Executable, [string] $Directory) {
    [IO.Directory]::CreateDirectory($Directory) | Out-Null
    $inputFile = Join-Path $Directory 'smoke.dot'
    [IO.File]::WriteAllText($inputFile, 'digraph { node [shape=box]; a [label=<<TABLE><TR><TD>Card</TD></TR></TABLE>>]; a -> b [label="0..n"]; }', [Text.UTF8Encoding]::new($false))
    foreach ($format in @('svg', 'png', 'jpeg', 'pdf')) {
        $output = Join-Path $Directory "smoke.$format"
        & $Executable "-T$format" -o $output $inputFile | Out-Host
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $output) -or (Get-Item -LiteralPath $output).Length -eq 0) {
            throw "Graphviz $format smoke rendering failed."
        }
        Write-Host "PASS Graphviz ${format}: $((Get-Item -LiteralPath $output).Length) bytes"
    }
}

if ($MyInvocation.InvocationName -ne '.') {
    if ([string]::IsNullOrWhiteSpace($ToolDirectory)) { throw 'ToolDirectory is required.' }
    $tools = Get-Content -LiteralPath $ManifestPath -Raw | ConvertFrom-Json
    $release = ''
    if ($IsWindows) {
        & choco install graphviz --yes --no-progress | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "Graphviz Chocolatey installation failed with exit $LASTEXITCODE." }
        $platform = 'windows'
        $candidate = Get-Command dot -ErrorAction SilentlyContinue
        $executable = if ($candidate) { $candidate.Source } else { Join-Path $env:ProgramFiles 'Graphviz/bin/dot.exe' }
    } else {
        & sudo apt update | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "apt update failed with exit $LASTEXITCODE." }
        & sudo apt install --yes graphviz | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "Graphviz apt installation failed with exit $LASTEXITCODE." }
        $executable = (Get-Command dot -ErrorAction Stop).Source
        $os = @{}
        foreach ($line in Get-Content -LiteralPath /etc/os-release) {
            if ($line -match '^(ID|VERSION_ID)=(.*)$') { $os[$Matches[1]] = $Matches[2].Trim('"') }
        }
        $platform = $os['ID']
        $release = $os['VERSION_ID']
    }
    $dot = Resolve-Graphviz $executable $tools $platform $release {
        param($asset)
        Install-GraphvizFallback $asset $platform $ToolDirectory
    }
    Write-Host "Selected Graphviz $(Get-GraphvizVersion $dot): $dot"
    Test-GraphvizFormats $dot (Join-Path $ToolDirectory 'smoke')
    $dot
}

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Install-Graphviz.ps1')
$tools = Get-Content (Join-Path $PSScriptRoot '../tools.json') -Raw | ConvertFrom-Json

function Assert-True([bool] $Condition, [string] $Message) {
    if (-not $Condition) { throw $Message }
}
function Assert-Failure([scriptblock] $Action, [string] $Text) {
    try { & $Action } catch {
        if ($_.Exception.Message.Contains($Text)) { return }
        throw
    }
    throw "Expected failure containing '$Text'."
}
function Test-InstalledDot { $global:LASTEXITCODE = 0; "dot - graphviz version $script:installedVersion (build)" }
function Test-FallbackDot { $global:LASTEXITCODE = 0; "dot - graphviz version $script:fallbackVersion (build)" }
function Test-FailedDot { $global:LASTEXITCODE = 9; 'dot - graphviz version 16.1.0' }
function Test-UnknownDot { $global:LASTEXITCODE = 0; 'not a Graphviz banner' }

$script:fallbackCalls = 0
$script:installedVersion = '17.0.0'
$script:fallbackVersion = '16.1.0'
$fallback = { param($asset); $script:fallbackCalls++; Assert-True ($asset.url -match 'graphviz-releases') 'Expected official fallback.'; 'Test-FallbackDot' }
foreach ($version in @('16.1', '16.1.0', '16.2.0', '17.0.0')) {
    $script:installedVersion = $version
    Assert-True ((Resolve-Graphviz 'Test-InstalledDot' $tools 'unknown-platform' '' $fallback) -eq 'Test-InstalledDot') 'A sufficiently new package-manager executable must be retained.'
}
Assert-True ($script:fallbackCalls -eq 0) 'Newer package-manager installs must not download a fallback.'
$script:installedVersion = '2.42.2'
foreach ($platform in @('windows', 'ubuntu')) {
    Assert-True ((Resolve-Graphviz 'Test-InstalledDot' $tools $platform '24.04' $fallback) -eq 'Test-FallbackDot') 'An old package-manager version must use the fallback.'
}
Assert-True ($script:fallbackCalls -eq 2) 'Expected one fallback per old installation.'
$script:fallbackVersion = '18.0.0'
Assert-True ((Resolve-Graphviz 'Test-InstalledDot' $tools 'ubuntu' '24.04' $fallback) -eq 'Test-FallbackDot') 'Fallback versions above the minimum must pass.'
$script:fallbackVersion = '15.0.0'
Assert-Failure { Resolve-Graphviz 'Test-InstalledDot' $tools 'ubuntu' '24.04' $fallback } 'expected 16.1.0 or later'
Assert-Failure { Resolve-Graphviz 'Test-FailedDot' $tools 'ubuntu' '24.04' $fallback } 'Cannot determine'
Assert-Failure { Resolve-Graphviz 'Test-UnknownDot' $tools 'ubuntu' '24.04' $fallback } 'Cannot determine'
Assert-Failure { Select-GraphvizFallback $tools 'ubuntu' '99.04' } 'refusing to install a package from another release'
Assert-Failure { Select-GraphvizFallback $tools 'debian' '12' } 'No Graphviz fallback'
foreach ($release in @('22.04', '24.04', '26.04')) {
    $asset = Select-GraphvizFallback $tools 'ubuntu' $release
    Assert-True ($asset.url.Contains("ubuntu_${release}_")) 'Fallback must match the exact Ubuntu release.'
    Assert-True ($asset.sha256 -match '^[a-f0-9]{64}$') 'Fallback must have a SHA-256 digest.'
}
Assert-True ($tools.graphvizFallbacks.windows.sha256 -match '^[a-f0-9]{64}$') 'Windows fallback must have a SHA-256 digest.'

# Matches dot -c's cache grammar, including multiple device APIs and image
# loaders with identical names that must not be changed by the JPEG preference.
$jpegCacheFixture = @'
# Generated plugin cache
libgvplugin_gd.so.8 gd {
    loadimage {
        jpeg:cairo 5
    }
    device {
        jpe:cairo 5
        jpeg:cairo 5
        jpg:cairo 5
        png:cairo 5
    }
    device {
        jpeg:gd 1
    }
}
libgvplugin_gdk.so.8 gdk {
    device {
        jpe:cairo 6
        jpeg:cairo 6
        jpg:cairo 6
        png:cairo 6
    }
}
libgvplugin_pango.so.8 cairo {
    device {
        svg:cairo -10
        pdf:cairo 10
        png:cairo 10
    }
}
'@

$temporary = [IO.Path]::GetFullPath((Join-Path ([IO.Path]::GetTempPath()) ('cogs-graphviz-test-' + [guid]::NewGuid().ToString('N'))))
[IO.Directory]::CreateDirectory($temporary) | Out-Null
try {
    $file = Join-Path $temporary 'download.bin'
    [IO.File]::WriteAllText($file, 'verified content')
    Assert-GraphvizChecksum $file (Get-FileHash $file -Algorithm SHA256).Hash
    Assert-Failure { Assert-GraphvizChecksum $file ('0' * 64) } 'SHA-256 verification failed'
    Assert-Failure { Assert-GraphvizChecksum $file 'invalid' } 'SHA-256 verification failed'

    $cache = Join-Path $temporary 'config8'
    foreach ($newline in @("`n", "`r`n")) {
        $fixture = $jpegCacheFixture.Replace("`r`n", "`n").Replace("`n", $newline)
        [IO.File]::WriteAllText($cache, $fixture)
        Set-GraphvizJpegPreference $cache
        $beforeEntries = '        jpe:cairo 5', '        jpeg:cairo 5', '        jpg:cairo 5' -join $newline
        $afterEntries = '        jpe:cairo 10', '        jpeg:cairo 10', '        jpg:cairo 10' -join $newline
        $expected = $fixture.Replace($beforeEntries, $afterEntries)
        Assert-True ([IO.File]::ReadAllText($cache) -ceq $expected) 'Only GD/Cairo JPEG device priorities may change.'
        Set-GraphvizJpegPreference $cache
        Assert-True ([IO.File]::ReadAllText($cache) -ceq $expected) 'JPEG preference must be idempotent.'
    }
    [IO.File]::WriteAllText($cache, $jpegCacheFixture.Replace('jpeg:cairo 6', 'jpeg:cairo 120'))
    Set-GraphvizJpegPreference $cache
    Assert-True ([IO.File]::ReadAllText($cache).Contains('jpeg:cairo 121')) 'GD must outrank competing JPEG priorities.'
    foreach ($case in @(
        @{ Text = $jpegCacheFixture.Replace(' gd {', ' other {'); Error = 'exactly one GD plugin' }
        @{ Text = $jpegCacheFixture + "`n" + $jpegCacheFixture; Error = 'exactly one GD plugin' }
        @{ Text = $jpegCacheFixture.Replace('        jpg:cairo 5', '#FAILS        jpg:cairo 5'); Error = 'working GD/Cairo entries' }
        @{ Text = $jpegCacheFixture.Replace(':cairo 5', ':unsupported 5'); Error = 'unambiguous GD/Cairo JPEG device' }
        @{ Text = $jpegCacheFixture.Replace('jpeg:cairo 6', 'jpeg:cairo 2147483647'); Error = 'Cannot give GD JPEG precedence' }
    )) {
        [IO.File]::WriteAllText($cache, $case.Text)
        Assert-Failure { Set-GraphvizJpegPreference $cache } $case.Error
        Assert-True ([IO.File]::ReadAllText($cache) -ceq $case.Text) 'Invalid cache must fail without partial modification.'
    }

    # Exercise extraction without downloading or touching the system installation.
    & {
        param([string] $TestDirectory, [string] $ArchiveFixture)
        . (Join-Path $PSScriptRoot 'Install-Graphviz.ps1')
        $sudoCalls = [Collections.Generic.List[object]]::new()
        $extractions = [Collections.Generic.List[string]]::new()
        $launchers = [Collections.Generic.List[object]]::new()
        $aptExit = 0
        $extractExit = 0
        $configExit = 0
        $writeCache = $true
        $layout = 'ordinary'
        function Invoke-WebRequest {
            param([string] $Uri, [string] $OutFile)
            [IO.File]::Copy($ArchiveFixture, $OutFile, $true)
        }
        function dpkg-deb {
            Assert-True ($args.Count -eq 3 -and $args[0] -ceq '--extract') 'Only private .deb extraction is permitted.'
            $destination = $args[2]
            Assert-True (-not [IO.Directory]::Exists($destination)) 'Every extraction must have a fresh directory.'
            $extractions.Add($destination)
            $global:LASTEXITCODE = $extractExit
            if ($extractExit -ne 0) { return }
            $lib = if ($layout -eq 'multiarch') { 'usr/lib/x86_64-linux-gnu' } else { 'usr/lib' }
            $files = @('usr/bin/dot', "$lib/libgvc.so.8", "$lib/graphviz/libgvplugin_core.so.8")
            switch ($layout) {
                'no-dot' { $files = $files | Where-Object { $_ -ne 'usr/bin/dot' } }
                'two-dots' { $files += 'usr/local/bin/dot' }
                'no-library' { $files = $files | Where-Object { $_ -notlike '*libgvc.so*' } }
                'two-libraries' { $files += 'usr/lib64/libgvc.so.8' }
                'no-plugins' { $files = $files | Where-Object { $_ -notlike '*libgvplugin*' } }
            }
            foreach ($relative in $files) {
                $path = Join-Path $destination $relative
                [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path)) | Out-Null
                [IO.File]::WriteAllText($path, 'Private package fixture')
            }
        }
        function dpkg { throw 'System package inspection/installation is not permitted for the fallback.' }
        function sudo {
            $sudoCalls.Add(@($args))
            Assert-True (($args -join '|') -ceq 'apt|install|--yes|libgtk-3-bin|libgd3') `
                'Only distro supporting libraries may be installed; never install the .deb or configure system plugins.'
            $global:LASTEXITCODE = $aptExit
        }
        function New-GraphvizLauncher($Directory, $Executable, $LibraryDirectory, $PluginDirectory) {
            Assert-True ($Directory -ceq $extractions[$extractions.Count - 1]) 'Launcher must use the fresh extraction.'
            foreach ($path in @($Executable, $LibraryDirectory, $PluginDirectory)) {
                Assert-True ($path.StartsWith($Directory + [IO.Path]::DirectorySeparatorChar, [StringComparison]::Ordinal)) `
                    'Executable, libraries and plugins must all be inside the extraction.'
            }
            $launchers.Add(@($Directory, $Executable, $LibraryDirectory, $PluginDirectory))
            return 'Test-PrivateDot'
        }
        function Test-PrivateDot {
            Assert-True (($args -join '|') -ceq '-c') 'Configure the private cache through the launcher, without sudo.'
            if ($writeCache) {
                [IO.File]::WriteAllText((Join-Path $launchers[$launchers.Count - 1][3] 'config8'), $jpegCacheFixture)
            }
            $global:LASTEXITCODE = $configExit
        }
        $asset = [pscustomobject]@{
            url = 'https://example.invalid/graphviz.deb'
            sha256 = (Get-FileHash -LiteralPath $ArchiveFixture -Algorithm SHA256).Hash
        }
        $installRoot = Join-Path $TestDirectory 'successful install'
        foreach ($layout in @('ordinary', 'multiarch')) {
            $selected = Install-GraphvizFallback $asset 'ubuntu' $installRoot
            Assert-True ($selected -ceq 'Test-PrivateDot') 'Return the isolated launcher, not a system executable.'
            Assert-True ([IO.File]::ReadAllText((Join-Path $launchers[$launchers.Count - 1][3] 'config8')).Contains('jpeg:cairo 10')) `
                'Installation must prefer GD before exposing the launcher.'
        }
        Assert-True ($sudoCalls.Count -eq 2) 'Expected only one supporting-runtime apt call per installation.'
        Assert-True ($extractions[0] -cne $extractions[1]) 'Repeated installation must not reuse stale libraries or caches.'
        Assert-True ([IO.File]::Exists((Join-Path $launchers[0][3] 'config8'))) 'Repeated extraction must leave the first installation intact.'
        $aptExit = 100
        Assert-Failure { Install-GraphvizFallback $asset 'ubuntu' $installRoot } 'supporting runtime installation failed'
        Assert-True ($extractions.Count -eq 2) 'Failed dependencies must stop before extraction.'
        $aptExit = 0
        $extractExit = 2
        Assert-Failure { Install-GraphvizFallback $asset 'ubuntu' $installRoot } 'fallback extraction failed'
        $extractExit = 0
        foreach ($layout in @('no-dot', 'two-dots')) {
            Assert-Failure { Install-GraphvizFallback $asset 'ubuntu' $installRoot } 'exactly one dot executable'
        }
        foreach ($layout in @('no-library', 'two-libraries', 'no-plugins')) {
            Assert-Failure { Install-GraphvizFallback $asset 'ubuntu' $installRoot } 'one core library directory and one plugin directory'
        }
        $layout = 'ordinary'
        $configExit = 7
        Assert-Failure { Install-GraphvizFallback $asset 'ubuntu' $installRoot } 'Graphviz plugin configuration failed'
        $configExit = 0
        $writeCache = $false
        Assert-Failure { Install-GraphvizFallback $asset 'ubuntu' $installRoot } 'did not create a private plugin cache'
        $asset.sha256 = '0' * 64
        $before = $sudoCalls.Count
        Assert-Failure { Install-GraphvizFallback $asset 'ubuntu' $installRoot } 'SHA-256 verification failed'
        Assert-True ($sudoCalls.Count -eq $before) 'Verify the archive before any supporting-runtime installation.'
    } $temporary $file

    # Verify the actual launcher text on every platform, and execute it on Linux.
    & {
        param([string] $TestDirectory)
        . (Join-Path $PSScriptRoot 'Install-Graphviz.ps1')
        $root = Join-Path $TestDirectory 'private ''quoted'' $dollar `tick; space'
        [IO.Directory]::CreateDirectory($root) | Out-Null
        $binary = Join-Path $root 'real-dot'
        $library = Join-Path $root 'usr/lib'
        $plugins = Join-Path $library 'graphviz'
        if ($IsWindows) {
            function chmod {
                Assert-True ($args[0] -eq '755') 'Launcher must be executable.'
                $global:LASTEXITCODE = 0
            }
        }
        $launcher = New-GraphvizLauncher $root $binary $library $plugins
        $text = [IO.File]::ReadAllText($launcher)
        Assert-True ($text.StartsWith("#!/bin/sh`n")) 'Launcher requires an LF shebang.'
        Assert-True (-not $text.Contains("`r")) 'Launcher must use LF on every platform.'
        Assert-True ($text.Contains("'\''")) 'Single quotes in paths must be POSIX escaped.'
        Assert-True ($text.Contains(' "$@"')) 'Launcher must forward every argument without interpretation.'
        if (-not $IsWindows) {
            $probe = @'
#!/bin/sh
printf '%s\n' "$LD_LIBRARY_PATH" "$GVBINDIR" "$@"
exit 7
'@
            [IO.File]::WriteAllText($binary, $probe.Replace("`r`n", "`n") + "`n", [Text.UTF8Encoding]::new($false))
            & chmod 755 $binary
            if ($LASTEXITCODE -ne 0) { throw 'Cannot prepare launcher probe.' }
            $oldLibrary = $env:LD_LIBRARY_PATH
            $oldPlugins = $env:GVBINDIR
            try {
                $env:LD_LIBRARY_PATH = '/unrelated/library/path'
                $env:GVBINDIR = '/unrelated/plugin/path'
                $result = @(& $launcher '-Tsvg' 'a b' '$(not-a-command)' "'quoted'")
                Assert-True ($LASTEXITCODE -eq 7) 'Launcher must propagate the dot exit code.'
                Assert-True (($result -join '|') -ceq "$library|$plugins|-Tsvg|a b|`$(not-a-command)|'quoted'") `
                    'Private paths and argument data must reach dot unchanged, without inherited Graphviz paths.'
                Assert-True ($env:LD_LIBRARY_PATH -ceq '/unrelated/library/path' -and $env:GVBINDIR -ceq '/unrelated/plugin/path') `
                    'Launcher must not change the calling environment.'
            } finally {
                $env:LD_LIBRARY_PATH = $oldLibrary
                $env:GVBINDIR = $oldPlugins
            }
        }
        function chmod { $global:LASTEXITCODE = 1 }
        Assert-Failure { New-GraphvizLauncher $root $binary $library $plugins } 'Cannot make the private Graphviz launcher executable'
    } $temporary
} finally {
    if (-not $temporary.StartsWith([IO.Path]::GetFullPath([IO.Path]::GetTempPath()), [StringComparison]::OrdinalIgnoreCase)) { throw 'Unsafe test cleanup path.' }
    Remove-Item -LiteralPath $temporary -Recurse -Force
}
Write-Host 'Graphviz installation selection, checksum and private-fallback tests passed.'
# Negative native-process probes must not become the script's successful exit code.
exit 0

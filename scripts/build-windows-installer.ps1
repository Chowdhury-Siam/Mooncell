# Locate the installed Inno Setup compiler on Windows runners. Inno Setup has
# both 32-bit and 64-bit distributions, so Program Files (x86) is not universal.
$ErrorActionPreference = 'Stop'
$minimumVersion = [version]'6.6.1'

function Get-InnoCompilerVersion([string]$Path) {
    $info = (Get-Item -LiteralPath $Path).VersionInfo
    foreach ($value in @($info.ProductVersion, $info.FileVersion)) {
        if ($value -match '(?<!\d)\d+\.\d+(?:\.\d+){0,2}') {
            return [version]$Matches[0]
        }
    }
    if ($info.FileMajorPart -gt 0) {
        return [version]::new($info.FileMajorPart, $info.FileMinorPart, $info.FileBuildPart, $info.FilePrivatePart)
    }
    # The compiler itself validates the wizard directives if version metadata
    # is absent. Do not force a downgrade just because metadata is missing.
    return $null
}

function Find-InnoCompiler {
    $paths = @(
        Get-Command ISCC.exe -CommandType Application -All -ErrorAction SilentlyContinue |
            ForEach-Object { $_.Source }

        foreach ($root in @($env:ProgramFiles, ${env:ProgramFiles(x86)}, $env:ProgramW6432, "$env:LOCALAPPDATA\Programs")) {
            if ($root -and (Test-Path -LiteralPath $root -PathType Container)) {
                Get-ChildItem -LiteralPath $root -Filter 'Inno Setup*' -Directory -ErrorAction SilentlyContinue |
                    ForEach-Object { Join-Path $_.FullName 'ISCC.exe' }
            }
        }

        # Also support installations to non-default directories and either
        # registry view, including per-user installations.
        foreach ($key in @(
            'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*',
            'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*',
            'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*'
        )) {
            Get-ItemProperty -Path $key -ErrorAction SilentlyContinue |
                Where-Object { $_.DisplayName -like 'Inno Setup*' -and $_.InstallLocation } |
                ForEach-Object { Join-Path $_.InstallLocation 'ISCC.exe' }
        }
    )

    $compilers = @(
        foreach ($path in ($paths | Where-Object { $_ } | Sort-Object -Unique)) {
            if (Test-Path -LiteralPath $path -PathType Leaf) {
                $version = Get-InnoCompilerVersion $path
                Write-Host "Found Inno Setup compiler: $path (version: $version)"
                [pscustomobject]@{ Path = $path; Version = $version }
            }
        }
    )

    $compatible = $compilers |
        Where-Object { $null -ne $_.Version -and $_.Version -ge $minimumVersion } |
        Sort-Object Version -Descending |
        Select-Object -First 1
    if ($compatible) { return $compatible }

    # Some packaging variants omit version metadata from ISCC.exe; allow the
    # compiler to validate the actual source rather than installing another copy.
    return ($compilers | Where-Object { $null -eq $_.Version } | Select-Object -First 1)
}

$compiler = Find-InnoCompiler
if (-not $compiler) {
    Write-Host 'No compatible Inno Setup compiler found; requesting the latest package.'
    # Do not pin an older version or pass --allow-downgrade/--force. Chocolatey
    # may already have a newer version installed in a different location.
    choco upgrade innosetup --no-progress -y
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    $compiler = Find-InnoCompiler
    if (-not $compiler) {
        throw "Cannot locate Inno Setup $minimumVersion or newer after package installation."
    }
}

Write-Host "Building Mooncell with $($compiler.Path) (version: $($compiler.Version))"
$installer = Join-Path $PSScriptRoot '..\windows\installer\NativeBrowser.iss'
& $compiler.Path $installer
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

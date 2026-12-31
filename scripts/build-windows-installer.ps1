# Locate the installed Inno Setup compiler on Windows runners. Inno Setup has
# both 32-bit and 64-bit distributions, so Program Files (x86) is not universal.
$ErrorActionPreference = 'Stop'
function Find-InnoCompiler {
    $paths = @(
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

        # Fall back to PATH only after looking for actual installed binaries;
        # Chocolatey's PATH entry can be a shim, not the compiler itself.
        Get-Command ISCC.exe -CommandType Application -All -ErrorAction SilentlyContinue |
            ForEach-Object { $_.Source }
    )

    # ISCC.exe can have version metadata 0.0.0.0 even with a current Inno
    # compiler installed. Do not gate discovery on PE version information.
    # Keep discovery order so the actual binary wins over a Chocolatey shim.
    foreach ($path in ($paths | Where-Object { $_ } | Select-Object -Unique)) {
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            Write-Host "Found Inno Setup compiler: $path"
            return $path
        }
    }
    return $null
}

$compiler = Find-InnoCompiler
if (-not $compiler) {
    Write-Host 'No Inno Setup compiler found; requesting the latest package.'
    # Do not pin an older version or pass --allow-downgrade/--force. Chocolatey
    # may already have a newer version installed in a different location.
    choco upgrade innosetup --no-progress -y
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    $compiler = Find-InnoCompiler
    if (-not $compiler) {
        throw "Cannot locate ISCC.exe after package installation."
    }
}

# The actual installer compilation is the compatibility test. If an older
# compiler cannot understand the custom wizard directives, ISCC will report
# the precise error; never attempt to downgrade based on dummy file metadata.
Write-Host "Building Mooncell with $compiler"
$installer = Join-Path $PSScriptRoot '..\windows\installer\NativeBrowser.iss'
& $compiler $installer
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

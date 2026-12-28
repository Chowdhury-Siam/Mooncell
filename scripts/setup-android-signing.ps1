# Run locally with PowerShell 7, JDK keytool, and authenticated GitHub CLI.
# The keystore stays outside the repository. Existing certificate pins cannot
# be changed by this script; use the original key to preserve update compatibility.
[CmdletBinding()]
param(
    [string]$Repository = 'Chowdhury-Siam/Mooncell',
    [string]$Keystore = (Join-Path $HOME '.mooncell-signing/mooncell-release.p12'),
    [string]$Alias = 'mooncell',
    [switch]$Create,
    [switch]$SeparateKeyPassword
)
$ErrorActionPreference = 'Stop'
if (-not (Get-Command keytool -ErrorAction SilentlyContinue)) { throw 'Install a JDK and put keytool on PATH.' }
if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw 'Install GitHub CLI or use the manual setup in docs/RELEASING.md.' }
& gh auth status
if ($LASTEXITCODE -ne 0) { throw 'Run gh auth login first.' }
$json = & gh api --paginate --slurp "repos/$Repository/actions/variables?per_page=100"
if ($LASTEXITCODE -ne 0) { throw 'Cannot read repository variables. Check repository access.' }
$pin = @(($json | ConvertFrom-Json) | ForEach-Object { $_.variables } | Where-Object { $_.name -eq 'ANDROID_SIGNING_CERT_SHA256' })
$Keystore = [IO.Path]::GetFullPath($Keystore)
if ($Create -and (Test-Path -LiteralPath $Keystore)) { throw 'Keystore already exists. Refusing to overwrite it; rerun without -Create.' }
if ($Create -and $pin.Count -gt 0) { throw 'Repository already has a signing certificate pin. Use the matching existing keystore.' }
if (-not $Create -and -not (Test-Path -LiteralPath $Keystore -PathType Leaf)) { throw 'Existing key not found. Use -Create only for a new signing identity.' }
if ($Create -and $SeparateKeyPassword) { throw 'A new PKCS12 keystore uses the same store and key password.' }
$store = Read-Host 'Keystore password (remember it securely)' -AsSecureString
$priorStore = $env:MOONCELL_STORE_PASS
$certFile = $null
try {
    $env:MOONCELL_STORE_PASS = ConvertFrom-SecureString $store -AsPlainText
    if ($Create -and $env:MOONCELL_STORE_PASS.Length -lt 12) { throw 'Choose a password with at least 12 characters.' }
    $keyPass = if ($SeparateKeyPassword) { ConvertFrom-SecureString (Read-Host 'Private key password' -AsSecureString) -AsPlainText } else { $env:MOONCELL_STORE_PASS }
    if ($Create) {
        $null = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $Keystore)
        & keytool -genkeypair -keystore $Keystore -storetype PKCS12 -alias $Alias -keyalg RSA -keysize 3072 -validity 10000 -dname 'CN=Mooncell' -storepass:env MOONCELL_STORE_PASS -keypass:env MOONCELL_STORE_PASS
        if ($LASTEXITCODE -ne 0) { throw 'Key generation failed.' }
    }
    $certFile = [IO.Path]::GetTempFileName()
    & keytool -exportcert -keystore $Keystore -alias $Alias -storepass:env MOONCELL_STORE_PASS -file $certFile
    if ($LASTEXITCODE -ne 0) { throw 'Cannot export the signing certificate.' }
    $fingerprint = (Get-FileHash -Algorithm SHA256 -LiteralPath $certFile).Hash.ToLowerInvariant()
    if ($pin.Count -gt 0 -and ($pin[0].value -replace ':','').Trim().ToLowerInvariant() -ne $fingerprint) {
        throw 'This keystore does not match the existing certificate pin. No secrets were changed.'
    }
    function Set-SigningSecret([string]$Name, [string]$Value) {
        # Do not put secrets on the command line or append a newline via the PowerShell pipeline.
        $info = [Diagnostics.ProcessStartInfo]::new()
        $info.FileName = (Get-Command gh).Source
        $info.UseShellExecute = $false
        $info.RedirectStandardInput = $true
        $info.StandardInputEncoding = [Text.UTF8Encoding]::new($false)
        foreach ($arg in @('secret','set',$Name,'--repo',$Repository)) { $info.ArgumentList.Add($arg) }
        $process = [Diagnostics.Process]::Start($info)
        try {
            $process.StandardInput.Write($Value)
            $process.StandardInput.Close()
            $process.WaitForExit()
            if ($process.ExitCode -ne 0) { throw "Unable to set $Name. Repeat using this same key, not a new key." }
        } finally { $process.Dispose() }
    }
    Set-SigningSecret 'ANDROID_KEYSTORE_BASE64' ([Convert]::ToBase64String([IO.File]::ReadAllBytes($Keystore)))
    Set-SigningSecret 'ANDROID_KEYSTORE_PASSWORD' $env:MOONCELL_STORE_PASS
    Set-SigningSecret 'ANDROID_KEY_ALIAS' $Alias
    Set-SigningSecret 'ANDROID_KEY_PASSWORD' $keyPass
    & gh variable set ANDROID_SIGNING_CERT_SHA256 --repo $Repository --body $fingerprint
    if ($LASTEXITCODE -ne 0) { throw 'Fingerprint pin failed. Rerun with the same key (without -Create).' }
    Write-Host "Configured persistent signing for $Repository."
    Write-Host "Public certificate SHA-256: $fingerprint"
    Write-Host "Keep a secure offline backup of $Keystore and its password. Do not commit the key."
} finally {
    $env:MOONCELL_STORE_PASS = $priorStore
    $keyPass = $null
    if ($certFile) { Remove-Item -LiteralPath $certFile -Force -ErrorAction SilentlyContinue }
}

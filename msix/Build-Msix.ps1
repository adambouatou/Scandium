<#
  Build-Msix.ps1 - builds the Scandium MSIX installer.
  Steps: build (dotnet publish) -> assemble the package -> certificate -> signing.
  Result: folder msix\output  (Scandium-Setup.exe, Scandium-Setup.bat, Scandium_<version>_x64.msix, Scandium.cer, Uninstall-Scandium.bat...)

  Parameters (all optional):
    -Version      "0.1.0.2"          package version number (4 numbers)
    -PfxPath      path to a code-signing .pfx certificate that YOU own (otherwise: a self-signed certificate is created)
    -PfxPassword  password of that .pfx
    -NoExe        do not build the IExpress Scandium-Setup.exe
    -AutoInstall  installs missing tools (.NET 8 SDK, Windows SDK) with winget without asking
#>
param(
    [string]$Version = "0.1.0.2",
    [string]$PfxPath = "",
    [string]$PfxPassword = "",
    [switch]$AutoInstall,
    [switch]$NoExe        # skip the IExpress Scandium-Setup.exe (CI builds it with installer\ScandiumSetup instead)
)
$ErrorActionPreference = "Stop"
$here  = $PSScriptRoot
$root  = Split-Path -Parent $here
$stage = Join-Path $here "package"
$out   = Join-Path $here "output"

function Info($t) { Write-Host "`n=== $t" -ForegroundColor Cyan }

# ---------- 1. Windows SDK tools (makeappx, signtool) ----------
function Find-SdkTool([string]$name) {
    $dirs = @()
    foreach ($b in @("${env:ProgramFiles(x86)}\Windows Kits\10\bin", "$env:ProgramFiles\Windows Kits\10\bin")) {
        if (Test-Path $b) {
            $dirs += Get-ChildItem $b -Directory | Where-Object { $_.Name -match '^10\.' } |
                     Sort-Object { [version]$_.Name } -Descending | ForEach-Object { Join-Path $_.FullName "x64" }
        }
    }
    # The project's NuGet package (Microsoft.Windows.SDK.BuildTools) also contains these tools.
    $nuget = Join-Path $env:USERPROFILE ".nuget\packages\microsoft.windows.sdk.buildtools"
    if (Test-Path $nuget) {
        $dirs += Get-ChildItem $nuget -Directory | Sort-Object { [version]$_.Name } -Descending | ForEach-Object {
            Get-ChildItem (Join-Path $_.FullName "bin") -Directory -ErrorAction SilentlyContinue |
                Sort-Object Name -Descending | ForEach-Object { Join-Path $_.FullName "x64" } }
    }
    foreach ($d in $dirs) { $p = Join-Path $d $name; if (Test-Path $p) { return $p } }
    return $null
}

function Ensure-WithWinget([string]$what, [string]$wingetId) {
    Write-Host "$what was not found." -ForegroundColor Yellow
    if (-not (Get-Command winget -ErrorAction SilentlyContinue)) {
        Write-Host "winget is not available: install $what manually, then run this script again." -ForegroundColor Red; exit 1
    }
    $go = $AutoInstall
    if (-not $go) { $go = (Read-Host "Install $what now with winget? (Y/N)") -match '^[oOyY]' }
    if (-not $go) { Write-Host "Installation declined: stopping." -ForegroundColor Red; exit 1 }
    & winget install --id $wingetId -e --accept-package-agreements --accept-source-agreements
    if ($LASTEXITCODE -ne 0) { Write-Host "Installing $what failed." -ForegroundColor Red; exit 1 }
}

Info "Checking the build tools"
$hasDotnet8 = $false
if (Get-Command dotnet -ErrorAction SilentlyContinue) { $hasDotnet8 = [bool](& dotnet --list-sdks 2>$null | Where-Object { $_ -match '^8\.' }) }
if (-not $hasDotnet8) {
    Ensure-WithWinget ".NET 8 SDK" "Microsoft.DotNet.SDK.8"
    $env:Path = [Environment]::GetEnvironmentVariable("Path", "Machine") + ";" + [Environment]::GetEnvironmentVariable("Path", "User")
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { Write-Host ".NET 8 SDK installed: close this window and run the script again." -ForegroundColor Yellow; exit 1 }
}
Write-Host ".NET 8 SDK: OK"
$makeappx = Find-SdkTool "makeappx.exe"
$signtool = Find-SdkTool "signtool.exe"
if (-not $makeappx -or -not $signtool) {
    Ensure-WithWinget "the Windows SDK (makeappx, signtool)" "Microsoft.WindowsSDK.10.0.22621"
    $makeappx = Find-SdkTool "makeappx.exe"; $signtool = Find-SdkTool "signtool.exe"
    if (-not $makeappx -or -not $signtool) { Write-Host "Tools still not found: run the script again in a new window." -ForegroundColor Red; exit 1 }
}
Write-Host "makeappx : $makeappx"
Write-Host "signtool : $signtool"

# ---------- 2. Build ----------
Info "Building Scandium (dotnet publish, Release x64, self-contained)"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
& dotnet publish (Join-Path $root "Scandium\Scandium.csproj") -c Release -r win-x64 -p:Platform=x64 -p:SelfContained=true -o $stage
if ($LASTEXITCODE -ne 0) { Write-Host "The build failed (see the messages above)." -ForegroundColor Red; exit 1 }
if (-not (Test-Path (Join-Path $stage "Scandium.exe"))) { Write-Host "Scandium.exe was not found after the build." -ForegroundColor Red; exit 1 }

# An MSIX package looks for its resources in resources.pri
$pri = Join-Path $stage "Scandium.pri"
if ((Test-Path $pri) -and -not (Test-Path (Join-Path $stage "resources.pri"))) { Copy-Item $pri (Join-Path $stage "resources.pri") }
Get-ChildItem $stage -Filter *.pdb -Recurse | Remove-Item -Force -ErrorAction SilentlyContinue

# Package logos
New-Item -ItemType Directory -Force -Path (Join-Path $stage "Assets") | Out-Null
Copy-Item (Join-Path $here "Assets\*.png") (Join-Path $stage "Assets") -Force

# ---------- 3. Signing certificate ----------
Info "Signing certificate"
New-Item -ItemType Directory -Force -Path $out | Out-Null
$certDir = Join-Path $here "certificate"
New-Item -ItemType Directory -Force -Path $certDir | Out-Null
if ($PfxPath -ne "") {
    $pfx = $PfxPath; $pfxPass = $PfxPassword
    Write-Host "Certificate provided: $pfx"
} else {
    $pfx = Join-Path $certDir "Scandium.pfx"
    $pfxPass = "scandium"       # development certificate: the password is not a secret
    if (-not (Test-Path $pfx)) {
        Write-Host "Creating a self-signed certificate (valid for 5 years)..."
        $c = New-SelfSignedCertificate -Type Custom -Subject "CN=Scandium" -KeyUsage DigitalSignature -FriendlyName "Scandium (self-signed)" `
             -CertStoreLocation "Cert:\CurrentUser\My" -NotAfter (Get-Date).AddYears(5) `
             -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}")
        Export-PfxCertificate -Cert $c -FilePath $pfx -Password (ConvertTo-SecureString $pfxPass -Force -AsPlainText) | Out-Null
        Remove-Item ("Cert:\CurrentUser\My\" + $c.Thumbprint) -ErrorAction SilentlyContinue     # it is not left in your personal store
    } else { Write-Host "Existing certificate reused: $pfx" }
}
$flags = [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::Exportable
$cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($pfx, $pfxPass, $flags)
$publisher = $cert.Subject
Write-Host "Publisher: $publisher"
[System.IO.File]::WriteAllBytes((Join-Path $out "Scandium.cer"), $cert.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))

# ---------- 4. Manifest ----------
Info "Manifest"
$tpl = Get-Content (Join-Path $here "AppxManifest.template.xml") -Raw -Encoding UTF8
$tpl = $tpl.Replace("{{PUBLISHER}}", [System.Security.SecurityElement]::Escape($publisher)).Replace("{{VERSION}}", $Version)
[System.IO.File]::WriteAllText((Join-Path $stage "AppxManifest.xml"), $tpl, (New-Object System.Text.UTF8Encoding($false)))

# ---------- 5. Package + signature ----------
Info "Creating and signing the package"
$msix = Join-Path $out ("Scandium_{0}_x64.msix" -f $Version)
Get-ChildItem $out -Filter *.msix | Remove-Item -Force
& $makeappx pack /d $stage /p $msix /o
if ($LASTEXITCODE -ne 0) { Write-Host "makeappx failed." -ForegroundColor Red; exit 1 }
function Sign-File([string]$file) {
    $base = @("sign", "/fd", "SHA256", "/f", $pfx)
    if ($pfxPass -ne "") { $base += @("/p", $pfxPass) }
    # With a timestamp (the signature stays valid after the certificate expires); without one if the server is unreachable.
    $withTs = $base + @("/tr", "http://timestamp.digicert.com", "/td", "SHA256", $file)
    & $signtool @withTs 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) {
        Write-Host "Timestamp unavailable: signing without a timestamp." -ForegroundColor Yellow
        $noTs = $base + @($file)
        & $signtool @noTs
        if ($LASTEXITCODE -ne 0) { Write-Host "Signing $file failed." -ForegroundColor Red; exit 1 }
    }
    $sig = Get-AuthenticodeSignature -FilePath $file
    if (-not $sig.SignerCertificate -or $sig.SignerCertificate.Thumbprint -ne $cert.Thumbprint) { Write-Host "Signature not verified on $file." -ForegroundColor Red; exit 1 }
    Write-Host ("Signed: {0}  ({1})" -f (Split-Path $file -Leaf), $sig.SignerCertificate.Subject)
}
Sign-File $msix

# ---------- 6. Setup assistant ----------
Info "Setup assistant (prerequisite check, install, repair, uninstall)"
foreach ($f in "Scandium-Setup.ps1", "Scandium-Setup.bat", "Uninstall-Scandium.bat", "Check-Prerequisites.bat") { Copy-Item (Join-Path $here $f) $out -Force }

if (-not $NoExe) {
# Single program Scandium-Setup.exe (IExpress, included in Windows): contains the package, the certificate and the assistant.
try {
    $exe = Join-Path $out "Scandium-Setup.exe"
    if (Test-Path $exe) { Remove-Item $exe -Force }
    $files = @((Split-Path $msix -Leaf), "Scandium.cer", "Scandium-Setup.ps1", "Scandium-Setup.bat", "Uninstall-Scandium.bat", "Check-Prerequisites.bat")
    $sed = New-Object System.Text.StringBuilder
    [void]$sed.AppendLine("[Version]"); [void]$sed.AppendLine("Class=IEXPRESS"); [void]$sed.AppendLine("SEDVersion=3")
    [void]$sed.AppendLine("[Options]"); [void]$sed.AppendLine("PackagePurpose=InstallApp"); [void]$sed.AppendLine("ShowInstallProgramWindow=0")
    [void]$sed.AppendLine("HideExtractAnimation=1"); [void]$sed.AppendLine("UseLongFileName=1"); [void]$sed.AppendLine("InsideCompressed=0")
    [void]$sed.AppendLine("CAB_FixedSize=0"); [void]$sed.AppendLine("CAB_ResvCodeSigning=0"); [void]$sed.AppendLine("RebootMode=N")
    [void]$sed.AppendLine("InstallPrompt="); [void]$sed.AppendLine("DisplayLicense="); [void]$sed.AppendLine("FinishMessage=")
    [void]$sed.AppendLine("TargetName=%TargetName%"); [void]$sed.AppendLine("FriendlyName=%FriendlyName%"); [void]$sed.AppendLine("AppLaunched=%AppLaunched%")
    [void]$sed.AppendLine("PostInstallCmd=<None>"); [void]$sed.AppendLine("AdminQuietInstCmd="); [void]$sed.AppendLine("UserQuietInstCmd=")
    [void]$sed.AppendLine("SourceFiles=SourceFiles")
    [void]$sed.AppendLine("[Strings]"); [void]$sed.AppendLine("TargetName=$exe"); [void]$sed.AppendLine("FriendlyName=Scandium setup")
    [void]$sed.AppendLine("AppLaunched=powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File Scandium-Setup.ps1")
    for ($k = 0; $k -lt $files.Count; $k++) { [void]$sed.AppendLine("FILE$k=""" + $files[$k] + """") }
    [void]$sed.AppendLine("[SourceFiles]"); [void]$sed.AppendLine("SourceFiles0=$out\")
    [void]$sed.AppendLine("[SourceFiles0]")
    for ($k = 0; $k -lt $files.Count; $k++) { [void]$sed.AppendLine("%FILE$k%=") }
    $sedPath = Join-Path $here "Scandium-Setup.sed"
    [System.IO.File]::WriteAllText($sedPath, $sed.ToString(), [System.Text.Encoding]::Default)
    Start-Process -FilePath "iexpress.exe" -ArgumentList "/N /Q `"$sedPath`"" -Wait -WindowStyle Hidden
    for ($w = 0; $w -lt 60 -and -not (Test-Path $exe); $w++) { Start-Sleep -Seconds 2 }
    if (Test-Path $exe) { Sign-File $exe } else { Write-Host "Scandium-Setup.exe could not be created (IExpress): use Scandium-Setup.bat." -ForegroundColor Yellow }
} catch { Write-Host ("Scandium-Setup.exe not created: " + $_.Exception.Message + " - use Scandium-Setup.bat.") -ForegroundColor Yellow }
}

Info "Done"
Write-Host "Installer: $msix" -ForegroundColor Green
Write-Host "To install: double-click Scandium-Setup.exe (or Scandium-Setup.bat) in  $out"
Write-Host "It checks and installs the prerequisites, then installs / repairs / uninstalls Scandium."

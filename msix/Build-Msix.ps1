<#
  Build-Msix.ps1 - fabrique l'installeur MSIX de Scandium.
  Étapes : compilation (dotnet publish) -> assemblage du paquet -> certificat -> signature.
  Résultat : dossier msix\sortie  (Scandium-Setup.exe, Scandium-Setup.bat, Scandium_<version>_x64.msix, Scandium.cer, Desinstaller-Scandium.bat...)

  Paramètres (tous facultatifs) :
    -Version      "0.1.0.0"          numéro de version du paquet (4 nombres)
    -PfxPath      chemin d'un certificat .pfx de signature de code que VOUS possédez (sinon : certificat auto-signé)
    -PfxPassword  mot de passe de ce .pfx
    -AutoInstall  installe sans demander les outils manquants (SDK .NET 8, SDK Windows) avec winget
#>
param(
    [string]$Version = "0.1.0.0",
    [string]$PfxPath = "",
    [string]$PfxPassword = "",
    [switch]$AutoInstall
)
$ErrorActionPreference = "Stop"
$here  = $PSScriptRoot
$root  = Split-Path -Parent $here
$stage = Join-Path $here "paquet"
$out   = Join-Path $here "sortie"

function Info($t) { Write-Host "`n=== $t" -ForegroundColor Cyan }

# ---------- 1. Outils du SDK Windows (makeappx, signtool) ----------
function Find-SdkTool([string]$name) {
    $dirs = @()
    foreach ($b in @("${env:ProgramFiles(x86)}\Windows Kits\10\bin", "$env:ProgramFiles\Windows Kits\10\bin")) {
        if (Test-Path $b) {
            $dirs += Get-ChildItem $b -Directory | Where-Object { $_.Name -match '^10\.' } |
                     Sort-Object { [version]$_.Name } -Descending | ForEach-Object { Join-Path $_.FullName "x64" }
        }
    }
    # Le paquet NuGet du projet (Microsoft.Windows.SDK.BuildTools) contient aussi ces outils.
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
    Write-Host "$what est introuvable." -ForegroundColor Yellow
    if (-not (Get-Command winget -ErrorAction SilentlyContinue)) {
        Write-Host "winget n'est pas disponible : installez $what à la main, puis relancez." -ForegroundColor Red; exit 1
    }
    $go = $AutoInstall
    if (-not $go) { $go = (Read-Host "Installer $what maintenant avec winget ? (O/N)") -match '^[oOyY]' }
    if (-not $go) { Write-Host "Installation refusée : arrêt." -ForegroundColor Red; exit 1 }
    & winget install --id $wingetId -e --accept-package-agreements --accept-source-agreements
    if ($LASTEXITCODE -ne 0) { Write-Host "L'installation de $what a échoué." -ForegroundColor Red; exit 1 }
}

Info "Vérification des outils de fabrication"
$hasDotnet8 = $false
if (Get-Command dotnet -ErrorAction SilentlyContinue) { $hasDotnet8 = [bool](& dotnet --list-sdks 2>$null | Where-Object { $_ -match '^8\.' }) }
if (-not $hasDotnet8) {
    Ensure-WithWinget "le SDK .NET 8" "Microsoft.DotNet.SDK.8"
    $env:Path = [Environment]::GetEnvironmentVariable("Path", "Machine") + ";" + [Environment]::GetEnvironmentVariable("Path", "User")
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { Write-Host "SDK .NET 8 installé : fermez cette fenêtre et relancez le script." -ForegroundColor Yellow; exit 1 }
}
Write-Host "SDK .NET 8 : OK"
$makeappx = Find-SdkTool "makeappx.exe"
$signtool = Find-SdkTool "signtool.exe"
if (-not $makeappx -or -not $signtool) {
    Ensure-WithWinget "le SDK Windows (makeappx, signtool)" "Microsoft.WindowsSDK.10.0.22621"
    $makeappx = Find-SdkTool "makeappx.exe"; $signtool = Find-SdkTool "signtool.exe"
    if (-not $makeappx -or -not $signtool) { Write-Host "Outils toujours introuvables : relancez le script dans une nouvelle fenêtre." -ForegroundColor Red; exit 1 }
}
Write-Host "makeappx : $makeappx"
Write-Host "signtool : $signtool"

# ---------- 2. Compilation ----------
Info "Compilation de Scandium (dotnet publish, Release x64, autonome)"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
& dotnet publish (Join-Path $root "Scandium\Scandium.csproj") -c Release -r win-x64 -p:Platform=x64 -p:SelfContained=true -o $stage
if ($LASTEXITCODE -ne 0) { Write-Host "La compilation a échoué (voir les messages ci-dessus)." -ForegroundColor Red; exit 1 }
if (-not (Test-Path (Join-Path $stage "Scandium.exe"))) { Write-Host "Scandium.exe est introuvable après la compilation." -ForegroundColor Red; exit 1 }

# Un paquet MSIX cherche ses ressources dans resources.pri
$pri = Join-Path $stage "Scandium.pri"
if ((Test-Path $pri) -and -not (Test-Path (Join-Path $stage "resources.pri"))) { Copy-Item $pri (Join-Path $stage "resources.pri") }
Get-ChildItem $stage -Filter *.pdb -Recurse | Remove-Item -Force -ErrorAction SilentlyContinue

# Logos du paquet
New-Item -ItemType Directory -Force -Path (Join-Path $stage "Assets") | Out-Null
Copy-Item (Join-Path $here "Assets\*.png") (Join-Path $stage "Assets") -Force

# ---------- 3. Certificat de signature ----------
Info "Certificat de signature"
New-Item -ItemType Directory -Force -Path $out | Out-Null
$certDir = Join-Path $here "certificat"
New-Item -ItemType Directory -Force -Path $certDir | Out-Null
if ($PfxPath -ne "") {
    $pfx = $PfxPath; $pfxPass = $PfxPassword
    Write-Host "Certificat fourni : $pfx"
} else {
    $pfx = Join-Path $certDir "Scandium.pfx"
    $pfxPass = "scandium"       # certificat de développement : le mot de passe n'a rien de secret
    if (-not (Test-Path $pfx)) {
        Write-Host "Création d'un certificat auto-signé (valable 5 ans)..."
        $c = New-SelfSignedCertificate -Type Custom -Subject "CN=Scandium" -KeyUsage DigitalSignature -FriendlyName "Scandium (auto-signé)" `
             -CertStoreLocation "Cert:\CurrentUser\My" -NotAfter (Get-Date).AddYears(5) `
             -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}")
        Export-PfxCertificate -Cert $c -FilePath $pfx -Password (ConvertTo-SecureString $pfxPass -Force -AsPlainText) | Out-Null
        Remove-Item ("Cert:\CurrentUser\My\" + $c.Thumbprint) -ErrorAction SilentlyContinue     # on ne le laisse pas dans votre magasin personnel
    } else { Write-Host "Certificat existant réutilisé : $pfx" }
}
$flags = [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::Exportable
$cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($pfx, $pfxPass, $flags)
$publisher = $cert.Subject
Write-Host "Éditeur : $publisher"
[System.IO.File]::WriteAllBytes((Join-Path $out "Scandium.cer"), $cert.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))

# ---------- 4. Manifeste ----------
Info "Manifeste"
$tpl = Get-Content (Join-Path $here "AppxManifest.template.xml") -Raw -Encoding UTF8
$tpl = $tpl.Replace("{{PUBLISHER}}", [System.Security.SecurityElement]::Escape($publisher)).Replace("{{VERSION}}", $Version)
[System.IO.File]::WriteAllText((Join-Path $stage "AppxManifest.xml"), $tpl, (New-Object System.Text.UTF8Encoding($false)))

# ---------- 5. Paquet + signature ----------
Info "Création et signature du paquet"
$msix = Join-Path $out ("Scandium_{0}_x64.msix" -f $Version)
Get-ChildItem $out -Filter *.msix | Remove-Item -Force
& $makeappx pack /d $stage /p $msix /o
if ($LASTEXITCODE -ne 0) { Write-Host "makeappx a échoué." -ForegroundColor Red; exit 1 }
function Sign-File([string]$file) {
    $base = @("sign", "/fd", "SHA256", "/f", $pfx)
    if ($pfxPass -ne "") { $base += @("/p", $pfxPass) }
    # Avec horodatage (la signature reste valable après l'expiration du certificat) ; sans, si le serveur est injoignable.
    $withTs = $base + @("/tr", "http://timestamp.digicert.com", "/td", "SHA256", $file)
    & $signtool @withTs 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) {
        Write-Host "Horodatage indisponible : signature sans horodatage." -ForegroundColor Yellow
        $noTs = $base + @($file)
        & $signtool @noTs
        if ($LASTEXITCODE -ne 0) { Write-Host "La signature de $file a échoué." -ForegroundColor Red; exit 1 }
    }
    $sig = Get-AuthenticodeSignature -FilePath $file
    if (-not $sig.SignerCertificate -or $sig.SignerCertificate.Thumbprint -ne $cert.Thumbprint) { Write-Host "Signature non vérifiée sur $file." -ForegroundColor Red; exit 1 }
    Write-Host ("Signé : {0}  ({1})" -f (Split-Path $file -Leaf), $sig.SignerCertificate.Subject)
}
Sign-File $msix

# ---------- 6. Assistant d'installation ----------
Info "Assistant d'installation (vérification des prérequis, installation, réparation, désinstallation)"
foreach ($f in "Scandium-Setup.ps1", "Scandium-Setup.bat", "Desinstaller-Scandium.bat", "Verifier-Prerequis.bat") { Copy-Item (Join-Path $here $f) $out -Force }

# Programme unique Scandium-Setup.exe (IExpress, présent dans Windows) : contient le paquet, le certificat et l'assistant.
try {
    $exe = Join-Path $out "Scandium-Setup.exe"
    if (Test-Path $exe) { Remove-Item $exe -Force }
    $files = @((Split-Path $msix -Leaf), "Scandium.cer", "Scandium-Setup.ps1", "Scandium-Setup.bat", "Desinstaller-Scandium.bat", "Verifier-Prerequis.bat")
    $sed = New-Object System.Text.StringBuilder
    [void]$sed.AppendLine("[Version]"); [void]$sed.AppendLine("Class=IEXPRESS"); [void]$sed.AppendLine("SEDVersion=3")
    [void]$sed.AppendLine("[Options]"); [void]$sed.AppendLine("PackagePurpose=InstallApp"); [void]$sed.AppendLine("ShowInstallProgramWindow=0")
    [void]$sed.AppendLine("HideExtractAnimation=1"); [void]$sed.AppendLine("UseLongFileName=1"); [void]$sed.AppendLine("InsideCompressed=0")
    [void]$sed.AppendLine("CAB_FixedSize=0"); [void]$sed.AppendLine("CAB_ResvCodeSigning=0"); [void]$sed.AppendLine("RebootMode=N")
    [void]$sed.AppendLine("InstallPrompt="); [void]$sed.AppendLine("DisplayLicense="); [void]$sed.AppendLine("FinishMessage=")
    [void]$sed.AppendLine("TargetName=%TargetName%"); [void]$sed.AppendLine("FriendlyName=%FriendlyName%"); [void]$sed.AppendLine("AppLaunched=%AppLaunched%")
    [void]$sed.AppendLine("PostInstallCmd=<None>"); [void]$sed.AppendLine("AdminQuietInstCmd="); [void]$sed.AppendLine("UserQuietInstCmd=")
    [void]$sed.AppendLine("SourceFiles=SourceFiles")
    [void]$sed.AppendLine("[Strings]"); [void]$sed.AppendLine("TargetName=$exe"); [void]$sed.AppendLine("FriendlyName=Installation de Scandium")
    [void]$sed.AppendLine("AppLaunched=powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File Scandium-Setup.ps1")
    for ($k = 0; $k -lt $files.Count; $k++) { [void]$sed.AppendLine("FILE$k=""" + $files[$k] + """") }
    [void]$sed.AppendLine("[SourceFiles]"); [void]$sed.AppendLine("SourceFiles0=$out\")
    [void]$sed.AppendLine("[SourceFiles0]")
    for ($k = 0; $k -lt $files.Count; $k++) { [void]$sed.AppendLine("%FILE$k%=") }
    $sedPath = Join-Path $here "Scandium-Setup.sed"
    [System.IO.File]::WriteAllText($sedPath, $sed.ToString(), [System.Text.Encoding]::Default)
    Start-Process -FilePath "iexpress.exe" -ArgumentList "/N /Q `"$sedPath`"" -Wait -WindowStyle Hidden
    for ($w = 0; $w -lt 60 -and -not (Test-Path $exe); $w++) { Start-Sleep -Seconds 2 }
    if (Test-Path $exe) { Sign-File $exe } else { Write-Host "Scandium-Setup.exe n'a pas pu être créé (IExpress) : utilisez Scandium-Setup.bat." -ForegroundColor Yellow }
} catch { Write-Host ("Scandium-Setup.exe non créé : " + $_.Exception.Message + " - utilisez Scandium-Setup.bat.") -ForegroundColor Yellow }

Info "Terminé"
Write-Host "Installeur : $msix" -ForegroundColor Green
Write-Host "Pour installer : double-cliquez sur Scandium-Setup.exe (ou Scandium-Setup.bat) dans  $out"
Write-Host "Il vérifie et installe les prérequis, installe / répare / désinstalle Scandium."

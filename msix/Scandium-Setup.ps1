<#
  Scandium-Setup.ps1 - assistant d'installation de Scandium : vérification des prérequis, installation, réparation, désinstallation.

  Sans paramètre : ouvre la fenêtre d'installation.
  En ligne de commande :
    -Action Check       affiche l'état des prérequis (aucun droit particulier)
    -Action Install     corrige les prérequis puis installe (ou met à jour) Scandium
    -Action Repair      réinstalle par-dessus (réglages conservés) et réapprouve le certificat
    -Action Uninstall   désinstalle Scandium
    -Silent             pas de fenêtre ni de pause (pour un déploiement automatisé)
    -NoShortcut         Install : ne crée pas de raccourci sur le Bureau
    -NoBackup           Uninstall : ne sauvegarde pas les réglages dans Documents
    -KeepCertificate    Uninstall : laisse le certificat Scandium dans « Personnes de confiance »
  Journal : %TEMP%\Scandium-Setup.log
#>
param(
    [ValidateSet("Gui", "Check", "Install", "Repair", "Uninstall")][string]$Action = "Gui",
    [switch]$Silent,
    [switch]$NoShortcut,
    [switch]$NoBackup,
    [switch]$KeepCertificate
)
$ErrorActionPreference = "Stop"
$PackageName = "Scandium.PdfReader"
$dir = $PSScriptRoot
$LogFile = Join-Path $env:TEMP "Scandium-Setup.log"
$script:LogBox = $null

function Log([string]$text) {
    $line = "{0:HH:mm:ss}  {1}" -f (Get-Date), $text
    try { Add-Content -Path $LogFile -Value $line -Encoding UTF8 } catch {}
    if ($script:LogBox) { $script:LogBox.AppendText($line + [Environment]::NewLine); [System.Windows.Forms.Application]::DoEvents() }
    elseif (-not $Silent) { Write-Host $line }
}

function Test-Admin {
    ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Restart-Elevated {
    $a = @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "`"$PSCommandPath`"", "-Action", $Action)
    if ($Silent) { $a += "-Silent" }
    if ($NoShortcut) { $a += "-NoShortcut" }
    if ($NoBackup) { $a += "-NoBackup" }
    if ($KeepCertificate) { $a += "-KeepCertificate" }
    $style = "Normal"; if ($Action -eq "Gui") { $style = "Hidden" }
    # -Wait : indispensable quand le script a été extrait dans un dossier temporaire par Scandium-Setup.exe (supprimé à la fin du processus lancé)
    Start-Process powershell.exe -Verb RunAs -Wait -WindowStyle $style -ArgumentList $a -WorkingDirectory $dir
}

# ------------------------------------------------------------------ fichiers du paquet
function Get-MsixFile { Get-ChildItem $dir -Filter "Scandium_*.msix" -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1 }
$CerPath = Join-Path $dir "Scandium.cer"
function Get-CerThumbprint {
    if (-not (Test-Path $CerPath)) { return $null }
    (New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($CerPath)).Thumbprint
}
function Get-Installed { Get-AppxPackage -Name $PackageName -ErrorAction SilentlyContinue | Select-Object -First 1 }

# ------------------------------------------------------------------ prérequis
function Test-Sideload {
    foreach ($k in @("HKLM:\SOFTWARE\Policies\Microsoft\Windows\Appx", "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock")) {
        try { if ((Get-ItemProperty -Path $k -Name AllowAllTrustedApps -ErrorAction Stop).AllowAllTrustedApps -eq 0) { return $false } } catch {}
    }
    return $true
}

function Get-Checks {
    $list = New-Object System.Collections.ArrayList
    function Add-Check($id, $name, $ok, $detail, $fixable) {
        [void]$list.Add([pscustomobject]@{ Id = $id; Name = $name; Ok = [bool]$ok; Detail = $detail; Fixable = $fixable })
    }

    $build = [Environment]::OSVersion.Version.Build
    Add-Check "os" "Windows 10 (1809) ou plus récent" ($build -ge 17763) ("version $([Environment]::OSVersion.Version)") $false
    Add-Check "x64" "Windows 64 bits" ([Environment]::Is64BitOperatingSystem) "Scandium n'existe qu'en 64 bits" $false

    $free = 0; try { $free = (Get-PSDrive -Name ($env:SystemDrive.TrimEnd(':'))).Free / 1MB } catch {}
    Add-Check "disk" "Espace disque (500 Mo)" ($free -ge 500) ("{0:N0} Mo libres" -f $free) $false

    $svcOk = $true; $svcDetail = "service d'installation d'applications actif ou démarrable"
    try { $svc = Get-Service -Name AppXSvc -ErrorAction Stop; if ($svc.StartType -eq "Disabled") { $svcOk = $false; $svcDetail = "le service AppXSvc est désactivé" } }
    catch { $svcOk = $false; $svcDetail = "service AppXSvc introuvable" }
    Add-Check "svc" "Service d'installation (AppXSvc)" $svcOk $svcDetail (-not $svcOk)

    Add-Check "side" "Installation d'applications hors Store autorisée" (Test-Sideload) "stratégie « applications de confiance »" $true

    $msix = Get-MsixFile
    Add-Check "pkg" "Paquet Scandium (.msix) présent" ($null -ne $msix) $(if ($msix) { $msix.Name } else { "Scandium_*.msix introuvable à côté de ce script" }) $false

    $thumb = Get-CerThumbprint
    $sigOk = $false; $sigDetail = "paquet ou certificat manquant"
    if ($msix -and $thumb) {
        try {
            $sig = Get-AuthenticodeSignature -FilePath $msix.FullName
            if ($sig.SignerCertificate -and $sig.SignerCertificate.Thumbprint -eq $thumb) { $sigOk = $true; $sigDetail = "signé par " + $sig.SignerCertificate.Subject }
            else { $sigDetail = "la signature du paquet ne correspond pas au certificat fourni" }
        } catch { $sigDetail = "signature illisible : " + $_.Exception.Message }
    }
    Add-Check "sig" "Signature du paquet" $sigOk $sigDetail $false

    $trusted = $false
    if ($thumb) { $trusted = $null -ne (Get-ChildItem "Cert:\LocalMachine\TrustedPeople" -ErrorAction SilentlyContinue | Where-Object { $_.Thumbprint -eq $thumb }) }
    Add-Check "trust" "Certificat approuvé (Personnes de confiance)" $trusted $(if ($trusted) { "approuvé" } else { "à approuver (correction automatique)" }) ($null -ne $thumb)

    Add-Check "admin" "Droits administrateur" (Test-Admin) $(if (Test-Admin) { "oui" } else { "requis pour installer (demandés au lancement)" }) $false
    return , $list
}

function Repair-Check([string]$id) {
    switch ($id) {
        "svc" { Set-Service -Name AppXSvc -StartupType Manual; Start-Service -Name AppXSvc -ErrorAction SilentlyContinue; Log "Service AppXSvc réactivé." }
        "side" {
            foreach ($k in @("HKLM:\SOFTWARE\Policies\Microsoft\Windows\Appx", "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock")) {
                $has = $false; try { Get-ItemProperty -Path $k -Name AllowAllTrustedApps -ErrorAction Stop | Out-Null; $has = $true } catch {}
                if ($has) { Set-ItemProperty -Path $k -Name AllowAllTrustedApps -Value 1 -Type DWord }
            }
            Log "Installation d'applications de confiance autorisée."
        }
        "trust" {
            Import-Certificate -FilePath $CerPath -CertStoreLocation "Cert:\LocalMachine\TrustedPeople" | Out-Null
            Log "Certificat Scandium approuvé (Personnes de confiance)."
        }
    }
}

# ------------------------------------------------------------------ actions
function Invoke-Install([bool]$shortcut) {
    if (-not (Test-Admin)) { throw "Les droits administrateur sont nécessaires." }
    Log "Vérification des prérequis..."
    foreach ($c in (Get-Checks)) {
        if (-not $c.Ok -and $c.Fixable) { Log "Correction : $($c.Name)"; Repair-Check $c.Id }
    }
    $blocking = @(Get-Checks | Where-Object { -not $_.Ok })
    if ($blocking.Count -gt 0) { throw ("Prérequis manquant : " + (($blocking | ForEach-Object { $_.Name + " (" + $_.Detail + ")" }) -join " ; ")) }

    $msix = Get-MsixFile
    $was = Get-Installed
    Log ("Installation de {0}..." -f $msix.Name)
    try { Add-AppxPackage -Path $msix.FullName -ForceUpdateFromAnyVersion }
    catch {
        $m = $_.Exception.Message
        if ($was) { throw "Mise à jour impossible : $m`nSi le message parle d'un autre éditeur, désinstallez d'abord la version actuelle." }
        throw $m
    }
    $pkg = Get-Installed
    if (-not $pkg) { throw "Le paquet ne figure pas dans la liste des applications après l'installation." }
    Log ("Scandium {0} installé." -f $pkg.Version)
    if ($shortcut) { New-DesktopShortcut $pkg }
}

function New-DesktopShortcut($pkg) {
    try {
        $lnk = Join-Path ([Environment]::GetFolderPath("Desktop")) "Scandium.lnk"
        $sh = New-Object -ComObject WScript.Shell
        $s = $sh.CreateShortcut($lnk)
        $s.TargetPath = "explorer.exe"
        $s.Arguments = "shell:AppsFolder\" + $pkg.PackageFamilyName + "!Scandium"
        $s.IconLocation = (Join-Path $pkg.InstallLocation "Scandium.exe") + ",0"
        $s.Save()
        Log "Raccourci créé sur le Bureau."
    } catch { Log "Raccourci non créé : $($_.Exception.Message)" }
}

function Invoke-Repair {
    if (-not (Test-Admin)) { throw "Les droits administrateur sont nécessaires." }
    Log "Réparation : réapprobation du certificat et réinstallation par-dessus (vos réglages sont conservés)."
    Invoke-Install $false
}

function Invoke-Uninstall([bool]$backup, [bool]$removeCert) {
    if (-not (Test-Admin)) { throw "Les droits administrateur sont nécessaires." }
    $pkg = Get-Installed
    if (-not $pkg) { Log "Scandium n'est pas installé." }
    else {
        if ($backup) {
            # Les données du paquet sont supprimées avec lui : on en garde une copie dans Documents.
            $data = Join-Path $env:LOCALAPPDATA ("Packages\" + $pkg.PackageFamilyName + "\LocalCache\Local\Scandium")
            if (Test-Path $data) {
                $dest = Join-Path ([Environment]::GetFolderPath("MyDocuments")) ("Scandium-sauvegarde-" + (Get-Date -Format "yyyyMMdd-HHmmss"))
                Copy-Item $data $dest -Recurse -Force
                Log "Réglages et historique sauvegardés dans : $dest"
            }
        }
        Get-Process -Name "Scandium" -ErrorAction SilentlyContinue | ForEach-Object { try { $_.CloseMainWindow() | Out-Null } catch {} }
        Start-Sleep -Milliseconds 800
        Log "Désinstallation de Scandium $($pkg.Version)..."
        Remove-AppxPackage -Package $pkg.PackageFullName
        Log "Scandium est désinstallé."
    }
    $lnk = Join-Path ([Environment]::GetFolderPath("Desktop")) "Scandium.lnk"
    if (Test-Path $lnk) { Remove-Item $lnk -Force; Log "Raccourci du Bureau supprimé." }
    if ($removeCert) {
        $thumb = Get-CerThumbprint
        if ($thumb) {
            Get-ChildItem "Cert:\LocalMachine\TrustedPeople" | Where-Object { $_.Thumbprint -eq $thumb } | Remove-Item -Force
            Log "Certificat Scandium retiré de « Personnes de confiance »."
        }
    }
}

function Write-CheckTable {
    foreach ($c in (Get-Checks)) {
        $mark = "[ OK ]"; if (-not $c.Ok) { $mark = "[ !! ]" }
        Write-Host ("{0} {1}  -  {2}" -f $mark, $c.Name, $c.Detail)
    }
    $p = Get-Installed
    if ($p) { Write-Host ("Scandium {0} est actuellement installé." -f $p.Version) } else { Write-Host "Scandium n'est pas installé." }
}

# ------------------------------------------------------------------ fenêtre
function Show-Gui {
    Add-Type -AssemblyName System.Windows.Forms
    Add-Type -AssemblyName System.Drawing
    [System.Windows.Forms.Application]::EnableVisualStyles()

    $form = New-Object System.Windows.Forms.Form
    $form.Text = "Installation de Scandium"
    $form.Size = New-Object System.Drawing.Size(760, 640)
    $form.StartPosition = "CenterScreen"
    $form.FormBorderStyle = "FixedDialog"; $form.MaximizeBox = $false
    $form.Font = New-Object System.Drawing.Font("Segoe UI", 9.5)

    $title = New-Object System.Windows.Forms.Label
    $title.Text = "Scandium"; $title.Font = New-Object System.Drawing.Font("Segoe UI Semibold", 20)
    $title.Location = New-Object System.Drawing.Point(18, 12); $title.AutoSize = $true
    $form.Controls.Add($title)

    $status = New-Object System.Windows.Forms.Label
    $status.Location = New-Object System.Drawing.Point(20, 58); $status.Size = New-Object System.Drawing.Size(710, 24)
    $form.Controls.Add($status)

    $lv = New-Object System.Windows.Forms.ListView
    $lv.View = "Details"; $lv.FullRowSelect = $true; $lv.GridLines = $false; $lv.HideSelection = $true
    $lv.Location = New-Object System.Drawing.Point(20, 88); $lv.Size = New-Object System.Drawing.Size(710, 232)
    [void]$lv.Columns.Add("", 34); [void]$lv.Columns.Add("Contrôle", 330); [void]$lv.Columns.Add("Détail", 340)
    $form.Controls.Add($lv)

    $cbShortcut = New-Object System.Windows.Forms.CheckBox
    $cbShortcut.Text = "Créer un raccourci sur le Bureau"; $cbShortcut.Checked = $true
    $cbShortcut.Location = New-Object System.Drawing.Point(22, 330); $cbShortcut.AutoSize = $true
    $form.Controls.Add($cbShortcut)

    $cbBackup = New-Object System.Windows.Forms.CheckBox
    $cbBackup.Text = "À la désinstallation : sauvegarder mes réglages et mon historique dans Documents"; $cbBackup.Checked = $true
    $cbBackup.Location = New-Object System.Drawing.Point(22, 356); $cbBackup.AutoSize = $true
    $form.Controls.Add($cbBackup)

    $cbCert = New-Object System.Windows.Forms.CheckBox
    $cbCert.Text = "À la désinstallation : retirer aussi le certificat Scandium"; $cbCert.Checked = $true
    $cbCert.Location = New-Object System.Drawing.Point(22, 382); $cbCert.AutoSize = $true
    $form.Controls.Add($cbCert)

    function New-Button($text, $x, $w) {
        $b = New-Object System.Windows.Forms.Button
        $b.Text = $text; $b.Location = New-Object System.Drawing.Point($x, 414); $b.Size = New-Object System.Drawing.Size($w, 36)
        $form.Controls.Add($b); return $b
    }
    $bInstall = New-Button "Installer / Mettre à jour" 20 170
    $bRepair = New-Button "Réparer" 196 100
    $bUninstall = New-Button "Désinstaller" 302 110
    $bCheck = New-Button "Revérifier" 418 100
    $bClose = New-Button "Fermer" 630 100
    $bInstall.Font = New-Object System.Drawing.Font("Segoe UI Semibold", 9.5)

    $logBox = New-Object System.Windows.Forms.TextBox
    $logBox.Multiline = $true; $logBox.ReadOnly = $true; $logBox.ScrollBars = "Vertical"
    $logBox.Location = New-Object System.Drawing.Point(20, 464); $logBox.Size = New-Object System.Drawing.Size(710, 130)
    $logBox.Font = New-Object System.Drawing.Font("Consolas", 9)
    $form.Controls.Add($logBox)
    $script:LogBox = $logBox

    $refresh = {
        $lv.Items.Clear()
        $allOk = $true
        foreach ($c in (Get-Checks)) {
            $mark = [string][char]0x2714; if (-not $c.Ok) { $mark = [string][char]0x2718; if ($c.Id -ne "admin") { $allOk = $allOk -and $c.Fixable } }
            $it = New-Object System.Windows.Forms.ListViewItem($mark)
            [void]$it.SubItems.Add($c.Name); [void]$it.SubItems.Add([string]$c.Detail)
            if ($c.Ok) { $it.ForeColor = [System.Drawing.Color]::FromArgb(16, 124, 16) }
            elseif ($c.Fixable) { $it.ForeColor = [System.Drawing.Color]::FromArgb(157, 93, 0) }
            else { $it.ForeColor = [System.Drawing.Color]::FromArgb(196, 43, 28) }
            [void]$lv.Items.Add($it)
        }
        $p = Get-Installed
        if ($p) { $status.Text = "Scandium $($p.Version) est installé sur ce PC." } else { $status.Text = "Scandium n'est pas encore installé sur ce PC." }
        $bUninstall.Enabled = ($null -ne $p)
        $bRepair.Enabled = ($null -ne $p)
        $bInstall.Enabled = $allOk
    }

    $run = {
        param([scriptblock]$work)
        $form.UseWaitCursor = $true
        foreach ($b in @($bInstall, $bRepair, $bUninstall, $bCheck)) { $b.Enabled = $false }
        try { & $work }
        catch { Log ("ERREUR : " + $_.Exception.Message); [System.Windows.Forms.MessageBox]::Show($_.Exception.Message, "Scandium", "OK", "Error") | Out-Null }
        finally { $form.UseWaitCursor = $false; $bCheck.Enabled = $true; & $refresh }
    }

    $bInstall.Add_Click({ & $run { Invoke-Install $cbShortcut.Checked; [System.Windows.Forms.MessageBox]::Show("Scandium est installé.`nCherchez « Scandium » dans le menu Démarrer.", "Scandium", "OK", "Information") | Out-Null } })
    $bRepair.Add_Click({ & $run { Invoke-Repair; [System.Windows.Forms.MessageBox]::Show("Réparation terminée.", "Scandium", "OK", "Information") | Out-Null } })
    $bUninstall.Add_Click({
        $r = [System.Windows.Forms.MessageBox]::Show("Désinstaller Scandium ?", "Scandium", "YesNo", "Question")
        if ($r -eq "Yes") { & $run { Invoke-Uninstall $cbBackup.Checked $cbCert.Checked } }
    })
    $bCheck.Add_Click({ & $refresh })
    $bClose.Add_Click({ $form.Close() })

    $form.Add_Shown({ & $refresh; Log "Prêt. Journal : $LogFile" })
    [void]$form.ShowDialog()
}

# ------------------------------------------------------------------ point d'entrée
try {
    if ($Action -ne "Check" -and -not (Test-Admin)) { Restart-Elevated; exit 0 }
    switch ($Action) {
        "Gui"       { Show-Gui }
        "Check"     { Write-CheckTable }
        "Install"   { Invoke-Install (-not $NoShortcut) }
        "Repair"    { Invoke-Repair }
        "Uninstall" { Invoke-Uninstall (-not $NoBackup) (-not $KeepCertificate) }
    }
    if ($Action -ne "Gui" -and -not $Silent) { Read-Host "Entrée pour fermer" | Out-Null }
    exit 0
}
catch {
    Log ("ERREUR : " + $_.Exception.Message)
    if (-not $Silent) { Write-Host $_.Exception.Message -ForegroundColor Red; Read-Host "Entrée pour fermer" | Out-Null }
    exit 1
}

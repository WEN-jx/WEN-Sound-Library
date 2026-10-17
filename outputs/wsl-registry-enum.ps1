# Full enumeration of WSL-related MSI product registrations (read-only) - FullName-safe
$ErrorActionPreference = "Continue"
$out = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\wsl-registry-enum.txt"
$lines = New-Object System.Collections.Generic.List[string]
function Add-Line($s) { $lines.Add($s) }

try {
    Add-Line "=== current user ==="
    $curUser = [System.Security.Principal.WindowsIdentity]::GetCurrent()
    Add-Line "  Name = $($curUser.Name)"
    $userSid = $curUser.User.Value
    Add-Line "  SID  = $userSid"
} catch { Add-Line "  (identity error: $($_.Exception.Message))"; $userSid = $null }
Add-Line ""

$udBase = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\UserData"

function Enum-Products($basePath, $label) {
    Add-Line "=== $label ==="
    if (-not (Test-Path $basePath)) { Add-Line "  (absent)"; Add-Line ""; return }
    foreach ($pk in (Get-ChildItem $basePath -ErrorAction SilentlyContinue)) {
        $ip = "$basePath\$($pk.PSChildName)\InstallProperties"
        if (Test-Path $ip) {
            $p = Get-ItemProperty -Path $ip -ErrorAction SilentlyContinue
            $name = $p.DisplayName; if (-not $name) { $name = $p.ProductName }
            Add-Line "  $($pk.PSChildName) : $name | v$($p.DisplayVersion)"
        } else { Add-Line "  $($pk.PSChildName) : (no InstallProperties)" }
    }
    Add-Line ""
}

Enum-Products "$udBase\S-1-5-18\Products" "HKLM UserData\S-1-5-18\Products\* (MACHINE context)"
if ($userSid) { Enum-Products "$udBase\$userSid\Products" "HKLM UserData\<userSid>\Products\* (USER context)" }

Add-Line "=== all other SIDs under UserData (first 30) ==="
try {
    $sids = Get-ChildItem $udBase -ErrorAction SilentlyContinue | Select-Object -First 30 -ExpandProperty PSChildName
    Add-Line ("  " + ($sids -join ", "))
} catch { Add-Line "  (error: $($_.Exception.Message))" }
Add-Line ""

Add-Line "=== HKCU Software\Microsoft\Installer\Products\* ==="
try {
    $hcu = "HKCU:\Software\Microsoft\Installer\Products"
    if (Test-Path $hcu) {
        $found = $false
        foreach ($pk in (Get-ChildItem $hcu -ErrorAction SilentlyContinue)) {
            $p = Get-ItemProperty -Path "$hcu\$($pk.PSChildName)" -ErrorAction SilentlyContinue
            Add-Line "  $($pk.PSChildName) : $($p.ProductName) | v$($p.ProductVersion)"
            $found = $true
        }
        if (-not $found) { Add-Line "  (none)" }
    } else { Add-Line "  (HKCU Installer\Products absent)" }
} catch { Add-Line "  (error: $($_.Exception.Message))" }
Add-Line ""

function Scan-Uninstall($basePath, $label) {
    Add-Line "=== $label ==="
    try {
        if (Test-Path $basePath) {
            $found = $false
            foreach ($k in (Get-ChildItem $basePath -ErrorAction SilentlyContinue)) {
                $p = Get-ItemProperty -Path "$basePath\$($k.PSChildName)" -ErrorAction SilentlyContinue
                if ($p.DisplayName -like "*Sound*") {
                    $found = $true
                    Add-Line "  $($k.PSChildName) : $($p.DisplayName) | v$($p.DisplayVersion) | inst=$($p.InstallDate)"
                    Add-Line "     UninstallString = $($p.UninstallString)"
                    Add-Line "     ModifyPath     = $($p.ModifyPath)"
                    Add-Line "     InstallSource  = $($p.InstallSource)"
                    Add-Line "     EstimatedSize  = $($p.EstimatedSize)"
                    Add-Line "     WindowsInstaller = $($p.WindowsInstaller)"
                }
            }
            if (-not $found) { Add-Line "  (none)" }
        } else { Add-Line "  (absent)" }
    } catch { Add-Line "  (error: $($_.Exception.Message))" }
    Add-Line ""
}

Scan-Uninstall "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall" "HKCU Uninstall\* containing 'Sound'"
Scan-Uninstall "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall" "HKLM Uninstall\* containing 'Sound'"

Add-Line "=== full value dump: userSid WSL InstallProperties (incl. ARP values) ==="
if ($userSid) {
    $ip = "$udBase\$userSid\Products\3F4E84A62E258514DB1EAAF4596B6267\InstallProperties"
    if (Test-Path $ip) {
        $p = Get-ItemProperty -Path $ip -ErrorAction SilentlyContinue
        foreach ($v in @("DisplayName","UninstallString","ModifyPath","InstallLocation","InstallSource","WindowsInstaller","EstimatedSize","AuthorizedCDFPrefix","Version","Language","Publisher","URLInfoAbout")) {
            Add-Line "    $v = $($p.$v)"
        }
    } else { Add-Line "  (absent)" }
}
Add-Line ""

Add-Line "=== check {6A48E4F3-52E2-4158-BDE1-AA4F95B62676} ARP keys directly ==="
foreach ($hive in @("HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall","HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")) {
    $k = "$hive\{6A48E4F3-52E2-4158-BDE1-AA4F95B62676}"
    if (Test-Path $k) {
        $p = Get-ItemProperty -Path $k -ErrorAction SilentlyContinue
        Add-Line "  EXISTS in $hive : $($p.DisplayName) v$($p.DisplayVersion)"
        Add-Line "     UninstallString = $($p.UninstallString)"
        Add-Line "     ModifyPath     = $($p.ModifyPath)"
        Add-Line "     InstallDate    = $($p.InstallDate)"
    } else {
        Add-Line "  absent in $hive"
    }
}

try { $lines | Out-File -FilePath $out -Encoding utf8 } catch { }
Write-Output "probe finished"

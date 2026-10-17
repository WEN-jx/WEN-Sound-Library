# Last registration path check: HKLM Classes\Installer\Products (per-machine product registration)
$out = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\classes-installer-check.txt"
$lines = New-Object System.Collections.Generic.List[string]

$lines.Add("=== HKLM\SOFTWARE\Classes\Installer\Products\3F4E84A62E258514DB1EAAF4596B6267 ===")
$k = "HKLM:\SOFTWARE\Classes\Installer\Products\3F4E84A62E258514DB1EAAF4596B6267"
if (Test-Path $k) {
    $p = Get-ItemProperty -Path $k -ErrorAction SilentlyContinue
    $lines.Add("  EXISTS : $($p.ProductName) | $($p.PackageName)"
} else {
    $lines.Add("  absent"
}
$lines.Add("")

$lines.Add("=== HKCU\SOFTWARE\Classes\Installer\Products\3F4E84A62E258514DB1EAAF4596B6267 (per-user product classes) ===")
$k2 = "HKCU:\SOFTWARE\Classes\Installer\Products\3F4E84A62E258514DB1EAAF4596B6267"
if (Test-Path $k2) {
    $p2 = Get-ItemProperty -Path $k2 -ErrorAction SilentlyContinue
    $lines.Add("  EXISTS : $($p2.ProductName) | $($p2.PackageName)"
    $sub = Get-ChildItem $k2 -ErrorAction SilentlyContinue
    foreach ($s in $sub) { $lines.Add("    subkey: $($s.PSChildName)" }
} else {
    $lines.Add("  absent"
}
$lines.Add("")

$lines.Add("=== HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\UserData\* (per-user side UserData) ===")
$u = "HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\UserData"
if (Test-Path $u) {
    foreach ($s in (Get-ChildItem $u -ErrorAction SilentlyContinue)) {
        $lines.Add("  $($s.PSChildName)"
    }
} else {
    $lines.Add("  (absent)"
}
$lines.Add("")

$lines.Add("=== reference: VC++ 2022 X64 Min (per-machine) Classes\Installer\Products key check ===")
# VC++ 2022 mangled = 0FC2A1394042AE54285F437553EAA609 (from UserData S-1-5-18 scan)
$vc = "HKLM:\SOFTWARE\Classes\Installer\Products\0FC2A1394042AE54285F437553EAA609"
if (Test-Path $vc) {
    $pv = Get-ItemProperty -Path $vc -ErrorAction SilentlyContinue
    $lines.Add("  VC++ 2022 EXISTS in HKLM Classes : $($pv.ProductName)"
} else {
    $lines.Add("  VC++ 2022 absent in HKLM Classes (info)"
}

try { $lines | Out-File -FilePath $out -Encoding utf8 } catch { }
Write-Output "done"

# 1.0.2 screen-capture verify (ASCII-only, self-contained)
$ErrorActionPreference = 'Continue'
$exe = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\WEN-Sound-Library-1.0.2-win-x64\WENSoundLibrary.App.exe"
$rep = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\gui-verify-102sc-20261016.txt"
$pngMain = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\gui-mainwindow-102sc-20261016.png"
$out = New-Object System.Collections.ArrayList
function Log($m) { $null = $out.Add($m); Set-Content -Path $rep -Value ($out -join "`n") -Encoding UTF8 }

Log "script_start screen-capture mode"
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

$sigFg = @"
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out W32RECT r);
public struct W32RECT { public int Left; public int Top; public int Right; public int Bottom; }
"@
Add-Type -MemberDefinition $sigFg -Name W32Fg2 -Namespace WSL -PassThru | Out-Null
Log "assemblies_ready"

$appDir = Split-Path $exe
$p = Start-Process -FilePath $exe -WorkingDirectory $appDir -PassThru
Log ("launched pid=" + $p.Id)
$sw = [System.Diagnostics.Stopwatch]::StartNew()
while ($sw.Elapsed.TotalSeconds -lt 30) {
    $p.Refresh()
    if ($p.HasExited) { Log "app_exited_early=TRUE"; break }
    if ($p.MainWindowHandle -ne [IntPtr]::Zero) { break }
    Start-Sleep -Milliseconds 500
}
$hwnd = $p.MainWindowHandle
Log ("window_handle=" + $hwnd.ToInt64() + " title=" + $p.MainWindowTitle)
$null = [WSL.W32Fg2]::ShowWindow($hwnd, 9)
$null = [WSL.W32Fg2]::SetForegroundWindow($hwnd)
Start-Sleep -Seconds 8

$rect = New-Object WSL.W32Fg2+W32RECT
$null = [WSL.W32Fg2]::GetWindowRect($hwnd, [ref]$rect)
$wx = $rect.Left; $wy = $rect.Top
$ww = $rect.Right - $rect.Left; $wh = $rect.Bottom - $rect.Top
Log ("window_rect=(" + $wx + "," + $wy + ") size=" + $ww + "x" + $wh)

try {
    $bmp = New-Object System.Drawing.Bitmap($ww, $wh)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($wx, $wy, 0, 0, (New-Object System.Drawing.Size($ww, $wh)))
    $bmp.Save($pngMain, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    Log ("screen_capture_saved=" + (Test-Path $pngMain))
} catch {
    Log ("capture_err=" + $_)
}

try {
    $ae = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
    $condB = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
    $btns = $ae.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condB)
    $en = 0; $dis = @()
    foreach ($b in $btns) {
        if ($b.Current.IsEnabled) { $en++ } else { $dis += $b.Current.Name }
    }
    Log ("buttons_total=" + $btns.Count + " enabled=" + $en + " disabled=" + $dis.Count + " names=" + ($dis -join "|"))
} catch {
    Log ("uia_err=" + $_.Exception.Message)
}

try {
    $null = $p.CloseMainWindow()
    Start-Sleep -Seconds 2
    if (-not $p.HasExited) { $p.Kill() }
    Log ("app_closed=True exit=" + $p.ExitCode)
} catch {
    Log ("close_err=" + $_)
}
Log "script_end"

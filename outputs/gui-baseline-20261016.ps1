# GUI baseline v3 - ASCII only, incremental report (V1 quality audit Phase B)
# Evidence collection: D3 (disabled buttons) + D4 (white-on-white in ComboBox dropdown)
$ErrorActionPreference = 'Continue'
$exe = "C:\Users\W E N\AppData\Local\Programs\WEN Sound Library\WENSoundLibrary.App.exe"
$rep = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\gui-baseline-20261016.txt"
$pngMain = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\gui-baseline-main-20261016.png"
$pngDrop = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\gui-baseline-dropdown-20261016.png"
$out = New-Object System.Collections.ArrayList
function Log($m) { $null = $out.Add($m); Set-Content -Path $rep -Value ($out -join "`n") -Encoding UTF8 }

Log ("script_start exe=" + $exe)

try {
  Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
  Log "uia_loaded=True"
} catch {
  Log ("uia_loaded=False err=" + $_)
}

try {
  Add-Type -AssemblyName System.Drawing
  Log "drawing_loaded=True"
} catch {
  Log ("drawing_loaded=False err=" + $_)
}

$sig = @"
using System;
using System.Runtime.InteropServices;
public struct W32RECT { public int Left; public int Top; public int Right; public int Bottom; }
public class W32 {
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out W32RECT r);
  [DllImport("user32.dll")] public static extern IntPtr GetWindowDC(IntPtr hWnd);
  [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);
  [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hdc);
  [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int cx, int cy);
  [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
  [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr ho);
  [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);
}
"@
try {
  Add-Type -MemberDefinition $sig -Name W32Lib -Namespace WSL -PassThru | Out-Null
  Log "pinvoke_loaded=True"
} catch {
  Log ("pinvoke_loaded=False err=" + $_)
}

$appDir = Split-Path $exe
Log ("app_dir=" + $appDir)
$p = Start-Process -FilePath $exe -WorkingDirectory $appDir -PassThru
Log ("launched pid=" + $p.Id)
$sw = [System.Diagnostics.Stopwatch]::StartNew()
while ($sw.Elapsed.TotalSeconds -lt 30) {
  $p.Refresh()
  if ($p.HasExited) { Log "app_exited_early=TRUE"; break }
  if ($p.MainWindowHandle -ne [IntPtr]::Zero) { break }
  Start-Sleep -Milliseconds 500
}
Log ("window_handle=" + $p.MainWindowHandle.ToInt64())
Log ("window_title=" + $p.MainWindowTitle)
Log ("elapsed_ms=" + $sw.ElapsedMilliseconds)

# --- main window screenshot ---
try {
  $rect = New-Object WSL.W32Lib+W32RECT
  $null = [WSL.W32]::GetWindowRect($p.MainWindowHandle, [ref]$rect)
  $w = $rect.Right - $rect.Left
  $h = $rect.Bottom - $rect.Top
  Log ("main_window_size=" + $w + "x" + $h)
  $hdcScreen = [WSL.W32]::GetWindowDC($p.MainWindowHandle)
  $hdcMem = [WSL.W32]::CreateCompatibleDC($hdcScreen)
  $hBmp = [WSL.W32]::CreateCompatibleBitmap($hdcScreen, $w, $h)
  $hbmpOld = [WSL.W32]::SelectObject($hdcMem, $hBmp)
  $ok = [WSL.W32]::PrintWindow($p.MainWindowHandle, $hdcMem, 2)
  Log ("printwindow_main_ok=" + $ok)
  if ($ok) {
    $bmp = [System.Drawing.Image]::FromHbitmap($hBmp)
    $bmp.Save($pngMain, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Log ("main_screenshot_saved=" + (Test-Path $pngMain))
  }
  $null = [WSL.W32]::SelectObject($hdcMem, $hbmpOld)
  $null = [WSL.W32]::DeleteObject($hBmp)
  $null = [WSL.W32]::DeleteDC($hdcMem)
  $null = [WSL.W32]::ReleaseDC($p.MainWindowHandle, $hdcScreen)
} catch {
  Log ("main_screenshot_err=" + $_)
}

# --- UIA control inventory (D3 evidence) ---
try {
  $ae = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
  Log ("uia_root_name=" + $ae.Current.Name)
  Log "=== CONTROL_INVENTORY ==="
  $condB = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
  $btns = $ae.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condB)
  $en = 0; $dis = @()
  foreach ($b in $btns) {
    if ($b.Current.IsEnabled) { $en++ } else { $dis += ($b.Current.Name + " [" + $b.Current.AutomationId + "]") }
  }
  Log ("buttons_total=" + $btns.Count + " enabled=" + $en + " disabled=" + $dis.Count)
  foreach ($d in $dis) { Log ("  DISABLED: " + $d) }
  $condCb = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ComboBox)
  $cbs = $ae.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condCb)
  Log ("combobox_total=" + $cbs.Count)
  $firstCb = $null
  foreach ($cb in $cbs) { if ($cb.Current.IsEnabled) { $firstCb = $cb; break } }
  if ($firstCb) {
    Log ("combobox_to_expand=[" + $firstCb.Current.Name + "] id=" + $firstCb.Current.AutomationId)
    try {
      $ecp = $firstCb.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
      $ecp.Expand()
      Log ("expand_invoked=True state=" + $ecp.Current.ExpandCollapseState)
      Start-Sleep -Seconds 1
    } catch {
      Log ("expand_err=" + $_.Exception.Message)
    }
  } else {
    Log "no_enabled_combobox"
  }
} catch {
  Log ("uia_enum_err=" + $_.Exception.Message)
}

# --- screen capture while dropdown open ---
try {
  Add-Type -AssemblyName System.Windows.Forms
  $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = New-Object System.Drawing.Bitmap($bounds.Width, $bounds.Height)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
  $bmp.Save($pngDrop, [System.Drawing.Imaging.ImageFormat]::Png)
  $g.Dispose(); $bmp.Dispose()
  Log ("screen_capture_saved=" + (Test-Path $pngDrop))
} catch {
  Log ("screen_capture_err=" + $_.Exception.Message)
}

# --- close app ---
try {
  $null = $p.CloseMainWindow()
  Start-Sleep -Seconds 2
  if (-not $p.HasExited) { $p.Kill() }
  Log ("app_closed=True exit_code=" + $p.ExitCode)
} catch {
  Log ("app_close_err=" + $_.Exception.Message)
}
Log "script_end"

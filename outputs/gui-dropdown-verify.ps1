# GUI dropdown verify v5 - foreground + popup window enumeration
$ErrorActionPreference = 'Continue'
$exe = "C:\Users\W E N\AppData\Local\Programs\WEN Sound Library\WENSoundLibrary.App.exe"
$rep = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\gui-dropdown-verify.txt"
$out = New-Object System.Collections.ArrayList
function Log($m) { $null = $out.Add($m); Set-Content -Path $rep -Value ($out -join "`n") -Encoding UTF8 }

Log "script_start"
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -AssemblyName System.Drawing
Log "assemblies_loaded"

$sig = @"
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
[System.Runtime.InteropServices.DllImport("user32.dll", CharSet=System.Runtime.InteropServices.CharSet.Unicode)] public static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder s, int n);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out W32RECT r);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern IntPtr GetWindowDC(IntPtr hWnd);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);
[System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hdc);
[System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int cx, int cy);
[System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
[System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr ho);
[System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);
public struct W32RECT { public int Left; public int Top; public int Right; public int Bottom; }
public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
"@
Add-Type -MemberDefinition $sig -Name W32Pop -Namespace WSL -PassThru | Out-Null
Log "pinvoke_loaded"

$appDir = Split-Path $exe
$p = Start-Process -FilePath $exe -WorkingDirectory $appDir -PassThru
Log ("launched pid=" + $p.Id)
$sw = [System.Diagnostics.Stopwatch]::StartNew()
while ($sw.Elapsed.TotalSeconds -lt 30) {
  $p.Refresh()
  if ($p.HasExited) { break }
  if ($p.MainWindowHandle -ne [IntPtr]::Zero) { break }
  Start-Sleep -Milliseconds 500
}
$mainHwnd = $p.MainWindowHandle
Log ("window_handle=" + $mainHwnd.ToInt64() + " title=" + $p.MainWindowTitle)
$null = [WSL.W32Pop]::ShowWindow($mainHwnd, 9)  # SW_RESTORE
$null = [WSL.W32Pop]::SetForegroundWindow($mainHwnd)
Start-Sleep -Seconds 2
Log "foreground_set"

# expand via UIA
$ae = [System.Windows.Automation.AutomationElement]::FromHandle($mainHwnd)
$condCb = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ComboBox)
$cbs = $ae.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condCb)
Log ("combobox_count=" + $cbs.Count)
$target = $null
foreach ($cb in $cbs) { if ($cb.Current.IsEnabled) { $target = $cb } }
if ($target) {
  try {
    $ecp = $target.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $ecp.Expand()
    Log ("expand_invoked state=" + $ecp.Current.ExpandCollapseState)
  } catch {
    Log ("expand_err=" + $_.Exception.Message)
  }
}
Start-Sleep -Seconds 2

# enumerate all top-level windows of this process
$popups = New-Object System.Collections.ArrayList
$proc = $p
$cbDelegate = [WSL.EnumWindowsProc]{
  param($hWnd, $lParam)
  $pid2 = 0
  $null = [WSL.W32Pop]::GetWindowThreadProcessId($hWnd, [ref]$pid2)
  if ($pid2 -eq $script:myPid) {
    if ([WSL.W32Pop]::IsWindowVisible($hWnd)) {
      $cls = New-Object System.Text.StringBuilder 256
      $null = [WSL.W32Pop]::GetClassName($hWnd, $cls, 256)
      $r = New-Object WSL.W32RECT
      $null = [WSL.W32Pop]::GetWindowRect($hWnd, [ref]$r)
      $w = $r.Right - $r.Left; $h = $r.Bottom - $r.Top
      $null = $script:popups.Add(("hwnd=" + $hWnd.ToInt64() + " class=" + $cls.ToString() + " size=" + $w + "x" + $h + " rect=(" + $r.Left + "," + $r.Top + ")"))
    }
  }
  return $true
}
$script:myPid = $p.Id
$script:popups = $popups
$null = [WSL.W32Pop]::EnumWindows($cbDelegate, [IntPtr]::Zero)
Log ("process_windows_count=" + $popups.Count)
foreach ($pw in $popups) { Log ("  " + $pw) }

# PrintWindow each non-main window
$idx = 0
foreach ($line in $popups) {
  if ($line -match "hwnd=(\d+)") {
    $hw = [IntPtr]([int64]$matches[1])
    if ($hw -ne $mainHwnd -and $hw.ToInt64() -ne $mainHwnd.ToInt64()) {
      try {
        $r = New-Object WSL.W32RECT
        $null = [WSL.W32Pop]::GetWindowRect($hw, [ref]$r)
        $w = $r.Right - $r.Left; $h = $r.Bottom - $r.Top
        if ($w -gt 5 -and $h -gt 5) {
          $hdcScreen = [WSL.W32Pop]::GetWindowDC($hw)
          $hdcMem = [WSL.W32Pop]::CreateCompatibleDC($hdcScreen)
          $hBmp = [WSL.W32Pop]::CreateCompatibleBitmap($hdcScreen, $w, $h)
          $hbmpOld = [WSL.W32Pop]::SelectObject($hdcMem, $hBmp)
          $ok = [WSL.W32Pop]::PrintWindow($hw, $hdcMem, 2)
          if ($ok) {
            $png = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\gui-popup-" + $idx + "-20261016.png"
            $bmp = [System.Drawing.Image]::FromHbitmap($hBmp)
            $bmp.Save($png, [System.Drawing.Imaging.ImageFormat]::Png)
            $bmp.Dispose()
            Log ("popup_screenshot_saved=" + $png + " from " + $line)
          } else {
            Log ("printwindow_failed for " + $line)
          }
          $null = [WSL.W32Pop]::SelectObject($hdcMem, $hbmpOld)
          $null = [WSL.W32Pop]::DeleteObject($hBmp)
          $null = [WSL.W32Pop]::DeleteDC($hdcMem)
          $null = [WSL.W32Pop]::ReleaseDC($hw, $hdcScreen)
          $idx++
        }
      } catch {
        Log ("popup_shot_err=" + $_.Exception.Message)
      }
    }
  }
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

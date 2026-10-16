# ComboBox 展开 v6：静态 Expand 方法 + 窗口最小化恢复
$log = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\combobox-expand-v6-20261016.txt"
$pngOpen = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\combobox-v6-open-20261016.png"
$exe = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\WEN-Sound-Library-1.0.2-win-x64\WENSoundLibrary.App.exe"
function Log($m) { Add-Content -Path $log -Value $m -Encoding UTF8 }
Remove-Item $log -ErrorAction SilentlyContinue
Log "script_start combobox-expand-v6"

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -AssemblyName System.Drawing

$src = @'
using System;
using System.Runtime.InteropServices;
public class W32V6 {
    [DllImport("user32.dll", SetLastError=true)]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_SHOWWINDOW = 0x0040;
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
    public static System.Drawing.Bitmap RegionCapture(int x, int y, int w, int h) {
        var bmp = new System.Drawing.Bitmap(w, h);
        using (var g = System.Drawing.Graphics.FromImage(bmp)) {
            g.CopyFromScreen(x, y, 0, 0, new System.Drawing.Size(w, h));
        }
        return bmp;
    }
    public static void Sample(String png, int ax, int ay, String tag) {
        try {
            var bmp = new System.Drawing.Bitmap(png);
            int w = bmp.Width; int h = bmp.Height;
            int x = ax < 0 ? w + ax : ax;
            int y = ay < 0 ? h + ay : ay;
            if (x < 0) x = 0; if (y < 0) y = 0;
            if (x >= w) x = w - 1; if (y >= h) y = h - 1;
            var px = bmp.GetPixel(x, y);
            Console.WriteLine("PIXEL " + tag + " abs=" + x + "," + y + " rgb=" + px.R + "," + px.G + "," + px.B);
            bmp.Dispose();
        } catch (Exception e) {
            Console.WriteLine("PIXEL " + tag + " err=" + e.Message);
        }
    }
}
'@
Add-Type -TypeDefinition $src -ReferencedAssemblies System.Drawing.dll -ErrorAction Stop
Log "assemblies_ready"

$appDir = Split-Path $exe
$p = Start-Process -FilePath $exe -WorkingDirectory $appDir -PassThru
Log "app_launched pid=$($p.Id)"
$sw = [System.Diagnostics.Stopwatch]::StartNew()
while ($sw.Elapsed.TotalSeconds -lt 40) {
    $p.Refresh()
    if ($p.HasExited) { break }
    if ($p.MainWindowHandle -ne [IntPtr]::Zero) { break }
    Start-Sleep -Milliseconds 500
}
$hwnd = $p.MainWindowHandle
if ($hwnd -eq [IntPtr]::Zero) { Log "FATAL no window"; exit 1 }
Start-Sleep -Seconds 10

# 窗口状态诊断与恢复
$iconic = [W32V6]::IsIconic($hwnd)
Log "is_iconic_before=$iconic"
$r0 = New-Object W32V6+RECT
$null = [W32V6]::GetWindowRect($hwnd, [ref]$r0)
Log "rect_before=$($r0.Left),$($r0.Top)"
if ($iconic) {
    $null = [W32V6]::ShowWindow($hwnd, 9)  # SW_RESTORE
    Start-Sleep -Seconds 1
    Log "restored_from_iconic"
}
$null = [W32V6]::SetWindowPos($hwnd, [IntPtr]::Zero, -690, 27, 0, 0, ([W32V6]::SWP_NOSIZE -bor [W32V6]::SWP_NOZORDER -bor [W32V6]::SWP_SHOWWINDOW))
Start-Sleep -Seconds 2
$iconic2 = [W32V6]::IsIconic($hwnd)
$r1 = New-Object W32V6+RECT
$null = [W32V6]::GetWindowRect($hwnd, [ref]$r1)
Log "is_iconic_after=$iconic2 rect_after=$($r1.Left),$($r1.Top)"

$ae = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
$cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ComboBox)
$cbs = $ae.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
if ($cbs.Count -lt 1) { Log "FATAL no combobox"; $p.Kill(); exit 1 }
$cbElem = $cbs[0]
$cbRect = $cbElem.Current.BoundingRectangle
Log "combobox_rect=$($cbRect.Left),$($cbRect.Top) $($cbRect.Width)x$($cbRect.Height)"

# 反射调用实例 Expand 方法（绕过 PowerShell 参数绑定怪癖）
try {
    $ecp = [System.Windows.Automation.ExpandCollapsePattern]::Pattern
    $pat = $cbElem.GetCurrentPattern($ecp)
    $mi = $pat.GetType().GetMethod("Expand")
    if ($mi -ne $null) {
        $mi.Invoke($pat, $null)
        Log "expand_reflect_called=True"
        Start-Sleep -Seconds 2
        $state = $pat.GetType().GetProperty("ExpandCollapseState").GetValue($pat, $null)
        Log "state_after=$state"
    } else {
        Log "reflect_no_expand_method"
    }
} catch {
    Log "expand_err=$($_.Exception.Message)"
}

$rx = [int]$cbRect.Left - 4
$ry = [int]$cbRect.Top - 6
$rw = [int]$cbRect.Width + 8
$rh = 320
try {
    $b = [W32V6]::RegionCapture($rx, $ry, $rw, $rh)
    $b.Save($pngOpen, [System.Drawing.Imaging.ImageFormat]::Png)
    $b.Dispose()
    Log "capture_saved=True region=$rx,$ry $rw x $rh"
    # ComboBox 本体（y=14）与弹出条目（y=40/64/88/112）
    [W32V6]::Sample($pngOpen, 40, 14, "combobox-body")
    [W32V6]::Sample($pngOpen, 40, 40, "popup-item1")
    [W32V6]::Sample($pngOpen, 40, 64, "popup-item2")
    [W32V6]::Sample($pngOpen, 40, 88, "popup-item3")
    [W32V6]::Sample($pngOpen, 40, 112, "popup-item4")
} catch {
    Log "capture_err=$($_.Exception.Message)"
}

try { $p.CloseMainWindow() | Out-Null } catch { }
Start-Sleep -Seconds 3
if (-not $p.HasExited) { $p.Kill() }
Log "app_closed exit=$($p.ExitCode)"
Log "script_end"

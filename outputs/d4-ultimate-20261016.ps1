# D4 终极验证：枚举应用进程所有窗口，定位并捕获弹出窗
$log = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\d4-ultimate-20261016.txt"
$pngPopup = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\d4-ultimate-popup-20261016.png"
$pngFull = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\d4-ultimate-full-20261016.png"
$exe = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\WEN-Sound-Library-1.0.2-win-x64\WENSoundLibrary.App.exe"
function Log($m) { Add-Content -Path $log -Value $m -Encoding UTF8 }
Remove-Item $log -ErrorAction SilentlyContinue
Log "script_start d4-ultimate"

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

$src = @'
using System;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public class W32U {
    public delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    public static extern int GetWindowText(IntPtr hWnd, StringBuilder s, int nMax);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    public static extern int GetClassName(IntPtr hWnd, StringBuilder s, int nMax);
    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll", SetLastError=true)]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")]
    public static extern bool SetCursorPos(int X, int Y);
    [DllImport("user32.dll")]
    public static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, int dwExtraInfo);
    public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    public const uint MOUSEEVENTF_LEFTUP = 0x0004;
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_SHOWWINDOW = 0x0040;
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
    public static List<IntPtr> WindowsOfProcess(uint pid) {
        var res = new List<IntPtr>();
        EnumWindows(delegate(IntPtr h, IntPtr l) {
            uint p;
            GetWindowThreadProcessId(h, out p);
            if (p == pid) { res.Add(h); }
            return true;
        }, IntPtr.Zero);
        return res;
    }
    public static String Describe(IntPtr h) {
        var t = new StringBuilder(256); GetWindowText(h, t, 256);
        var c = new StringBuilder(256); GetClassName(h, c, 256);
        RECT r; GetWindowRect(h, out r);
        return "hwnd=" + h.ToInt64() + " class=" + c.ToString() + " title='" + t.ToString() + "' rect=" + r.Left + "," + r.Top + " " + (r.Right - r.Left) + "x" + (r.Bottom - r.Top) + " visible=" + IsWindowVisible(h);
    }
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
            var px = bmp.GetPixel(ax, ay);
            Console.WriteLine("PIXEL " + tag + " abs=" + ax + "," + ay + " rgb=" + px.R + "," + px.G + "," + px.B);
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
$appPid = $p.Id
Log "app_launched pid=$appPid"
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
$iconic = [W32U]::IsIconic($hwnd)
if ($iconic) { $null = [W32U]::ShowWindow($hwnd, 9); Start-Sleep -Seconds 1 }
$null = [W32U]::SetWindowPos($hwnd, [IntPtr]::Zero, -690, 27, 0, 0, ([W32U]::SWP_NOSIZE -bor [W32U]::SWP_NOZORDER -bor [W32U]::SWP_SHOWWINDOW))
Start-Sleep -Seconds 2

$ae = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
$cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ComboBox)
$cbs = $ae.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
if ($cbs.Count -lt 1) { Log "FATAL no combobox"; $p.Kill(); exit 1 }
$cbElem = $cbs[0]
$cbRect = $cbElem.Current.BoundingRectangle
Log "combobox_rect=$($cbRect.Left),$($cbRect.Top) $($cbRect.Width)x$($cbRect.Height)"

# 枚举弹出前的窗口
$winsBefore = [W32U]::WindowsOfProcess($appPid)
Log "windows_before=$($winsBefore.Count)"
foreach ($w in $winsBefore) { Log "  before: $([W32U]::Describe($w))" }

# 真实鼠标点击切换按钮（已验证有效）
$screenX = [int]($cbRect.Right - 8)
$screenY = [int]($cbRect.Top + $cbRect.Height / 2)
Log "real_click=$screenX,$screenY"
$null = [W32U]::SetCursorPos($screenX, $screenY)
Start-Sleep -Milliseconds 300
[W32U]::mouse_event([W32U]::MOUSEEVENTF_LEFTDOWN, 0, 0, 0, 0)
Start-Sleep -Milliseconds 80
[W32U]::mouse_event([W32U]::MOUSEEVENTF_LEFTUP, 0, 0, 0, 0)
Start-Sleep -Seconds 2

# 验证状态
$ecp = [System.Windows.Automation.ExpandCollapsePattern]::Pattern
$pat = $cbElem.GetCurrentPattern($ecp)
Log "state_after_click=$($pat.Current.ExpandCollapseState)"

# 枚举弹出后的窗口（应多出弹出窗）
$winsAfter = [W32U]::WindowsOfProcess($appPid)
Log "windows_after=$($winsAfter.Count)"
foreach ($w in $winsAfter) { Log "  after: $([W32U]::Describe($w))" }

# 找弹出窗（不在 before 列表中的）
$newWins = @()
foreach ($w in $winsAfter) { if ($winsBefore -notcontains $w) { $newWins += $w } }
Log "new_windows=$($newWins.Count)"

# 捕获每个新窗口
$idx = 0
foreach ($w in $newWins) {
    $r = New-Object W32U+RECT
    $null = [W32U]::GetWindowRect($w, [ref]$r)
    $ww = $r.Right - $r.Left
    $wh = $r.Bottom - $r.Top
    Log "capturing_new_window idx=$idx rect=$($r.Left),$($r.Top) $ww x $wh"
    if ($ww -gt 0 -and $wh -gt 0) {
        try {
            $b = [W32U]::RegionCapture($r.Left, $r.Top, $ww, $wh)
            $fn = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\d4-ultimate-popup$idx-20261016.png"
            $b.Save($fn, [System.Drawing.Imaging.ImageFormat]::Png)
            $b.Dispose()
            Log "  saved=$fn"
        } catch {
            Log "  capture_err=$($_.Exception.Message)"
        }
    }
    $idx++
}

# 全屏捕获兜底
try {
    $b = New-Object System.Drawing.Bitmap([System.Windows.Forms.Screen]::PrimaryScreen.Bounds.Width, [System.Windows.Forms.Screen]::PrimaryScreen.Bounds.Height)
    $g = [System.Drawing.Graphics]::FromImage($b)
    $g.CopyFromScreen(0, 0, 0, 0, $b.Size)
    $b.Save($pngFull, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $b.Dispose()
    Log "full_capture_saved=True"
} catch {
    Log "full_capture_err=$($_.Exception.Message)"
}

try { $p.CloseMainWindow() | Out-Null } catch { }
Start-Sleep -Seconds 3
if (-not $p.HasExited) { $p.Kill() }
Log "app_closed exit=$($p.ExitCode)"
Log "script_end"

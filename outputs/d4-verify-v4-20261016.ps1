# D4 验证 v4：应用窗口移到左缘空闲带（x=-690），ComboBox+弹出落在 x 0-171 空闲区
$log = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\d4-verify-v4-20261016.txt"
$pngClosed = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\d4-v4-closed-20261016.png"
$pngOpen = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\d4-v4-open-20261016.png"
$exe = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\WEN-Sound-Library-1.0.2-win-x64\WENSoundLibrary.App.exe"
function Log($m) { Add-Content -Path $log -Value $m -Encoding UTF8 }
Remove-Item $log -ErrorAction SilentlyContinue
Log "script_start d4-verify-v4"

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -AssemblyName System.Drawing

$src = @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public class W32D4c {
    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll", SetLastError=true)]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")]
    public static extern bool SetCursorPos(int X, int Y);
    [DllImport("user32.dll")]
    public static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, int dwExtraInfo);
    [DllImport("user32.dll")]
    public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, int dwExtraInfo);
    [DllImport("user32.dll")]
    public static extern IntPtr WindowFromPoint(int xPoint, int yPoint);
    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    public static extern int GetClassName(IntPtr hWnd, StringBuilder s, int nMax);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    public static extern int GetWindowText(IntPtr hWnd, StringBuilder s, int nMax);
    public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    public const uint MOUSEEVENTF_LEFTUP = 0x0004;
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
    public static String PointInfo(int x, int y, uint expectPid) {
        IntPtr h = WindowFromPoint(x, y);
        if (h == IntPtr.Zero) return "none";
        uint pid;
        GetWindowThreadProcessId(h, out pid);
        var t = new StringBuilder(256); GetWindowText(h, t, 256);
        var c = new StringBuilder(256); GetClassName(h, c, 256);
        return "hwnd=" + h.ToInt64() + " pid=" + pid + " match=" + (pid == expectPid) + " class=" + c.ToString() + " title=" + t.ToString();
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
    if ($p.HasExited) { Log "app_exited_early=TRUE"; break }
    if ($p.MainWindowHandle -ne [IntPtr]::Zero) { break }
    Start-Sleep -Milliseconds 500
}
$hwnd = $p.MainWindowHandle
Log "app_hwnd=$($hwnd.ToInt64())"
if ($hwnd -eq [IntPtr]::Zero) { Log "FATAL no window"; exit 1 }
Start-Sleep -Seconds 10

# 移到左缘空闲带：窗口 x=-690，ComboBox（窗口相对 x~699）落在屏幕 x~9
$null = [W32D4c]::SetWindowPos($hwnd, [IntPtr]::Zero, -690, 27, 0, 0, ([W32D4c]::SWP_NOSIZE -bor [W32D4c]::SWP_NOZORDER -bor [W32D4c]::SWP_SHOWWINDOW))
Start-Sleep -Seconds 2

$cbRect = $null
try {
    $ae = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ComboBox)
    $cbs = $ae.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
    Log "combobox_count=$($cbs.Count)"
    if ($cbs.Count -ge 1) {
        $cbRect = $cbs[0].Current.BoundingRectangle
        Log "combobox_rect=$($cbRect.Left),$($cbRect.Top) $($cbRect.Width)x$($cbRect.Height)"
    }
} catch {
    Log "uia_err=$($_.Exception.Message)"
}
if ($cbRect -eq $null) { Log "FATAL no combobox rect"; $p.Kill(); exit 1 }

$clickX = [int]($cbRect.Right - 8)
$clickY = [int]($cbRect.Top + $cbRect.Height / 2)
$pointInfo = [W32D4c]::PointInfo($clickX, $clickY, $appPid)
Log "click_at=$clickX,$clickY point_info=$pointInfo"

$rx = [int]$cbRect.Left - 4
$ry = [int]$cbRect.Top - 6
$rw = [int]$cbRect.Width + 8
$rh = 320
try {
    $b1 = [W32D4c]::RegionCapture($rx, $ry, $rw, $rh)
    $b1.Save($pngClosed, [System.Drawing.Imaging.ImageFormat]::Png)
    $b1.Dispose()
    Log "closed_capture_saved=True region=$rx,$ry $rw x $rh"
    # ComboBox 本体背景采样（应为 PanelAlt 45,45,48）
    [W32D4c]::Sample($pngClosed, 40, 14, "combobox-bg")
} catch {
    Log "closed_capture_err=$($_.Exception.Message)"
}

$null = [W32D4c]::SetCursorPos($clickX, $clickY)
Start-Sleep -Milliseconds 300
[W32D4c]::mouse_event([W32D4c]::MOUSEEVENTF_LEFTDOWN, 0, 0, 0, 0)
Start-Sleep -Milliseconds 80
[W32D4c]::mouse_event([W32D4c]::MOUSEEVENTF_LEFTUP, 0, 0, 0, 0)
Start-Sleep -Seconds 2

try {
    $b2 = [W32D4c]::RegionCapture($rx, $ry, $rw, $rh)
    $b2.Save($pngOpen, [System.Drawing.Imaging.ImageFormat]::Png)
    $b2.Dispose()
    Log "open_capture_saved=True"
    # 弹出条目区采样（预期条目背景 PanelAlt 45,45,48；选中项 Accent 15,127,209）
    [W32D4c]::Sample($pngOpen, 40, 40, "popup-item1")
    [W32D4c]::Sample($pngOpen, 40, 64, "popup-item2")
    [W32D4c]::Sample($pngOpen, 40, 88, "popup-item3")
    [W32D4c]::Sample($pngOpen, 40, 112, "popup-item4")
} catch {
    Log "open_capture_err=$($_.Exception.Message)"
}

[W32D4c]::keybd_event(0x1B, 0, 0, 0)
[W32D4c]::keybd_event(0x1B, 0, 2, 0)
Start-Sleep -Milliseconds 500
try { $p.CloseMainWindow() | Out-Null } catch { }
Start-Sleep -Seconds 3
if (-not $p.HasExited) { $p.Kill() }
Log "app_closed exit=$($p.ExitCode)"
Log "script_end"

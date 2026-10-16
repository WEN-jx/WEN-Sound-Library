# D4 验证 v5：UIA SetFocus + Alt+Down 展开下拉；光标移开采样本体；全屏捕获兜底
$log = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\d4-verify-v5-20261016.txt"
$pngClosed = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\d4-v5-closed-20261016.png"
$pngOpen = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\d4-v5-open-20261016.png"
$pngFull = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\d4-v5-full-20261016.png"
$exe = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\WEN-Sound-Library-1.0.2-win-x64\WENSoundLibrary.App.exe"
function Log($m) { Add-Content -Path $log -Value $m -Encoding UTF8 }
Remove-Item $log -ErrorAction SilentlyContinue
Log "script_start d4-verify-v5"

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -AssemblyName System.Drawing

$src = @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public class W32D5 {
    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll", SetLastError=true)]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")]
    public static extern bool SetCursorPos(int X, int Y);
    [DllImport("user32.dll")]
    public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, int dwExtraInfo);
    [DllImport("user32.dll")]
    public static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X; public int Y; }
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
    public const byte VK_MENU = 0x12;
    public const byte VK_DOWN = 0x28;
    public const byte VK_ESCAPE = 0x1B;
    public const uint KEYEVENTF_KEYUP = 0x0002;
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_SHOWWINDOW = 0x0040;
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
    public static void AltDown() {
        keybd_event(VK_MENU, 0, 0, 0);
        keybd_event(VK_DOWN, 0, 0, 0);
        keybd_event(VK_DOWN, 0, KEYEVENTF_KEYUP, 0);
        keybd_event(VK_MENU, 0, KEYEVENTF_KEYUP, 0);
    }
    public static void Esc() {
        keybd_event(VK_ESCAPE, 0, 0, 0);
        keybd_event(VK_ESCAPE, 0, KEYEVENTF_KEYUP, 0);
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

$null = [W32D5]::SetWindowPos($hwnd, [IntPtr]::Zero, -690, 27, 0, 0, ([W32D5]::SWP_NOSIZE -bor [W32D5]::SWP_NOZORDER -bor [W32D5]::SWP_SHOWWINDOW))
Start-Sleep -Seconds 2

# UIA 定位 ComboBox
$cbElem = $null
$cbRect = $null
try {
    $ae = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ComboBox)
    $cbs = $ae.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
    Log "combobox_count=$($cbs.Count)"
    if ($cbs.Count -ge 1) {
        $cbElem = $cbs[0]
        $cbRect = $cbElem.Current.BoundingRectangle
        Log "combobox_rect=$($cbRect.Left),$($cbRect.Top) $($cbRect.Width)x$($cbRect.Height) enabled=$($cbElem.Current.IsEnabled)"
    }
} catch {
    Log "uia_err=$($_.Exception.Message)"
}
if ($cbRect -eq $null) { Log "FATAL no combobox rect"; $p.Kill(); exit 1 }

# 光标移开，避免悬停态污染采样
$null = [W32D5]::SetCursorPos(2400, 200)
Start-Sleep -Milliseconds 500

$rx = [int]$cbRect.Left - 4
$ry = [int]$cbRect.Top - 6
$rw = [int]$cbRect.Width + 8
$rh = 320
try {
    $b1 = [W32D5]::RegionCapture($rx, $ry, $rw, $rh)
    $b1.Save($pngClosed, [System.Drawing.Imaging.ImageFormat]::Png)
    $b1.Dispose()
    Log "closed_capture_saved=True region=$rx,$ry $rw x $rh"
    [W32D5]::Sample($pngClosed, 40, 14, "combobox-bg-nohover")
} catch {
    Log "closed_capture_err=$($_.Exception.Message)"
}

# UIA SetFocus + Alt+Down 展开
try {
    $cbElem.SetFocus()
    Log "setfocus_ok=True"
} catch {
    Log "setfocus_err=$($_.Exception.Message)"
}
Start-Sleep -Milliseconds 500
[W32D5]::AltDown()
Start-Sleep -Seconds 2

# 全屏捕获（兜底：无论弹出窗在哪都能看到）
try {
    $sw2 = [System.Windows.Forms.Screen]::PrimaryScreen
    $bf = New-Object System.Drawing.Bitmap($sw2.Bounds.Width, $sw2.Bounds.Height)
    $gf = [System.Drawing.Graphics]::FromImage($bf)
    $gf.CopyFromScreen(0, 0, 0, 0, $bf.Size)
    $bf.Save($pngFull, [System.Drawing.Imaging.ImageFormat]::Png)
    $gf.Dispose(); $bf.Dispose()
    Log "full_capture_saved=True"
} catch {
    Log "full_capture_err=$($_.Exception.Message)"
}

try {
    $b2 = [W32D5]::RegionCapture($rx, $ry, $rw, $rh)
    $b2.Save($pngOpen, [System.Drawing.Imaging.ImageFormat]::Png)
    $b2.Dispose()
    Log "open_capture_saved=True"
    [W32D5]::Sample($pngOpen, 40, 40, "popup-item1")
    [W32D5]::Sample($pngOpen, 40, 64, "popup-item2")
    [W32D5]::Sample($pngOpen, 40, 88, "popup-item3")
    [W32D5]::Sample($pngOpen, 40, 112, "popup-item4")
} catch {
    Log "open_capture_err=$($_.Exception.Message)"
}

[W32D5]::Esc()
Start-Sleep -Milliseconds 500
try { $p.CloseMainWindow() | Out-Null } catch { }
Start-Sleep -Seconds 3
if (-not $p.HasExited) { $p.Kill() }
Log "app_closed exit=$($p.ExitCode)"
Log "script_end"

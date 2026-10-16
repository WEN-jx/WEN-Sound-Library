# D4 修复验证：展开排序 ComboBox，捕获下拉弹出（1.0.2 修复版）
$log = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\d4-dropdown-verify-20261016.txt"
$pngClosed = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\d4-combobox-closed-20261016.png"
$pngOpen = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\d4-combobox-open-20261016.png"
$exe = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\WEN-Sound-Library-1.0.2-win-x64\WENSoundLibrary.App.exe"
function Log($m) { Add-Content -Path $log -Value $m -Encoding UTF8 }
Remove-Item $log -ErrorAction SilentlyContinue
Log "script_start d4-verify"

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -AssemblyName System.Drawing

$src = @'
using System;
using System.Runtime.InteropServices;
public class W32D4 {
    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")]
    public static extern bool SetCursorPos(int X, int Y);
    [DllImport("user32.dll")]
    public static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, int dwExtraInfo);
    [DllImport("user32.dll")]
    public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, int dwExtraInfo);
    public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    public const uint MOUSEEVENTF_LEFTUP = 0x0004;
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
    if ($p.HasExited) { Log "app_exited_early=TRUE"; break }
    if ($p.MainWindowHandle -ne [IntPtr]::Zero) { break }
    Start-Sleep -Milliseconds 500
}
$hwnd = $p.MainWindowHandle
Log "app_hwnd=$($hwnd.ToInt64())"
if ($hwnd -eq [IntPtr]::Zero) { Log "FATAL no window"; exit 1 }
Start-Sleep -Seconds 15

# UIA 定位 ComboBox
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

# 捕获关闭态区域（ComboBox 周围，向下扩展 340px）
$rx = [int]$cbRect.Left - 12
$ry = [int]$cbRect.Top - 8
$rw = [int]$cbRect.Width + 24
$rh = 348
try {
    $b1 = [W32D4]::RegionCapture($rx, $ry, $rw, $rh)
    $b1.Save($pngClosed, [System.Drawing.Imaging.ImageFormat]::Png)
    $b1.Dispose()
    Log "closed_capture_saved=True region=$rx,$ry $rw x $rh"
} catch {
    Log "closed_capture_err=$($_.Exception.Message)"
}

# 点击 ComboBox 切换按钮（右缘内侧 8px，垂直中心）
$clickX = [int]($cbRect.Right - 8)
$clickY = [int]($cbRect.Top + $cbRect.Height / 2)
Log "click_at=$clickX,$clickY"
$null = [W32D4]::SetCursorPos($clickX, $clickY)
Start-Sleep -Milliseconds 300
[W32D4]::mouse_event([W32D4]::MOUSEEVENTF_LEFTDOWN, 0, 0, 0, 0)
Start-Sleep -Milliseconds 80
[W32D4]::mouse_event([W32D4]::MOUSEEVENTF_LEFTUP, 0, 0, 0, 0)
Start-Sleep -Seconds 2

# 捕获展开态
try {
    $b2 = [W32D4]::RegionCapture($rx, $ry, $rw, $rh)
    $b2.Save($pngOpen, [System.Drawing.Imaging.ImageFormat]::Png)
    $b2.Dispose()
    Log "open_capture_saved=True"
    # 采样：弹出区第 2 个条目高度处（条目背景应为 PanelAlt #2D2D30=45,45,48）
    # 相对坐标：条目从 ComboBox 底部开始，每条约 24px
    [W32D4]::Sample($pngOpen, 30, 46, "item2-area")
    [W32D4]::Sample($pngOpen, 90, 46, "item2-text-area")
    [W32D4]::Sample($pngOpen, 30, 70, "item3-area")
} catch {
    Log "open_capture_err=$($_.Exception.Message)"
}

# 按 Esc 收起，关闭应用
[W32D4]::keybd_event(0x1B, 0, 0, 0)      # VK_ESCAPE down
[W32D4]::keybd_event(0x1B, 0, 2, 0)      # VK_ESCAPE up
Start-Sleep -Milliseconds 500
try { $p.CloseMainWindow() | Out-Null } catch { }
Start-Sleep -Seconds 3
if (-not $p.HasExited) { $p.Kill() }
Log "app_closed exit=$($p.ExitCode)"
Log "script_end"

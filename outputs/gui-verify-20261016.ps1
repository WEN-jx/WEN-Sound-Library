# GUI 启动复验（2026-10-16，01:51 ProgressBar OneWay 修复后首次实跑）
# 证据：主窗口句柄/标题 + 离屏窗口截图（PrintWindow，无需窗口在前台）
$exe = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\WEN-Sound-Library-v1-win-x64\WENSoundLibrary.App.exe"
$png = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\gui-mainwindow-20261016.png"
$rep = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\gui-verify-20261016.txt"
$out = @()
$appDir = Split-Path $exe

$p = Start-Process -FilePath $exe -WorkingDirectory $appDir -PassThru
$hwnd = [IntPtr]::Zero
for ($i = 0; $i -lt 60; $i++) {
    Start-Sleep -Milliseconds 500
    $p.Refresh()
    if ($p.HasExited) { break }
    if ($p.MainWindowHandle -ne [IntPtr]::Zero) { $hwnd = $p.MainWindowHandle; break }
}

$out += "launch_exe=" + $exe
$out += "process_exited=" + $p.HasExited
if (-not $p.HasExited) {
    $out += "main_window_handle=" + $p.MainWindowHandle
    $out += "main_window_title=" + $p.MainWindowTitle
    Start-Sleep -Seconds 2   # 让 WPF 完成渲染
    $p.Refresh()
    $out += "window_title_after_render=" + $p.MainWindowTitle

    $sig = @"
[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);
[DllImport("user32.dll")] public static extern IntPtr GetWindowDC(IntPtr hWnd);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
[DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
[DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hdc);
[DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int nWidth, int nHeight);
[DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hdc, IntPtr hObject);
[DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr hObject);
[DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);
[StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
"@
    try {
        $null = Add-Type -MemberDefinition $sig -Name Win32GUI -Namespace WSL -ReferencedAssemblies System.Drawing
        $rect = New-Object WSL.Win32GUI+RECT
        [void][WSL.Win32GUI]::GetWindowRect($hwnd, [ref]$rect)
        $w = $rect.Right - $rect.Left
        $h = $rect.Bottom - $rect.Top
        $out += "window_rect=${w}x${h}"

        $hdcScreen = [WSL.Win32GUI]::GetWindowDC($hwnd)
        $hdc = [WSL.Win32GUI]::CreateCompatibleDC($hdcScreen)
        $hbmp = [WSL.Win32GUI]::CreateCompatibleBitmap($hdcScreen, $w, $h)
        $old = [WSL.Win32GUI]::SelectObject($hdc, $hbmp)
        $ok = [WSL.Win32GUI]::PrintWindow($hwnd, $hdc, 2)   # 2 = PW_RENDERFULLCONTENT
        $out += "printwindow_ok=" + $ok
        if ($ok) {
            $bmp = [System.Drawing.Bitmap]::FromHbitmap($hbmp)
            $bmp.Save($png, [System.Drawing.Imaging.ImageFormat]::Png)
            $bmp.Dispose()
            $out += "png_saved=" + (Test-Path $png)
        }
        [void][WSL.Win32GUI]::SelectObject($hdc, $old)
        [void][WSL.Win32GUI]::DeleteObject($hbmp)
        [void][WSL.Win32GUI]::DeleteDC($hdc)
        [void][WSL.Win32GUI]::ReleaseDC($hwnd, $hdcScreen)
    } catch {
        $out += "SCREENSHOT_FAILED: " + $_.Exception.Message
    }

    # 关闭应用
    $null = $p.CloseMainWindow()
    Start-Sleep -Seconds 3
    if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force }
    $out += "app_closed_after_test=" + $p.HasExited
}

Set-Content -Path $rep -Value ($out -join "`n") -Encoding UTF8

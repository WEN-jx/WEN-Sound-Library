# 探针 v2：Window 级 Dark.xaml 资源 + ComboBox/TextBox/Button 对照
# 目的：判定 ComboBox 白色本体是样式无效（Aero2 模板怪癖）还是应用特有
$log = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\wpf-probe2-20261016.txt"
$png = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\wpf-probe2-20261016.png"
function Log($m) { Add-Content -Path $log -Value $m -Encoding UTF8 }
Remove-Item $log -ErrorAction SilentlyContinue
Log "script_start wpf-probe2"

try {
    Add-Type -AssemblyName PresentationFramework -ErrorAction Stop
    Add-Type -AssemblyName PresentationCore -ErrorAction Stop
    Add-Type -AssemblyName WindowsBase -ErrorAction Stop
    Log "wpf_assemblies=True"
} catch {
    Log "wpf_assemblies=False err=$($_.Exception.Message)"
    exit 1
}

$darkPath = "E:\WorkBuddy Ai\2026-10-13-14-53-41\src\WENSoundLibrary.App\Themes\Dark.xaml"
$xaml = @"
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="Probe2" Width="520" Height="260" Background="#FF1E1E1E"
        WindowStartupLocation="Manual" Left="50" Top="880">
    <Window.Resources>
        <ResourceDictionary>
            <ResourceDictionary.MergedDictionaries>
                <ResourceDictionary Source="$darkPath" />
            </ResourceDictionary.MergedDictionaries>
        </ResourceDictionary>
    </Window.Resources>
    <StackPanel Margin="12">
        <TextBox Text="textbox-probe" Margin="0,0,0,8" />
        <Button Content="button-probe" Width="140" HorizontalAlignment="Left" Margin="0,0,0,8" />
        <ComboBox Width="220" HorizontalAlignment="Left" SelectedIndex="0" Margin="0,0,0,8">
            <ComboBoxItem>显示名 A-Z</ComboBoxItem>
            <ComboBoxItem>时长</ComboBoxItem>
            <ComboBoxItem>格式</ComboBoxItem>
        </ComboBox>
        <CheckBox Content="checkbox-probe" />
    </StackPanel>
</Window>
"@

try {
    $win = [System.Windows.Markup.XamlReader]::Parse($xaml)
    Log "xaml_parsed=True"
} catch {
    Log "xaml_parsed=False err=$($_.Exception.Message)"
    exit 1
}

$src = @'
using System;
using System.Runtime.InteropServices;
public class W32P2 {
    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
    public static System.Drawing.Bitmap ScreenCapture(IntPtr h) {
        RECT r;
        GetWindowRect(h, out r);
        int w = r.Right - r.Left;
        int hh = r.Bottom - r.Top;
        var bmp = new System.Drawing.Bitmap(w, hh);
        using (var g = System.Drawing.Graphics.FromImage(bmp)) {
            g.CopyFromScreen(r.Left, r.Top, 0, 0, new System.Drawing.Size(w, hh));
        }
        return bmp;
    }
    public static void Sample(String png, int ax, int ay, String tag) {
        try {
            var bmp = new System.Drawing.Bitmap(png);
            int x = ax; int y = ay;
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
Log "pinvoke=True"

$win.Show()
Start-Sleep -Seconds 6
$helper = New-Object System.Windows.Interop.WindowInteropHelper($win)
$hwnd = $helper.Handle
Log "hwnd=$($hwnd.ToInt64())"
$rect = New-Object W32P2+RECT
$null = [W32P2]::GetWindowRect($hwnd, [ref]$rect)
Log "rect=$($rect.Left),$($rect.Top) $($rect.Right - $rect.Left)x$($rect.Bottom - $rect.Top)"

try {
    $bmp = [W32P2]::ScreenCapture($hwnd)
    $bmp.Save($png, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Log "capture_saved=True"
    # 布局：TextBox(y~62-84) Button(y~92-114) ComboBox(y~122-144) CheckBox(y~152-172)
    # 窗口(50,880)：TextBox中心(160,73) Button中心(160,103) ComboBox中心(160,133) CheckBox(120,162)
    [W32P2]::Sample($png, 110, 73, "probe-textbox")
    [W32P2]::Sample($png, 110, 103, "probe-button")
    [W32P2]::Sample($png, 110, 133, "probe-combobox")
    [W32P2]::Sample($png, 250, 133, "probe-combobox-right")
    [W32P2]::Sample($png, 100, 162, "probe-checkbox-bg")
} catch {
    Log "capture_err=$($_.Exception.Message)"
}

$win.Close()
Start-Sleep -Seconds 1
Log "script_end"

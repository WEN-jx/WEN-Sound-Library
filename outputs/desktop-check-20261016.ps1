# 快速桌面状态检查
$png = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\desktop-check-20261016.png"
$log = "E:\WorkBuddy Ai\2026-10-13-14-53-41\outputs\desktop-check-20261016.txt"
function Log($m) { Add-Content -Path $log -Value $m -Encoding UTF8 }
Remove-Item $log -ErrorAction SilentlyContinue
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
$b = New-Object System.Drawing.Bitmap([System.Windows.Forms.Screen]::PrimaryScreen.Bounds.Width, [System.Windows.Forms.Screen]::PrimaryScreen.Bounds.Height)
$g = [System.Drawing.Graphics]::FromImage($b)
$g.CopyFromScreen(0, 0, 0, 0, $b.Size)
$b.Save($png, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $b.Dispose()
Log "captured at $(Get-Date -Format 'HH:mm:ss')"
# 检查游戏进程
$procs = Get-Process | Where-Object { $_.MainWindowTitle -ne "" } | Select-Object Id, ProcessName, MainWindowTitle
foreach ($pr in $procs) { Log "proc pid=$($pr.Id) name=$($pr.ProcessName) title='$($pr.MainWindowTitle)'" }
Log "script_end"

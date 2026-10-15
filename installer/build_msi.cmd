@echo off
rem 从源码可复现构建 WEN Sound Library per-user MSI（WiX v7）。
rem 用法： installer\build_msi.cmd [version]      （默认 1.0.0）
rem 详见 installer\build_msi.sh 中的链路说明（publish -> generate Product.wxs -> wix build）。
setlocal
set SCRIPT_DIR=%~dp0
cd /d "%SCRIPT_DIR%.."
set VERSION=%~1
if "%VERSION%"=="" set VERSION=1.0.0

echo ==^> [1/3] dotnet publish (Release, win-x64, self-contained) -^> publish-sc\
dotnet publish src\WENSoundLibrary.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:DebugType=none -p:DebugSymbols=false -o publish-sc
if errorlevel 1 exit /b 1

echo ==^> [2/3] generate installer\Product.wxs (version %VERSION%)
python installer\tools\generate_product_wxs.py --version %VERSION%
if errorlevel 1 exit /b 1

echo ==^> [3/3] wix build -^> installer\WEN-Sound-Library-%VERSION%.msi
cd /d "%SCRIPT_DIR%"
wix build Product.wxs -arch x64 -o "WEN-Sound-Library-%VERSION%.msi"
if errorlevel 1 exit /b 1

if not exist "WEN-Sound-Library-%VERSION%.msi" (
  rem WiX v7 可能写出 8.3 短名；改回规范文件名。
  rem 注意：只匹配 8.3 短名（WEN-SO~N.MSI），绝不匹配规范名
  rem "WEN-Sound-Library-x.y.z.msi"（它也以 WEN-SOU 开头——曾因此把旧包误改名）。
  for %%F in (WEN-SO~*.MSI) do move "%%F" "WEN-Sound-Library-%VERSION%.msi"
)
if not exist "WEN-Sound-Library-%VERSION%.msi" (
  echo ERROR: MSI not produced >&2
  exit /b 1
)

echo OK: %SCRIPT_DIR%WEN-Sound-Library-%VERSION%.msi
exit /b 0

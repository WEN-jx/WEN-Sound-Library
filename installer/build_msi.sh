#!/usr/bin/env bash
# 从源码可复现构建 WEN Sound Library per-user MSI（WiX v7）。
#
# 用法： installer/build_msi.sh [version]      （默认 1.0.0）
#
# 链路：
#   1. dotnet publish（win-x64 自包含，内含 .NET 10 Windows Desktop 运行时）
#      → publish-sc/（安装包文件来源，~160MB，已 gitignore）
#   2. python installer/tools/generate_product_wxs.py --version <version>
#      → installer/Product.wxs（确定性输出：组件 GUID=UUID5、文件排序稳定）
#   3. wix build Product.wxs -arch x64
#      → installer/WEN-Sound-Library-<version>.msi
#      （WiX 会把输出写成 8.3 短名，构建后改回规范文件名，MSI 内容不受影响）
#
# 前置：.NET SDK 10.x、WiX CLI v7（wix --version）、Python 3.10+。
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
VERSION="${1:-1.0.0}"
MSI="${SCRIPT_DIR}/WEN-Sound-Library-${VERSION}.msi"

cd "${REPO_ROOT}"

echo "==> [1/3] dotnet publish (Release, win-x64, self-contained) -> publish-sc/"
# -p:Version 把发布版本号传给构建（Directory.Build.props 中 AssemblyVersion/FileVersion
# 由 $(Version) 派生），保证 MSI 内嵌程序集版本与 MSI ProductVersion 一致
# （D6 修复：此前 AssemblyVersion 硬编码 1.0.0.0，1.0.1/1.0.2 包内程序集仍显示 1.0.0）。
dotnet publish src/WENSoundLibrary.App \
  -c Release \
  -r win-x64 \
  --self-contained true \
  -p:PublishSingleFile=false \
  -p:DebugType=none \
  -p:DebugSymbols=false \
  -p:Version="${VERSION}" \
  -o publish-sc

echo "==> [2/3] generate installer/Product.wxs (version ${VERSION})"
python installer/tools/generate_product_wxs.py --version "${VERSION}"

echo "==> [3/3] wix build -> ${MSI}"
cd "${SCRIPT_DIR}"
wix build Product.wxs -arch x64 -o "WEN-Sound-Library-${VERSION}.msi"

# WiX v7 在某些环境下写出 8.3 短名（如 WEN-SOU~1.MSI）；改回规范文件名。
# 注意：匹配模式必须只认 8.3 短名（~数字.MSI），绝不匹配规范名
# "WEN-Sound-Library-x.y.z.msi"（它也以 WEN-SOU 开头——曾因此把旧包误改名）。
if [[ ! -f "${MSI}" ]]; then
  SHORT_NAME="$(ls -1 | grep -iE '^WEN-S[O0]~[0-9]+\.MSI$' | head -n1 || true)"
  [[ -n "${SHORT_NAME}" ]] && mv "${SHORT_NAME}" "${MSI}"
fi
[[ -f "${MSI}" ]] || { echo "ERROR: MSI not produced" >&2; exit 1; }

echo "OK: ${MSI} ($(du -h "${MSI}" | cut -f1))"
echo "提示：MSI 为开发产物未入库；安装/卸载/升级演练见 docs/stage-reports/Stage8_Installer_Report.md。"

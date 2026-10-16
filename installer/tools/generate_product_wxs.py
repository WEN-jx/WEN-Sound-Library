#!/usr/bin/env python3
r"""生成 installer/Product.wxs —— WEN Sound Library per-user MSI（WiX v7）。

设计要点：
- 每个安装目录一个 Component（Bitness=always64），KeyPath 为该组件的 HKCU 注册表值
  → 满足 ICE38/ICE57（per-user 目录中的组件必须用 HKCU 注册表作为 KeyPath）。
- 每个 Component 带 RemoveFile(*.*)+RemoveFolder(uninstall) → 卸载时完整清理安装树，
  满足 ICE64（用户配置文件中目录的清理登记）。
- 组件 GUID 用 Guid="*"（按组件 ID 派生，跨构建稳定，保证可靠升级）。
- 文件清单从 publish-sc 目录发现，按目录分组；输出确定性排序，重复构建 diff 稳定。
- Scope=perUser 只设 InstallPrivileges（允许非提权安装），提权令牌下 MSI 仍会按
  per-machine 安装；per-user 强制手段是 Property 表 ALLUSERS=2 + MSIINSTALLPERUSER=1
  （MS 官方 Single Package Authoring 方案，非空值，WiX v7 原生可写）。
- 开始菜单快捷方式挂标准目录 ProgramMenuFolder（=%APPDATA%\...\Start Menu\Programs），
  不用 AppDataFolder 手工拼接（早期版本因此把快捷方式建到了不在开始菜单路径上的目录）。
- 用户数据目录 %LOCALAPPDATA%\WEN Sound Library 与安装目录完全隔离，
  安装/升级/卸载均不触碰（本文件中没有任何指向该目录的资源）。

用法： python installer/tools/generate_product_wxs.py --version 1.0.0
      （在仓库根目录或任意目录运行均可；路径相对脚本位置解析）
"""
from __future__ import annotations

import argparse
import re
import sys
import uuid
from pathlib import Path

SCRIPT_DIR = Path(__file__).resolve().parent
INSTALLER_DIR = SCRIPT_DIR.parent
REPO_ROOT = INSTALLER_DIR.parent
PUBLISH_DIR = REPO_ROOT / "publish-sc"
OUTPUT_WXS = INSTALLER_DIR / "Product.wxs"

UPGRADE_CODE = "80e407c2-d0af-48ae-b0e7-d38e69b819af"
COMPONENT_KEY_BASE = r"Software\WEN\Sound Library\Components"


def sanitize_id(text: str) -> str:
    """把相对路径片段变成合法 XML ID 片段（字母数字下划线，不以数字开头）。"""
    cleaned = re.sub(r"[^A-Za-z0-9]+", "_", text).strip("_")
    if not cleaned:
        cleaned = "X"
    if cleaned[0].isdigit():
        cleaned = "N" + cleaned
    return cleaned


def stable_guid(kind: str, key: str) -> str:
    """确定性 GUID（UUID5），保证跨构建稳定 —— 覆盖升级要求组件 GUID 不变。"""
    return str(uuid.uuid5(uuid.NAMESPACE_URL, f"https://wen.soundlibrary/msi/{kind}/{key}"))


def xml_escape(text: str) -> str:
    return text.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;").replace('"', "&quot;")


def discover(publish_dir: Path) -> dict[str, list[str]]:
    """扫描 publish-sc，返回 {相对目录: [相对文件...]}，均用反斜杠、排序确定。"""
    groups: dict[str, list[str]] = {}
    for path in sorted(publish_dir.rglob("*")):
        if not path.is_file():
            continue
        rel = path.relative_to(publish_dir).as_posix()
        rel_win = rel.replace("/", "\\")
        dir_rel = rel.rsplit("/", 1)[0] if "/" in rel else ""
        dir_rel = dir_rel.replace("/", "\\")
        groups.setdefault(dir_rel, []).append(rel_win)
    return {k: sorted(v) for k, v in sorted(groups.items())}


def render_directory_tree(dirs: list[str]) -> tuple[str, dict[str, str]]:
    """渲染嵌套 <Directory> 树，返回 (xml, {dir_rel: dir_id})。根目录 Id=INSTALLFOLDER。

    dirs 是“有文件的目录”集合；中间祖先目录（自身无文件）也必须出现在树中。
    """
    # 展开所有祖先目录（含空根）。
    all_dirs: set[str] = {""}
    for d in dirs:
        cur = d
        while cur:
            all_dirs.add(cur)
            cur = cur.rsplit("\\", 1)[0] if "\\" in cur else ""
    ids = {d: ("INSTALLFOLDER" if d == "" else "Dir_" + sanitize_id(d)) for d in all_dirs}
    tree: dict[str, list[str]] = {}
    for d in sorted(all_dirs):
        if d == "":
            continue
        parent = d.rsplit("\\", 1)[0] if "\\" in d else ""
        tree.setdefault(parent, []).append(d)

    def render(rel: str, indent: int) -> list[str]:
        pad = " " * indent
        name = rel.rsplit("\\", 1)[-1]
        out = [f'{pad}<Directory Id="{ids[rel]}" Name="{xml_escape(name)}">']
        for child in tree.get(rel, []):
            out.extend(render(child, indent + 2))
        out.append(f"{pad}</Directory>")
        return out

    lines = [
        '    <StandardDirectory Id="LocalAppDataFolder">',
        '      <Directory Id="ProgramsDir" Name="Programs">',
        '        <Directory Id="INSTALLFOLDER" Name="WEN Sound Library">',
    ]
    for child in tree.get("", []):
        lines.extend(render(child, 10))
    lines.append("        </Directory>")
    lines.append("      </Directory>")
    lines.append("    </StandardDirectory>")
    return "\n".join(lines), ids


def render_components(groups: dict[str, list[str]], dir_ids: dict[str, str]) -> str:
    out: list[str] = []
    for idx, (dir_rel, files) in enumerate(groups.items(), start=1):
        dir_id = dir_ids[dir_rel]
        comp_id = "Comp_" + sanitize_id(dir_rel if dir_rel else "Root")
        key_name = f"c{idx:03d}_{sanitize_id(dir_rel) if dir_rel else 'Root'}"
        out.append(f'    <ComponentGroup Id="AppFiles_{sanitize_id(dir_rel) if dir_rel else "Root"}" Directory="{dir_id}">')
        out.append(f'      <Component Id="{comp_id}" Bitness="always64" Guid="{stable_guid("comp", comp_id)}">')
        for fidx, rel_file in enumerate(files, start=1):
            out.append(f'        <File Id="F{idx:03d}_{fidx:04d}" Source="..\\publish-sc\\{rel_file}" />')
        out.append(
            f'        <RegistryValue Root="HKCU" Key="{COMPONENT_KEY_BASE}" Name="{key_name}" '
            f'Type="integer" Value="1" KeyPath="yes" />'
        )
        out.append(f'        <RemoveFile Id="RF_{sanitize_id(dir_rel) if dir_rel else "Root"}" Name="*.*" On="uninstall" />')
        out.append(
            f'        <RemoveFolder Id="RD_{sanitize_id(dir_rel) if dir_rel else "Root"}" On="uninstall" />'
        )
        out.append("      </Component>")
        out.append("    </ComponentGroup>")
    # 无文件的中间目录（如 Data）：注册表占位组件 + RemoveFile/RemoveFolder，满足 ICE64。
    for dir_rel in sorted(d for d in dir_ids if d and d not in groups):
        sid = sanitize_id(dir_rel)
        out.append(f'    <ComponentGroup Id="AppFiles_{sid}" Directory="{dir_ids[dir_rel]}">')
        out.append(f'      <Component Id="Comp_{sid}" Bitness="always64" Guid="{stable_guid("comp", "Comp_" + sid)}">')
        out.append(
            f'        <RegistryValue Root="HKCU" Key="{COMPONENT_KEY_BASE}" Name="dir_{sid}" '
            f'Type="integer" Value="1" KeyPath="yes" />'
        )
        out.append(f'        <RemoveFile Id="RF_{sid}" Name="*.*" On="uninstall" />')
        out.append(f'        <RemoveFolder Id="RD_{sid}" On="uninstall" />')
        out.append("      </Component>")
        out.append("    </ComponentGroup>")
    return "\n".join(out)


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--version", default="1.0.0")
    args = parser.parse_args()

    if not PUBLISH_DIR.is_dir():
        print(f"ERROR: publish dir not found: {PUBLISH_DIR}", file=sys.stderr)
        return 2

    groups = discover(PUBLISH_DIR)
    if not groups:
        print("ERROR: no files discovered in publish-sc", file=sys.stderr)
        return 2
    dir_ids: dict[str, str] = {"": "INSTALLFOLDER"}
    dir_xml, dir_ids = render_directory_tree(list(groups.keys()))
    comp_xml = render_components(groups, dir_ids)

    group_ref_dirs = sorted(set(groups) | {d for d in dir_ids if d})
    group_refs = "\n".join(
        f'      <ComponentGroupRef Id="AppFiles_{sanitize_id(d) if d else "Root"}" />' for d in group_ref_dirs
    )

    total_files = sum(len(v) for v in groups.values())
    wxs = f"""<?xml version="1.0" encoding="utf-8"?>
<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs">
  <!--
    WEN Sound Library V{args.version} 安装程序（per-user MSI，无需管理员权限）。
    本文件由 installer/tools/generate_product_wxs.py 自动生成，请勿手改；
    重建： python installer/tools/generate_product_wxs.py [version={args.version}]
            wix build Product.wxs -arch x64 -o WEN-Sound-Library-{args.version}.msi
    （WiX 会把 .msi 写成 8.3 短名，构建后用 mv 改回规范文件名，MSI 内容不受影响。）

    目标布局：
      程序   → %LOCALAPPDATA%\\Programs\\WEN Sound Library\\   （卸载 = 删这一棵树）
      用户数据 → %LOCALAPPDATA%\\WEN Sound Library\\data\\|logs\\（应用自管，安装/升级/卸载绝不触碰）
      快捷方式 → 用户开始菜单 %APPDATA%\\...\\Start Menu\\Programs\\WEN Sound Library\\
    自包含发布（内含 .NET 10 Windows Desktop 运行时），目标机零外部依赖。

    MSI 设计（按 ICE 规则显式满足）：
      * 每个目录一个 Component，KeyPath = HKCU 注册表值      → ICE38/ICE57
      * 每个 Component 带 RemoveFile/RemoveFolder(uninstall)  → ICE64 卸载清理
      * Scope=perUser + Property ALLUSERS=2/MSIINSTALLPERUSER=1  → 强制 per-user
    已知且可接受的残留（有意取舍，见交付报告）：
      * ICE64：共享目录 %LOCALAPPDATA%\\Programs 与开始菜单 ...\\Start Menu\\Programs 不挂
        RemoveFile —— 卸载时误删将波及其他程序/用户其他快捷方式，安全优先；
      * ICE91：per-user 目录不随 ALLUSERS 变化（warning），与本包"仅 per-user"定位一致；
      * ICE60：个别无版本资源文件未声明 Language（warning）。
  -->
  <Package
      Name="WEN Sound Library"
      Language="1033"
      Version="{args.version}"
      Manufacturer="WEN"
      UpgradeCode="{UPGRADE_CODE}"
      Scope="perUser">

    <SummaryInformation Description="WEN Sound Library V{args.version} 安装程序（per-user，无需管理员权限）" />

    <!-- 同 UpgradeCode 的大版本升级：自动卸旧装新；降级被拒绝。 -->
    <MajorUpgrade
        AllowDowngrades="no"
        DowngradeErrorMessage="已安装更新版本的 WEN Sound Library。请先卸载新版本，或直接使用它。" />

    <MediaTemplate EmbedCab="yes" CompressionLevel="high" />

    <Icon Id="AppIcon" SourceFile="..\\publish-sc\\WENSoundLibrary.App.exe" />
    <Property Id="ARPPRODUCTICON" Value="AppIcon" />
    <Property Id="ApplicationFolderName" Value="WEN Sound Library" />
    <!-- 强制 per-user 安装（D2 缺陷修复）。
         Scope="perUser" 仅设 InstallPrivileges=limited（允许非提权安装），提权令牌下
         ALLUSERS 未声明时 Windows Installer 仍会装成 per-machine（ARP 入 HKLM、
         快捷方式进公共开始菜单）。MSI 规范的强制手段与 WiX v7 限制：
           * ALLUSERS=""（空字符串）—— 规范内硬强制，但 wxs schema 拒绝
             Value=""（WIX0006），Secure="yes" 无 Value 的行会被静默跳过；
             构建后用 MsiViewModify 直改库也失败（空值写入返回 1627）。
           * ALLUSERS=2 + MSIINSTALLPERUSER=1 —— MS 官方 Single Package Authoring
             方案："Author MSIINSTALLPERUSER=1 and ALLUSERS=2 in the Property table
             to specify per-user as the default installation context."
             （ALLUSERS=2 使安装器按 MSIINSTALLPERUSER 解析上下文；MSI 5.0+，
             Win10/11 内置。）两值均为非空串，WiX v7 原生可写。
         安装时若被命令行覆盖（MSIINSTALLPERUSER=""）才会装成 per-machine，
         正常安装命令不传该属性，提权令牌下同样保持 per-user。 -->
    <Property Id="ALLUSERS" Value="2" />
    <Property Id="MSIINSTALLPERUSER" Value="1" />
    <Property Id="WIXUI_EXITDIALOGOPTIONALTEXT" Value="安装完成。用户数据库、索引与收藏保存在 %LOCALAPPDATA%\\WEN Sound Library，与本程序目录相互独立，升级或卸载程序不会动它们。" />

    <!-- 安装目录（per-user，无需 UAC）。Name 必须为单段目录名，多段路径逐层嵌套。 -->
{dir_xml}

    <!-- 用户开始菜单快捷方式。ProgramMenuFolder 是标准目录，解析为
         %APPDATA%\\Microsoft\\Windows\\Start Menu\\Programs（per-user 开始菜单）。
         早期版本曾用 AppDataFolder 手工拼接 Microsoft\\Windows，解析结果不在任何
         开始菜单路径上，快捷方式"装了但找不到"——D1 缺陷根因。KeyPath 用 HKCU（ICE57）。 -->
    <StandardDirectory Id="ProgramMenuFolder">
      <Directory Id="StartMenuDir" Name="WEN Sound Library" />
    </StandardDirectory>

    <!-- MSI 事务性保证安装失败整体回滚；不注册服务、不加启动项、不写系统目录。 -->
    <Feature Id="MainFeature" Title="WEN Sound Library" Description="WEN Sound Library V{args.version} 主程序与卸载入口。" Level="1">
{group_refs}
      <ComponentGroupRef Id="StartMenuShortcutComponentGroup" />
    </Feature>
  </Package>

  <!-- 按目录分组的应用文件组件（{total_files} 个文件 / {len(groups)} 个目录组件）。 -->
  <Fragment>
{comp_xml}
  </Fragment>

  <Fragment>
    <ComponentGroup Id="StartMenuShortcutComponentGroup" Directory="StartMenuDir">
      <Component Id="StartMenuShortcutComponent" Bitness="always64" Guid="{stable_guid("comp", "StartMenuShortcut")}">
        <Shortcut
            Id="StartMenuShortcut"
            Name="WEN Sound Library"
            Target="[INSTALLFOLDER]WENSoundLibrary.App.exe"
            WorkingDirectory="INSTALLFOLDER"
            Icon="AppIcon" />
        <RemoveFile Id="StartMenuShortcutRemove" Name="WEN Sound Library.lnk" On="uninstall" />
        <RemoveFolder Id="StartMenuDirRemove" On="uninstall" />
        <RegistryValue Root="HKCU" Key="Software\\WEN\\Sound Library" Name="installed" Type="integer" Value="1" KeyPath="yes" />
      </Component>
    </ComponentGroup>
  </Fragment>
</Wix>
"""
    OUTPUT_WXS.write_text(wxs, encoding="utf-8")
    print(f"generated {OUTPUT_WXS}")
    print(f"  version      : {args.version}")
    print(f"  files        : {total_files}")
    print(f"  components   : {len(groups) + 1} (dir-based + shortcut)")
    for d in groups:
        print(f"    {sanitize_id(d) if d else 'Root':<24} {len(groups[d]):>4} files  dir={dir_ids[d]}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

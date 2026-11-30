#!/usr/bin/env python3
r"""把插件从本地 ViewROI 副本切换为共享 ViewROI 工程引用（P1 迁移工具）。

用法：
  python -I build/roi-audit/migrate-plugin.py <插件.csproj> [<插件.csproj> ...] [--delete]

动作：
  1. 删除 10 条 <Compile Include="ViewROI\...">。
  2. 增加 <ProjectReference Include="..\..\ui\ViewROI\ViewROI.csproj"> 并置 Private=False。
  3. --delete 时删除插件目录下的 ViewROI/（仅允许预期的 10 个 .cs）。
"""
import os
import re
import shutil
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
GUID = '{F4CE0BCA-BD30-45EE-9685-6731B3E958C5}'
EXPECTED = {
    'GraphicsContext.cs', 'HObjectEntry.cs', 'HWndCtrl.cs', 'ROI.cs',
    'ROICircle.cs', 'ROICircularArc.cs', 'ROIController.cs', 'ROILine.cs',
    'ROIRectangle1.cs', 'ROIRectangle2.cs',
}
COMPILE_RE = re.compile(r'(?m)^[ \t]*<Compile Include="ViewROI\\[^"]+"[ \t]*/>[ \t]*\r?\n')
PROJECT_REF = (
    '    <ProjectReference Include="..\\..\\ui\\ViewROI\\ViewROI.csproj">\n'
    '      <Project>' + GUID + '</Project>\n'
    '      <Name>ViewROI</Name>\n'
    '      <Private>False</Private>\n'
    '    </ProjectReference>\n'
)


def read_text(path):
    data = open(path, 'rb').read()
    bom = data.startswith(b'\xef\xbb\xbf')
    text = data.decode('utf-8-sig') if bom else data.decode('utf-8')
    return text.replace('\r\n', '\n').replace('\r', '\n'), bom


def write_text(path, text, bom):
    with open(path, 'w', encoding='utf-8-sig' if bom else 'utf-8', newline='\r\n') as f:
        f.write(text)


def migrate(csproj, delete_dir):
    path = os.path.join(ROOT, csproj)
    text, bom = read_text(path)

    text, removed = COMPILE_RE.subn('', text)
    if removed != 10:
        raise RuntimeError(f'{csproj}: 预期删除 10 条 ViewROI Compile，实际 {removed}')

    if 'ui\\ViewROI\\ViewROI.csproj' not in text:
        pr_start = text.find('    <ProjectReference')
        group_end = text.find('  </ItemGroup>', pr_start)
        if pr_start == -1 or group_end == -1:
            raise RuntimeError(f'{csproj}: 找不到 ProjectReference 插入点')
        text = text[:group_end] + PROJECT_REF + text[group_end:]

    write_text(path, text, bom)
    print(f'已改 csproj: {csproj}')

    if delete_dir:
        plugin_dir = os.path.dirname(path)
        roi_dir = os.path.join(plugin_dir, 'ViewROI')
        if os.path.isdir(roi_dir):
            actual = {f for f in os.listdir(roi_dir) if os.path.isfile(os.path.join(roi_dir, f))}
            if actual != EXPECTED:
                raise RuntimeError(f'{roi_dir}: 目录内容与预期不符: {sorted(actual)}')
            shutil.rmtree(roi_dir)
            print(f'已删除副本: {os.path.relpath(roi_dir, ROOT)}')


def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    delete_dir = '--delete' in sys.argv[1:]
    if not args:
        print(__doc__)
        return 1
    for csproj in args:
        migrate(csproj, delete_dir)
    return 0


if __name__ == '__main__':
    sys.exit(main())

#!/usr/bin/env python3
"""生成 ViewROI canonical 源文件，并完成 P1 的共享工程接线。

基线：Plugin.RectDetectEar/ViewROI（插件基线 P）
吸收：TemplateMatch 的 HWndCtrl（HObject 分支）、D3 的 Get_Mouseposition_and_Gray2、
      CombineLineCross 的 IDisposable/Dispose、DefectCoat 的 PointNum=0 防护、
      ROIController 的 EnableClickToCreate 兼容开关。

用法：python -I build/roi-audit/build-canonical.py
"""
import os
import re

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
OUT = os.path.join(ROOT, 'src', 'ui', 'ViewROI', 'ViewROI')
BASE = 'src/plugin/Plugin.RectDetectEar/ViewROI/'
HWND_BASE = 'src/plugin/Plugin.TemplateMatch/ViewROI/HWndCtrl.cs'
D3_HWND = 'src/plugin/Plugin.D3MeasureDepth/ViewROI/HWndCtrl.cs'
CLC_HWND = 'src/plugin/Plugin.CombineLineCross/ViewROI/HWndCtrl.cs'


def read_text(rel):
    data = open(os.path.join(ROOT, rel), 'rb').read()
    if data.startswith(b'\xff\xfe') or data.startswith(b'\xfe\xff'):
        text = data.decode('utf-16')
    elif data.startswith(b'\xef\xbb\xbf'):
        text = data.decode('utf-8-sig')
    else:
        try:
            text = data.decode('utf-8')
        except UnicodeDecodeError:
            text = data.decode('gb18030')
    return text.replace('\r\n', '\n').replace('\r', '\n')


def write_text(rel, text, bom=True):
    path = os.path.join(ROOT, rel)
    encoding = 'utf-8-sig' if bom else 'utf-8'
    with open(path, 'w', encoding=encoding, newline='\r\n') as f:
        f.write(text)
    print('写入', rel)


def extract_method(text, name):
    """截取 public 方法的完整文本（含方法体），按花括号配对。"""
    m = re.search(r'(?m)^[ \t]*public[^\n]*\b' + re.escape(name) + r'\s*\(', text)
    if not m:
        raise RuntimeError('找不到方法: ' + name)
    start = m.start()
    brace = text.index('{', m.end())
    depth = 0
    for i in range(brace, len(text)):
        if text[i] == '{':
            depth += 1
        elif text[i] == '}':
            depth -= 1
            if depth == 0:
                return text[start:i + 1]
    raise RuntimeError('方法体不完整: ' + name)


def patch_hwndctrl(text):
    text, n = re.subn(r'public class HWndCtrl(?!\s*:)', 'public class HWndCtrl : IDisposable', text, count=1)
    if n != 1:
        raise RuntimeError('HWndCtrl 类声明不符合预期')

    flag = 'public bool bl_RoiOperateFlag = true;'
    if flag not in text:
        raise RuntimeError('找不到 bl_RoiOperateFlag')
    text = text.replace(
        flag,
        flag + '\n\n        /// <summary>\n'
               '        /// 为 true 时即使关闭 ROI 操作也绘制 ROI。\n'
               '        /// CombineLineCross 的既有行为依赖该开关，默认 false。\n'
               '        /// </summary>\n'
               '        public bool bl_RoiAlwaysPaintRoi = false;',
        1)

    old_cond = 'if (roiManager != null & (dispROI == MODE_INCLUDE_ROI)&bl_RoiOperateFlag)'
    new_cond = 'if (roiManager != null & (dispROI == MODE_INCLUDE_ROI) & (bl_RoiOperateFlag || bl_RoiAlwaysPaintRoi))'
    if old_cond not in text:
        raise RuntimeError('找不到 repaint 的 paintData 条件')
    text = text.replace(old_cond, new_cond, 1)

    method2 = extract_method(read_text(D3_HWND), 'Get_Mouseposition_and_Gray2')
    dispose = extract_method(read_text(CLC_HWND), 'Dispose')

    marker = '}//end of class'
    idx = text.rfind(marker)
    if idx == -1:
        raise RuntimeError('找不到类结束标记')
    line_start = text.rfind('\n', 0, idx) + 1
    insertion = (
        '        /// <summary>D3MeasureDepth 的鼠标灰度读取（P1 合并）。</summary>\n'
        + method2.rstrip() + '\n\n'
        + '        /// <summary>释放事件订阅与缩放窗口；addIconicVar 传入的图像由调用方释放。</summary>\n'
        + dispose.rstrip() + '\n\n'
    )
    return text[:line_start] + insertion + text[line_start:]


def patch_roicontroller(text):
    # 共享库不得依赖 Frame_Core；该 using 在各副本中均未被使用。
    text = re.sub(r'(?m)^[ \t]*using Frame_Core;[ \t]*\n', '', text)

    flag = 'public ROI roiMode;'
    if flag not in text:
        raise RuntimeError('找不到 roiMode 字段')
    text = text.replace(
        flag,
        flag + '\n\n        /// <summary>\n'
               '        /// 点击空白处是否新建 ROI。\n'
               '        /// false（默认）：复刻旧行为，无待建 ROI 时忽略点击；\n'
               '        /// true：存在待建 ROI 时点击创建，否则选择/拖动。\n'
               '        /// P1 迁移开关，P2 统一后删除。\n'
               '        /// </summary>\n'
               '        public bool EnableClickToCreate = false;',
        1)

    new_block = '''            bool createRequested = EnableClickToCreate ? (roiMode != null) : (roiMode == null);
            if (createRequested)
            {
                // 开关为 false 时复刻旧版对 null 的空操作，避免改变现有插件行为。
                if (EnableClickToCreate)
                {
                    try
                    {
                        roiMode.createROI(imgX, imgY);
                        ROIList.Add(roiMode);
                        roiMode = null;
                        activeROIidx = ROIList.Count - 1;
                        viewController.repaint();

                        NotifyRCObserver(ROIController.EVENT_CREATED_ROI);
                    }
                    catch (Exception)
                    { }
                }
            }
            else if (ROIList.Count > 0)
            {
                activeROIidx = -1;

                for (int i = 0; i < ROIList.Count; i++)
                {
                    dist = ((ROI)ROIList[i]).distToClosestHandle(imgX, imgY);
                    if ((dist < max) && (dist < epsilon))
                    {
                        max = dist;
                        idxROI = i;
                    }
                }

                if (idxROI >= 0)
                {
                    activeROIidx = idxROI;
                    NotifyRCObserver(ROIController.EVENT_ACTIVATED_ROI);
                }

                viewController.repaint();
            }

'''
    start_marker = '            if (roiMode == null)'
    end_marker = '            return activeROIidx;'
    s = text.find(start_marker)
    e = text.find(end_marker, s)
    if s == -1 or e == -1:
        raise RuntimeError('mouseDownAction 结构与预期不一致')
    return text[:s] + new_block + text[e:]


def patch_rectangle2(text):
    old = '''            for (int i = 0; i < PointNum; i++)
            {
                window.DispRectangle2(midR + (-length1 + length1 / PointNum + length1 * 2 / PointNum * i) * Math.Sin(phi),
                    midC + (-length1 + length1 / PointNum + length1 * 2 / PointNum * i) * Math.Cos(phi), -phi, length1 / PointNum, length2);
            }'''
    new = '''            int displayCount = Math.Max(1, PointNum);
            for (int i = 0; i < displayCount; i++)
            {
                if (displayCount == 1)
                {
                    window.DispRectangle2(midR, midC, -phi, length1, length2);
                }
                else
                {
                    window.DispRectangle2(midR + (-length1 + length1 / displayCount + length1 * 2 / displayCount * i) * Math.Sin(phi),
                        midC + (-length1 + length1 / displayCount + length1 * 2 / displayCount * i) * Math.Cos(phi), -phi, length1 / displayCount, length2);
                }
            }'''
    if old not in text:
        raise RuntimeError('ROIRectangle2 绘制循环与预期不一致')
    return text.replace(old, new, 1)


def patch_csproj(text):
    if ('<TargetFrameworkVersion>v4.7.2</TargetFrameworkVersion>' in text
            and '<Reference Include="halcondotnetxl">' in text
            and r'<HintPath>..\..\..\dll\HalconDLL\halcondotnetxl.dll</HintPath>' in text):
        return text
    pairs = [
        ('<TargetFrameworkVersion>v4.5.2</TargetFrameworkVersion>',
         '<TargetFrameworkVersion>v4.7.2</TargetFrameworkVersion>'),
        ('<Reference Include="halcondotnet">', '<Reference Include="halcondotnetxl">'),
        (r'<HintPath>..\..\frame\Frame_Core\DLL\halcondotnet.dll</HintPath>',
         r'<HintPath>..\..\..\dll\HalconDLL\halcondotnetxl.dll</HintPath>'),
    ]
    for old, new in pairs:
        if old not in text:
            raise RuntimeError('csproj 缺少预期内容: ' + old)
        text = text.replace(old, new, 1)
    return text


def patch_sln(text):
    guid = '{F4CE0BCA-BD30-45EE-9685-6731B3E958C5}'
    if guid in text:
        return text

    project_anchor = ('Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "Frame_UI.WinForms", '
                      '"src\\ui\\Frame_UI.WinForms\\Frame_UI.WinForms.csproj", '
                      '"{A1B2C3D4-0003-4E00-9000-000000000003}"\nEndProject\n')
    if project_anchor not in text:
        raise RuntimeError('sln 找不到 Frame_UI.WinForms 插入点')
    project_entry = ('Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "ViewROI", '
                     '"src\\ui\\ViewROI\\ViewROI.csproj", "' + guid + '"\nEndProject\n')
    text = text.replace(project_anchor, project_anchor + project_entry, 1)

    cfg_anchor = '\t\t{A1B2C3D4-0001-4E00-9000-000000000001}.Release|x86.Build.0 = Release|Any CPU\n'
    if cfg_anchor not in text:
        raise RuntimeError('sln 找不到配置映射插入点')
    cfg = ''
    for conf in ('Debug', 'Release'):
        for sol, proj in (('Any CPU', 'Any CPU'), ('x64', 'Any CPU'), ('x86', 'Any CPU')):
            cfg += f'\t\t{guid}.{conf}|{sol}.ActiveCfg = {conf}|{proj}\n'
            cfg += f'\t\t{guid}.{conf}|{sol}.Build.0 = {conf}|{proj}\n'
    text = text.replace(cfg_anchor, cfg_anchor + cfg, 1)

    nested_anchor = '\t\t{A1B2C3D4-0001-4E00-9000-000000000001} = {8B251C40-5AEF-4835-BD67-3C7DCE580944}\n'
    if nested_anchor not in text:
        raise RuntimeError('sln 找不到 NestedProjects 插入点')
    text = text.replace(
        nested_anchor,
        nested_anchor + f'\t\t{guid} = {{8B251C40-5AEF-4835-BD67-3C7DCE580944}}\n',
        1)
    return text


def patch_layer_props(text):
    if '<HostExclusiveAssembly Include="ViewROI" />' in text:
        return text
    anchor = '    <HostExclusiveAssembly Include="Frame_UI.Wpf" />\n'
    if anchor not in text:
        raise RuntimeError('Layer.props 找不到 HostExclusiveAssembly 插入点')
    return text.replace(anchor, anchor + '    <HostExclusiveAssembly Include="ViewROI" />\n', 1)


def patch_host_csproj(text):
    if 'ui\\ViewROI\\ViewROI.csproj' in text:
        return text
    anchor = '    <ProjectReference Include="..\\..\\ui\\Frame_UI.Wpf\\Frame_UI.Wpf.csproj">\n'
    if anchor not in text:
        raise RuntimeError('宿主 csproj 找不到 Frame_UI.Wpf 插入点')
    entry = ('    <ProjectReference Include="..\\..\\ui\\ViewROI\\ViewROI.csproj">\n'
             '      <Project>{F4CE0BCA-BD30-45EE-9685-6731B3E958C5}</Project>\n'
             '      <Name>ViewROI</Name>\n'
             '    </ProjectReference>\n')
    return text.replace(anchor, entry + anchor, 1)


def main():
    plain = ['GraphicsContext.cs', 'HObjectEntry.cs', 'ROI.cs', 'ROICircle.cs',
             'ROICircularArc.cs', 'ROILine.cs', 'ROIRectangle1.cs']
    for name in plain:
        write_text(os.path.join('src/ui/ViewROI/ViewROI', name), read_text(BASE + name))

    write_text('src/ui/ViewROI/ViewROI/ROIController.cs',
               patch_roicontroller(read_text(BASE + 'ROIController.cs')))
    write_text('src/ui/ViewROI/ViewROI/ROIRectangle2.cs',
               patch_rectangle2(read_text(BASE + 'ROIRectangle2.cs')))
    write_text('src/ui/ViewROI/ViewROI/HWndCtrl.cs',
               patch_hwndctrl(read_text(HWND_BASE)))

    write_text('src/ui/ViewROI/ViewROI.csproj', patch_csproj(read_text('src/ui/ViewROI/ViewROI.csproj')), bom=True)
    write_text('Mef_VisionFrame.sln', patch_sln(read_text('Mef_VisionFrame.sln')), bom=True)
    write_text('build/Layer.props', patch_layer_props(read_text('build/Layer.props')), bom=False)
    write_text('src/frame/Mef_VisionFrame/Mef_VisionFrame.csproj',
               patch_host_csproj(read_text('src/frame/Mef_VisionFrame/Mef_VisionFrame.csproj')), bom=False)


if __name__ == '__main__':
    main()

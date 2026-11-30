#!/usr/bin/env python3
r"""比较两个插件 IL 的“插件自身 API”，排除 ViewROI 类型与程序集作用域变化。

用法：python -I build/roi-audit/compare-own-api.py <before.il> <after.il>

判定：
  - 忽略 ViewROI.* 类型（迁移后由共享程序集提供）。
  - 去掉元数据 token 与 [程序集] 作用域，只比较类型名、方法签名、字段签名。
  - 有任何其它差异则返回 1。
"""
import re
import sys

TOKEN_RE = re.compile(r'/\*.*?\*/')
SCOPE_RE = re.compile(r'\[[^\]]*\]')


def normalize_line(line):
    line = TOKEN_RE.sub('', line)
    line = SCOPE_RE.sub('', line)
    return re.sub(r'\s+', ' ', line).strip()


def is_viewroi(name):
    return name == 'ViewROI' or name.startswith('ViewROI.')


def is_compiler_generated(name):
    # 编译器/XAML 生成类型不属于插件 API。
    # ildasm 会给带尖括号的名字加单引号，比较前先去掉。
    name = name.strip("'\"")
    return name.startswith('<') or name.startswith('XamlGeneratedNamespace.')


def is_public_member(line):
    # 只比公开/受保护成员；私有字段是内部实现，重构时允许变化。
    parts = line.split()
    return len(parts) >= 2 and parts[1] in ('public', 'family', 'famorassem')


def assembly_refs(path):
    refs = set()
    with open(path, encoding='utf-8', errors='replace') as f:
        for line in f:
            m = re.match(r'^\.assembly extern\s+(?:/\*.*?\*/\s*)?([^\s]+)', line)
            if m:
                refs.add(m.group(1).strip("'\""))
    return refs


def parse(path):
    types = {}
    current = None
    with open(path, encoding='utf-8', errors='replace') as f:
        for raw in f:
            line = raw.rstrip('\n')
            m = re.match(r'^\.class\s+(.+)$', line)
            if m:
                body = m.group(1)
                if body.startswith('extern'):
                    current = None
                    continue
                name = normalize_line(body).split()[-1]
                current = name
                types.setdefault(name, [])
                continue
            if current is None:
                continue
            s = line.strip()
            if s.startswith('.field ') or s.startswith('.method '):
                normalized = normalize_line(s)
                if is_public_member(normalized):
                    types[current].append(normalized)
    return types


def main():
    before_all = parse(sys.argv[1])
    after_all = parse(sys.argv[2])

    problems = 0
    viewroi_before = [k for k in before_all if is_viewroi(k)]
    viewroi_after = [k for k in after_all if is_viewroi(k)]
    if not viewroi_before:
        print('[失败] 改前未定义 ViewROI 类型，可能选错了基线')
        problems += 1
    if viewroi_after:
        print('[失败] 改后仍定义 ViewROI 类型: ' + ', '.join(sorted(viewroi_after)[:5]))
        problems += 1
    if 'ViewROI' not in assembly_refs(sys.argv[2]):
        print('[失败] 改后缺少 AssemblyRef ViewROI')
        problems += 1

    before = {k: v for k, v in before_all.items() if not is_viewroi(k) and not is_compiler_generated(k)}
    after = {k: v for k, v in after_all.items() if not is_viewroi(k) and not is_compiler_generated(k)}

    for name in sorted(set(before) - set(after)):
        print(f'[缺失类型] {name}')
        problems += 1
    for name in sorted(set(after) - set(before)):
        print(f'[新增类型] {name}')
        problems += 1
    for name in sorted(set(before) & set(after)):
        b, a = set(before[name]), set(after[name])
        if b != a:
            print(f'[成员差异] {name}')
            for line in sorted(set(b) - set(a)):
                print(f'  - {line}')
            for line in sorted(set(a) - set(b)):
                print(f'  + {line}')
            problems += 1

    print(f'插件自身类型: before={len(before)} after={len(after)} 差异={problems}')
    return 0 if problems == 0 else 1


if __name__ == '__main__':
    sys.exit(main())

#!/usr/bin/env bash
# 采集 ROI 收敛前的插件 DLL/IL 基线。
# 用法: build/roi-audit/collect-baseline.sh [输出目录]
# 默认输出到 .claude/logs/roi-audit/before（已在 .gitignore 的 [Ll]ogs/ 规则内）。
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
OUT="${1:-$ROOT/.claude/logs/roi-audit/before}"
SRC="$ROOT/src/frame/Mef_VisionFrame/bin/Debug/Plugins"
ILDASM="${ILDASM:-/c/Program Files (x86)/Microsoft SDKs/Windows/v10.0A/bin/NETFX 4.8 Tools/ildasm.exe}"

cd "$ROOT"
REL="${OUT#$ROOT/}"

if [ ! -x "$ILDASM" ] && [ ! -f "$ILDASM" ]; then
  echo "[error] 找不到 ildasm: $ILDASM" >&2
  exit 1
fi
if ! compgen -G "$SRC/Plugin.*.dll" > /dev/null; then
  echo "[error] 未找到已构建插件 DLL，请先执行 build.bat debug" >&2
  exit 1
fi

mkdir -p "$REL" "$REL/il"
rm -f "$REL"/Plugin.*.dll "$REL"/il/*.il "$REL"/il/*.resources "$REL"/il/*.res

cp -f "$SRC"/Plugin.*.dll "$REL"/

count=0
for dll in "$REL"/Plugin.*.dll; do
  base="$(basename "$dll" .dll)"
  # 在 il 目录内执行，ildasm 解包的 .resources 才不会落到仓库根。
  ( cd "$REL/il" && MSYS_NO_PATHCONV=1 "$ILDASM" /all /text "/out=$base.il" "../$base.dll" >/dev/null )
  count=$((count + 1))
done

viewroi_dirs=()
while IFS= read -r dir; do viewroi_dirs+=("$dir"); done < <(
  find "$ROOT/src/plugin" -type d -name ViewROI | grep -vE '/obj/|/bin/' | sort
)

{
  printf "key\tvalue\n"
  printf "commit\t%s\n" "$(git rev-parse HEAD)"
  printf "tag\t%s\n" "$(git describe --tags --exact-match 2>/dev/null || echo '-')"
  printf "collected_at\t%s\n" "$(date '+%Y-%m-%d %H:%M:%S')"
  printf "plugin_count\t%s\n" "$count"
  printf "viewroi_copies\t%s\n" "${#viewroi_dirs[@]}"
  printf "\n"
  printf "dll\tmd5\tsize_bytes\n"
  for dll in "$REL"/Plugin.*.dll; do
    printf "%s\t%s\t%s\n" "$(basename "$dll")" "$(md5sum "$dll" | cut -d' ' -f1)" "$(stat -c %s "$dll")"
  done
} > "$REL/manifest.tsv"

# 改前源码快照：删除副本后仍可据此复现每个插件的原始 ROI 实现。
{
  printf "plugin\tfile\tmd5\tlines\tencoding\n"
  for dir in "${viewroi_dirs[@]}"; do
    rel_dir="${dir#$ROOT/src/plugin/}"
    plugin="${rel_dir%%/*}"
    for f in "$dir"/*.cs; do
      [ -f "$f" ] || continue
      printf "%s\t%s\t%s\t%s\t%s\n" \
        "$plugin" "$(basename "$f")" \
        "$(md5sum "$f" | cut -d' ' -f1)" \
        "$(wc -l < "$f")" \
        "$(file -b --mime-encoding "$f" 2>/dev/null || echo unknown)"
    done
  done
} > "$REL/source-manifest.tsv"

echo "已采集 $count 个插件、${#viewroi_dirs[@]} 份 ViewROI 副本 -> $REL"
echo "DLL 校验清单: $REL/manifest.tsv"
echo "源码校验清单: $REL/source-manifest.tsv"

#!/usr/bin/env bash
# 从两份 ildasm 文本中提取 API 面并比较，用于 ROI 收敛前后的差异评审。
# 用法: build/roi-audit/compare-api.sh <before_il_dir> <after_il_dir> <report_dir>
#
# 只保留类型、方法、字段、基类、程序集引用，忽略 IL 指令与调试行，
# 从而让差异集中在“类型身份与签名”上。
set -euo pipefail

BEFORE="${1:?用法: compare-api.sh <before_il_dir> <after_il_dir> <report_dir>}"
AFTER="${2:?}"
REPORT="${3:?}"

mkdir -p "$REPORT"

extract_api() {
  # 归一化空白，保留：程序集引用、类型、方法、字段、基类、接口实现。
  awk '
    /^\.assembly extern / { print; next }
    /^[[:space:]]*\.class / { print; next }
    /^[[:space:]]*\.method / { print; next }
    /^[[:space:]]*\.field / { print; next }
    /^[[:space:]]*extends / { print; next }
    /^[[:space:]]*implements / { print; next }
  ' "$1" | sed -E 's#/\*[^*]*\*/##g; s/\[[^]]*\]//g; s/[[:space:]]+/ /g; s/^ //'
}

summary="$REPORT/api-diff-summary.tsv"
printf "plugin\tadded\tremoved\tstatus\n" > "$summary"

status_all=0
for before in "$BEFORE"/Plugin.*.il; do
  name="$(basename "$before" .il)"
  after="$AFTER/$name.il"
  if [ ! -f "$after" ]; then
    printf "%s\t-\t-\t缺少改后 IL\n" "$name" >> "$summary"
    status_all=1
    continue
  fi

  extract_api "$before" | sort > "$REPORT/$name.before.api"
  extract_api "$after" | sort > "$REPORT/$name.after.api"
  diff -u "$REPORT/$name.before.api" "$REPORT/$name.after.api" > "$REPORT/$name.api.diff" || true

  added=$(grep -c '^+[^+]' "$REPORT/$name.api.diff" || true)
  removed=$(grep -c '^-[^-]' "$REPORT/$name.api.diff" || true)
  if [ "$added" -eq 0 ] && [ "$removed" -eq 0 ]; then
    printf "%s\t0\t0\t一致\n" "$name" >> "$summary"
  else
    printf "%s\t%s\t%s\t需评审\n" "$name" "$added" "$removed" >> "$summary"
  fi
done

echo "API 差异摘要: $summary"
echo "逐插件 diff: $REPORT/*.api.diff"
exit "$status_all"

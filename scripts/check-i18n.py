#!/usr/bin/env python3
"""检查三份语言包的键是否一致。

用法: python3 scripts/check-i18n.py
退出码: 0 = 一致, 1 = 有缺键/多键
"""
import json
import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent / "Resources" / "loc"
BASE = "zh-Hans"


def load(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def main():
    files = {p.stem: load(p) for p in sorted(ROOT.glob("*.json"))}
    if BASE not in files:
        print(f"缺少基准语言 {BASE}")
        return 1

    base = set(files[BASE])
    ok = True

    for lang, strings in files.items():
        missing = sorted(base - set(strings))
        extra = sorted(set(strings) - base)
        empty = sorted(k for k, v in strings.items() if not str(v).strip())

        if missing:
            ok = False
            print(f"[{lang}] 缺少 {len(missing)} 个键: {', '.join(missing[:10])}")
        if extra:
            ok = False
            print(f"[{lang}] 多出 {len(extra)} 个键: {', '.join(extra[:10])}")
        if empty:
            ok = False
            print(f"[{lang}] 空值 {len(empty)} 个: {', '.join(empty[:10])}")

    print(f"键总数: {len(base)}；语言: {', '.join(files)}")
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())

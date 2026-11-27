#!/usr/bin/env bash
# 重建内容过滤内核，并生成可内嵌的 deflate 文件。
#
# 产物：native/prebuilt/vantage_adblock.dll.deflate（提交进仓库，构建机无需 Rust）
# 依赖：rustup + x86_64-pc-windows-gnu target、python3（仅用于 deflate）
set -euo pipefail

cd "$(dirname "$0")/.."

TARGET="x86_64-pc-windows-gnu"
export RUSTFLAGS="-C target-feature=+crt-static"

rustup target add "$TARGET" >/dev/null 2>&1 || true
(cd native && cargo build --release --target "$TARGET")

mkdir -p native/prebuilt
python3 - <<'PY'
import zlib
src = 'native/target/x86_64-pc-windows-gnu/release/vantage_adblock.dll'
dst = 'native/prebuilt/vantage_adblock.dll.deflate'
data = open(src, 'rb').read()
compressor = zlib.compressobj(9, zlib.DEFLATED, -15)
out = compressor.compress(data) + compressor.flush()
open(dst, 'wb').write(out)
print('dll=%d bytes, deflate=%d bytes' % (len(data), len(out)))
PY

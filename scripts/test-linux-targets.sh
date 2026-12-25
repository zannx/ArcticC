#!/usr/bin/env bash
# Run from anywhere. Only programs built here are passed to QEMU.
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
cd "$root"
cli="${1:-ArcticC/bin/Release/net10.0/ArcticC.dll}"
out="$(mktemp -d)"
trap 'rm -f -- "$out/arm64" "$out/riscv64" "$out/workers-arm64" "$out/workers-riscv64" "$out/wrong" "$out/errors"; rmdir "$out"' EXIT

for arch in arm64 riscv64; do
    case "$arch" in
        arm64) cpu=aarch64; machine=AArch64 ;;
        riscv64) cpu=riscv64; machine=RISC-V ;;
    esac
    emulator="$(command -v "qemu-$cpu" || command -v "qemu-$cpu-static")"
    dotnet "$cli" compile Examples/language-tour.arcticc --arch "$arch" -o "$out/$arch"
    LC_ALL=C readelf -h "$out/$arch" | grep -E "Machine:.*$machine"
    test "$(timeout 30 "$emulator" "$out/$arch")" = 'Vsota 13, dvojno 26'
    dotnet "$cli" compile Examples/workers.arcticc --arch "$arch" -o "$out/workers-$arch"
    test "$(timeout 30 "$emulator" "$out/workers-$arch")" = '338350,2686700'
done

# Passing a compiler for another target must fail before publishing anything.
if dotnet "$cli" compile Examples/hello.arcticc --arch riscv64 \
    --gcc "$(command -v aarch64-linux-gnu-gcc)" -o "$out/wrong" 2>"$out/errors"; then
    exit 1
fi
grep -q 'No riscv64 Linux GCC' "$out/errors"
test ! -e "$out/wrong"

# ARM64 and RISC-V Linux

Use the native compiler to produce little-endian Linux executables for
ARM64 (AArch64) and 64-bit RISC-V (RV64). This targets applications on
Linux boards or Linux user-mode emulation. The bootable ArcticC OS kernel
continues to use its x86 Multiboot target.

On Ubuntu, install the cross compilers and target development files.

```sh
sudo apt-get install gcc-aarch64-linux-gnu gcc-riscv64-linux-gnu libc6-dev-arm64-cross libc6-dev-riscv64-cross qemu-user
arcticc compile Examples/language-tour.arcticc --arch arm64 -o tour-arm
arcticc compile Examples/language-tour.arcticc --arch riscv64 -o tour-rv
qemu-aarch64 ./tour-arm
qemu-riscv64 ./tour-rv
```

Each command prints `Vsota 13, dvojno 26` when the program runs. Use an
unused output name. The compiler looks for `aarch64-linux-gnu-gcc` or
`riscv64-linux-gnu-gcc` on PATH and accepts a matching native GCC too.
Use `--gcc /absolute/path/to/compiler` to choose a toolchain explicitly.
On Windows a Windows-hosted Linux cross GCC is needed, or run the Linux
commands in WSL. The output is an ELF executable even on a Windows host.

The compiler checks the GCC target and verifies the ELF class, byte order
and machine ID before publishing output. Standard-library HTTP and crypto
programs also require target builds of libcurl and OpenSSL respectively,
both for linking and on the target. For other modules the default is
static linking. A target Linux kernel must support the ABI of the selected
toolchain. On Linux, run `bash scripts/test-linux-targets.sh` after a
Release build to test compilation, rejection of mismatched compilers and
execution of the language tour and the threaded example on both architectures.

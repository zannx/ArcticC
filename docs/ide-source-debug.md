# Source debugging in the Windows IDE

Open a saved ArcticC file or project, then press **F6** or choose
**Razhrošči program**. The IDE starts a separate process with the bundled
ArcticC interpreter and debug adapter. No GCC, GDB, executable build or
network listener is needed.

| Key | Action |
| --- | --- |
| **F9** | Set or remove a breakpoint on the current line. Clicking the gutter works too. |
| **F6** | Start debugging or continue a paused program. |
| **F10** | Step over the current statement. A breakpoint inside a call can still stop the program. |
| **Shift+F5** | Stop the session, including a program waiting for input. |
| **Ctrl+F6** | Build the default project entry or standalone file with GCC and launch GDB. |

Try this program in a saved file.

```arcticc
func twice(x) {
    result = x * 2;
    return result;
}
print(twice(21));
```

Set a breakpoint on line 2 with **F9**, then press **F6**. In
**Spremenljivke**, look for `x` with the value `21`. Press **F10** to see
`result` with the value `42`. Choose **Sklad klicev** for the call stack.
Press **F6** to finish and print `42`.

## Files, profiles and input

- Debugging reads saved source. The IDE prompts to save pending project
  changes. An ordinary project starts at its entry file, even when another
  tab is selected. An **Interpreter** profile supplies its own entry,
  working directory and arguments.
- Set breakpoints in open, saved source tabs before starting or while
  paused. The adapter verifies executable statements in the loaded program,
  including imports. With no valid breakpoints it stops at the first
  executable statement. The editor follows stops in open source tabs.
- The inspector previews up to 256 variables per scope and 128 stack frames.
  Values reflect the current frame before the highlighted statement executes.
  Source stepping follows the main interpreter thread.
- When `readLine()` waits for input, enter a line in the IDE console and
  press Enter. The program and IDE exchange input and output over local pipes.

For registers, addresses, memory and disassembly, choose **Razhrošči z GDB**
in the command palette or press **Ctrl+F6**. If the selected project profile
explicitly targets GDB or a QEMU kernel debug session, **F6** starts that
profile. **F6** always continues an existing pause.

Debugging runs with ordinary user permissions. Use it only with trusted
code. [Safe runs](windows-restrictions.md) are a separate feature.

## Regression test

From the repository root with .NET 10 on Windows, pass a built IDE path to
the test script. For a standard Release build, use

```powershell
./scripts/Test-IdeSourceDebug.ps1 -IdePath ./ArcticC.Ide/bin/Release/net10.0-windows/ArcticC.Ide.exe
```

The test drives the IDE key handlers and separate debug worker without
showing a window. Add `-NativeToolchainDirectory C:\msys64\ucrt64\bin`
to exercise a real native GCC/GDB session after source debugging.

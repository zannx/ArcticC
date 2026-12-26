# ArcticC CLI

Write programs with English or Slovenian keywords. This .NET tool includes
the interpreter, compiler, language server, project tooling and package manager.
Use the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

## Your first program

Save the following as `sum.arcticc` in an empty directory.

```text
func sum(a, b) {
    return a + b;
}
print(sum(20, 22));
```

Open a terminal there and run

```sh
arcticc --version
arcticc check sum.arcticc
arcticc run sum.arcticc
```

The last command prints `42`. Use `arcticc compile sum.arcticc -o sum.exe`
on Windows x64, or `arcticc compile sum.arcticc -o sum` on Linux x64,
to build a native executable with the bundled compiler.

An ordinary run or compiled executable has your account's permissions.
Read the [restricted execution guide](https://github.com/zannx/ArcticC/blob/master/docs/release-2.1.md)
before trying unfamiliar programs. The optional `arcticc run --safe sum.arcticc`
mode requires a supported platform and allows access to your project.

## More tools

- [Try the browser playground](https://arcticc-playground.clean-gecko-7746.chatgpt.site/)
- [Explore examples and documentation](https://github.com/zannx/ArcticC)
- [Get the Windows IDE and platform archives](https://github.com/zannx/ArcticC/releases)
- [Read the compiler, standard library and runtime licensing terms](https://github.com/zannx/ArcticC/blob/master/LICENSING.md)

# Incremental native builds

Use `--incremental` for repeated GCC builds when editing one module at a
time. In the Windows IDE, check **Inkrementalno** in the build toolbar.
Ordinary builds still compile one C translation unit, which gives GCC more
opportunities to inline calls. Compare both modes when tuning runtime speed.

## Try a project

Use a trusted GCC installation and run these commands from a directory
where the new project and output names are available.

```sh
arcticc new modular trip
arcticc compile trip --incremental -o trip-1.exe
arcticc compile trip --incremental -o trip-2.exe
```

On Linux the same commands work with or without the `.exe` suffix.
The CLI protects existing outputs. Choose another filename for each
build. The cache key is independent of the output name.

The trip project has an entry point and two imported modules. GCC builds a
fourth object for the runtime, which other projects can reuse. After the
first build, an unchanged project should report the following summary.

```text
Incremental: compiled 0, reused 4, linked 4.
```

Change the implementation of `total` in `trip/src/distance.arcticc`, for
example by changing `return km;` to `return km + 1;`. Run the build again.

```sh
arcticc compile trip --incremental -o trip-3.exe
```

With the same compiler and flags, the distance module is the only object
that needs recompilation. The executable now reports 26 km instead of 25.
Each build lists the compiled and reused objects.

## What gets reused

- ArcticC reads, expands, checks and lowers the current sources on every
  build. A broken or missing import still fails even after a successful build.
- The entry point and each distinct module imported with an alias have
  separate objects. Repeated imports share one module instance. Inline
  imports without an alias share their importer's scope and object.
- Each object is keyed by preprocessed C and compiler details. Changes
  to system headers, generated source locations or emitted dependency
  metadata can invalidate an object. For example, adding a top-level
  variable to a module can change the number of slots its importers allocate.
  Function calls are resolved by the runtime, so changing only a function
  body normally leaves the importers valid.
- ArcticC always relinks the current object set and validates the executable
  before publishing it. Removed modules leave the link immediately.
- Single-file, debug and cross-compiled native programs also support this
  mode. Freestanding kernels, browser exports and interpreter runs use
  different build paths.

## Cache and troubleshooting

The cache lives under the current user's local application data directory
in `ArcticC/incremental-v1`. On Windows this is normally
`%LOCALAPPDATA%\ArcticC\incremental-v1`. On Linux the usual location is
`~/.local/share/ArcticC/incremental-v1`. Objects contain compiled code and
may include source paths and debugging information. Keep the directory
private. Use only a trusted toolchain and local cache.

The compiler fingerprints the ArcticC build, flags, GCC driver, target,
specifications, C compiler and assembler. Cache records use a SHA-256
checksum for corruption detection and are replaced atomically. Concurrent
builds link private copies. If the cache directory or tool fingerprints
are unavailable, ArcticC recompiles the objects instead. A wrapper with
additional hidden inputs should use ordinary builds.

To force a clean build, omit `--incremental`. You can also remove the
`incremental-v1` directory when no builds are running to reclaim space,
including objects left behind after a project was moved or deleted.

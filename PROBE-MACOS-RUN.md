# Notifier.Probe — running it on macOS

**Built:** 2026-08-10, cross-published from Windows with the .NET 9.0.301 SDK targeting `net8.0`.
**Verified:** the artifacts below were produced and inspected on Windows. **Neither has been executed on a Mac** — that is the point of shipping them.

Three builds were produced. **Use `osx-arm64-slim`** — 25.8 MB, and it avoids the code-signing problem in §3 entirely.

---

## 1. The three artifacts

| | `osx-arm64-slim` ⭐ | `portable` | `osx-arm64` |
|---|---|---|---|
| Kind | Framework-dependent, RID-specific, no apphost | Framework-dependent, RID-agnostic | Self-contained |
| Size | **25.8 MB / 33 files** | 105.4 MB / 51 files | 101.7 MB / 216 files |
| Entry point | `dotnet Notifier.Probe.dll` | `dotnet Notifier.Probe.dll` | `./Notifier.Probe` |
| Needs .NET 8 on the Mac | Yes | Yes | No (8.0.17 bundled) |
| Needs code signing | **No** | **No** | **Yes**, or the kernel kills it |
| Needs `chmod +x` | No | No | Yes |
| Runs on Intel Macs | No | Yes | No |

### Why `portable` and `osx-arm64` are nearly the same size — coincidence, not a bug

They cost about the same for entirely different reasons:

**`portable` — 105.4 MB, and 98 MB of it is `runtimes/`:**

| RID | Size | |
|---|---|---|
| `osx` | 18.6 MB | ← the only one macOS uses |
| `win-x64` | 14.7 MB | dead weight |
| `win-arm64` | 13.2 MB | dead weight |
| `linux-musl-x64` | 12.5 MB | dead weight |
| `win-x86` | 12.1 MB | dead weight |
| `linux-x64` | 10.8 MB | dead weight |
| `linux-arm64` | 9.5 MB | dead weight |
| `linux-arm` | 6.5 MB | dead weight |

Only 7.4 MB is managed code. Avalonia bundles Skia + HarfBuzz natively **per platform**, and `libSkiaSharp.dylib` alone is 14.7 MB — so eight platforms × a ~12 MB graphics stack ≈ 98 MB. **~79 MB of the portable build can never execute on a Mac.**

**`osx-arm64` — 101.7 MB, one platform but the whole runtime:**

| Part | Size | Files |
|---|---|---|
| Managed `.dll` (entire .NET 8 BCL + Avalonia + app) | 67 MB | 194 |
| Native `.dylib` (CoreCLR + Skia + HarfBuzz + AvaloniaNative) | 34.4 MB | 16 |
| apphost, config, pdb | 0.3 MB | 6 |

So: **portable pays for eight copies of the graphics stack; self-contained pays for the entire .NET runtime.** Those two bills happen to land within 4 MB of each other. Nothing is shared between the reasons.

**`osx-arm64-slim` pays neither.** RID-specific, so one platform's natives (18.6 MB) instead of eight; framework-dependent, so no bundled BCL; `UseAppHost=false`, so no unsigned Mach-O to get killed. 25.8 MB, 33 files.

Verified in the `osx-arm64` output:
- `Notifier.Probe` apphost magic `CF FA ED FE`, cputype `0C 00 00 01` → genuine **Mach-O 64-bit arm64**, not a Windows PE.
- `runtimeconfig.json` has `includedFrameworks: Microsoft.NETCore.App 8.0.17` → truly self-contained.
- `Notifier.dll` references `Avalonia.Base` and **not** `PresentationFramework` → the correct (Avalonia) leg of the multi-targeted project.
- All required macOS natives present: `libAvaloniaNative.dylib`, `libSkiaSharp.dylib`, `libHarfBuzzSharp.dylib`, plus the full CoreCLR set.

---

## 2. Recommended path — `osx-arm64-slim`

```bash
# on the Mac, once
brew install --cask dotnet-sdk@8      # or just the .NET 8 runtime

# transfer bin/publish/osx-arm64-slim, then
cd osx-arm64-slim
dotnet Notifier.Probe.dll
```

No `chmod`, no `codesign`. The `dotnet` host is already signed and notarized by Microsoft, and it loads `Notifier.Probe.dll` as a managed assembly — so the unsigned-apphost problem never arises.

`deps.json` resolves `runtimes/osx/native/*.dylib` automatically at load time.

### Probe modes

```bash
dotnet Notifier.Probe.dll                    # each type, then a lifecycle assertion
dotnet Notifier.Probe.dll -- --persist       # timeOut:0 — the 13-of-14 case; you must click ✕
dotnet Notifier.Probe.dll -- --all           # four at once; shows the overlap behaviour
dotnet Notifier.Probe.dll -- --self-bootstrap # library owns the thread — MUST fail on macOS, by design
```

`--self-bootstrap` failing is a **pass**. It proves the AppKit main-thread guard in `NotificationManager.EnsureUiThread()` fires correctly rather than hanging inside AppKit.

---

## 3. What is *not* self-contained

`--self-contained true` bundles the .NET runtime. It does **not** bundle these five things.

### 3.1 🔴 The code signature — the one that stops it dead

**Apple Silicon kernels refuse to execute any unsigned Mach-O.** This is a hard kernel requirement since Big Sur, not a Gatekeeper policy you can click through. The `.NET` SDK ad-hoc signs the apphost **only when publishing on macOS** — a cross-publish from Windows produces an unsigned apphost, because the SDK shells out to the `codesign` binary, which does not exist on Windows.

Symptom: `zsh: killed  ./Notifier.Probe`, with no further explanation.

Fix on the Mac:

```bash
cd osx-arm64
find . -name '*.dylib' -exec codesign --force --sign - {} \;
codesign --force --sign - Notifier.Probe
```

`--sign -` is an *ad-hoc* signature: enough to satisfy the kernel, not enough for distribution. Shipping to other people needs a Developer ID certificate and notarization — see `MACOS-PORT-PLAN.md` Phase 5.

**Or sidestep it entirely** by using the portable build (§2). For a developer probe, that is the better answer.

### 3.2 The executable bit

NTFS has no POSIX permission bits, so a zip created on Windows carries none. The apphost arrives mode `644` and will not run:

```bash
chmod +x Notifier.Probe
```

Irrelevant for the portable build — `dotnet` does not need the `.dll` to be executable.

### 3.3 The Gatekeeper quarantine flag

Anything that arrives via download, AirDrop, or an extracted archive gets `com.apple.quarantine`:

```bash
xattr -dr com.apple.quarantine .
```

Copying over SMB or a USB volume usually avoids this. Apply only if macOS complains.

### 3.4 The `.app` bundle — matters later, not for the probe

The output is a **bare Mach-O executable, not a `.app` bundle**. There is no `Info.plist`. For a console probe run from Terminal that is fine, but it means:

- No `LSUIElement`, so the process shows a **generic Dock icon** it cannot suppress.
- Window activation and focus behaviour is degraded versus a bundled app.
- The eventual LaunchAgent that replaces NotifyTray **will** need a real bundle.

Don't judge Dock/activation behaviour from this probe — it is not representative.

### 3.5 macOS system frameworks

`libAvaloniaNative.dylib` links against AppKit, CoreGraphics, CoreText, and Metal. These are dynamically linked against the OS and are never bundled by anyone — always present on macOS, so not a real gap, but it is why the build is macOS-version-sensitive rather than truly standalone.

---

## 4. Known dead weight

`Avalonia.Desktop` is a meta-package, so the output also contains `Avalonia.Win32.dll` and `Avalonia.X11.dll` — inert on macOS. `Microsoft.Win32.Primitives.dll` and `Microsoft.Win32.Registry.dll` are BCL assemblies with portable stubs, not Windows code. `.pdb` files are debug symbols. None of it breaks anything; all of it is prunable if size matters.

---

## 5. Rebuilding

```powershell
# from Notifier/

# recommended — 25.8 MB, no apphost, no signing
dotnet publish Notifier.Probe\Notifier.Probe.csproj -c Release -r osx-arm64 `
  --self-contained false /p:UseAppHost=false -o "bin\publish\osx-arm64-slim"

# Intel equivalent
dotnet publish Notifier.Probe\Notifier.Probe.csproj -c Release -r osx-x64 `
  --self-contained false /p:UseAppHost=false -o "bin\publish\osx-x64-slim"

# no .NET on the target machine — needs codesign on arm64 (§3.1)
dotnet publish Notifier.Probe\Notifier.Probe.csproj -c Release -r osx-arm64 `
  --self-contained true -o "bin\publish\osx-arm64"

# one drop that runs anywhere, at 4x the size
dotnet publish Notifier.Probe\Notifier.Probe.csproj -c Release -o "bin\publish\portable"
```

`/p:UseAppHost=false` is what removes the native launcher. Without it, `-r osx-arm64` still emits an unsigned Mach-O apphost and §3.1 applies even though the build is framework-dependent.

Build the **project, not the solution** — `dotnet build Notifier.sln` would try to build Notifier's `net8.0-windows` (WPF) leg, which cannot build on macOS. A `net8.0` project referencing a multi-targeted one resolves only the matching TFM, so this path never touches WPF.

Whether Intel Macs are in scope is **open Decision #5** in `MACOS-PORT-PLAN.md` §8.

⚠️ **Never copy the `net8.0` `Notifier.dll` over `C:\Final_Projects\DLLs\Notifier\Notifier.dll`.** That shared DLL is consumed by NotifyTray via `HintPath` and must only ever receive the **`net8.0-windows`** (WPF) output. Multi-targeting emits two same-named DLLs; handing NotifyTray the Avalonia one fails at load with missing WPF types.

---

## 6. The Notifier *library* as a macOS drop

`bin/publish/lib-osx-arm64` — **25.7 MB / 30 files**. This is `Notifier.csproj -f net8.0 -r osx-arm64 --self-contained false`: the library plus the full Avalonia closure a macOS consumer needs.

Verified: `Notifier.dll` references `Avalonia.Base` and **not** `PresentationFramework`, so this is unambiguously the Avalonia leg.

**The library itself is only 162 KB, and it is fully self-contained as a library** — `NotificationWindow.axaml` and all four PNGs (`sent`, `accept`, `reject`, `info`) are compiled in as `avares://` resources. There are no loose asset files to ship alongside it. The other 25.5 MB is Avalonia + Skia, which the host would be bringing anyway.

### What a macOS consumer must supply

Notifier is a library with no application lifetime of its own. The host must:

1. **Own the main thread.** `AppBuilder.Configure<YourApp>().UsePlatformDetect().SetupWithoutStarting()`, then `Dispatcher.UIThread.MainLoop(token)` **on the process main thread** — AppKit requires it. If Avalonia is not already initialised, `NotificationManager` throws a descriptive error on macOS rather than hanging.
2. **Supply a theme.** Notifier renders into the host's styling root; a host with no theme gets unstyled controls. `Styles.Add(new FluentTheme())` is what `NotifierApp` does for the self-bootstrap path.

`Notifier.Probe/Program.cs` is a working reference for both — that is precisely why it plays "the host".

### Worth fixing: replace the `HintPath` with a NuGet package

The ⚠️ below exists only because NotifyTray consumes `Notifier.dll` as a **loose binary via `HintPath`**, and multi-targeting now emits two files with that name. `dotnet pack` on the multi-targeted project produces one `.nupkg` containing `lib/net8.0-windows/` and `lib/net8.0/`, and NuGet then picks the right one per consumer automatically — the mix-up becomes structurally impossible rather than a rule people have to remember. Not done here; flagging it as the durable fix.

---

## 7. Can it be collapsed into a single DLL?

**No — and not even into a single file.** Measured, not assumed.

### Why a single DLL is impossible

About **19 MB of the drop is native arm64 Mach-O code**, not managed IL:

| Native library | Size |
|---|---|
| `libSkiaSharp.dylib` | 14.7 MB |
| `libHarfBuzzSharp.dylib` | 2.65 MB |
| `libAvaloniaNative.dylib` | 1.59 MB |

A managed assembly cannot contain loadable native code — `dyld` needs real Mach-O images on disk to map. This is a platform constraint, not a tooling gap.

Proof: publishing with `-p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true` still left **exactly those three files outside the bundle**. Everything else — 194 managed assemblies and 13 runtime dylibs — collapsed into one apphost.

Three further blockers:

- **A library cannot be single-filed at all.** `PublishSingleFile` requires `OutputType=Exe`, so it never applies to the `lib-osx-arm64` drop.
- **ILMerge / ILRepack would break Avalonia.** `avares://` resource URIs are keyed by *assembly name*, and the XAML compiler emits per-assembly loaders. Merging collapses assembly identity and the icon/XAML lookups fail at runtime.
- **Costura.Fody** — which this repo already uses in `SystemInfoLib` — embeds *managed* dependencies as resources, but its native-library support (`Unmanaged32Assemblies` / `Unmanaged64Assemblies`) is Windows-centric and does not solve the `.dylib` problem.

### What is achievable — measured

| Build | Files | Size | Signing needed | Notes |
|---|---|---|---|---|
| `osx-arm64` self-contained | 216 | 101.7 MB | yes | baseline |
| `osx-arm64-single` single-file + compressed | **4** | 54 MB | yes | 194 dlls + 13 dylibs → one 36 MB apphost |
| `osx-arm64-trim` single-file + compressed + trimmed | **4** | **31 MB** | yes | apphost 36.2 → 12.7 MB |
| `osx-arm64-slim` framework-dependent, no apphost | 33 | **25.8 MB** | **no** | still the smallest |

Two things worth noticing:

1. **The slim build (25.8 MB) is smaller than the trimmed single-file build (31 MB)** — because it doesn't bundle the .NET runtime at all. If *size* is the goal, slim already wins. Single-file only wins on *file count*.
2. After trimming, **`libSkiaSharp.dylib` (14.7 MB) is larger than the entire application** (12.7 MB). Skia is the floor for any Avalonia deployment; no packaging trick gets under it.

### Two caveats on the trimmed build

- **Unverified, and trimming failures are runtime failures, not build failures.** Avalonia resolves controls and XAML reflectively; the trimmer can remove types that only reflection reaches. It built clean here, but "builds clean" proves nothing about a trimmed Avalonia app. Do not ship it without running it on a Mac.
- **Single-file breaks the probe's own diagnostic.** The compiler emitted `IL3000` at `Program.cs:261`: `Assembly.Location` returns an empty string inside a single-file bundle, so the probe's "Notifier assembly : …" header line — the thing that proves *which* build ran — would print blank. `AppContext.BaseDirectory` is the fix if single-file is ever adopted.

### Recommendation

Stay with **`osx-arm64-slim`**: smallest, no code signing, no trimming risk, and it keeps the probe's diagnostics working. Reach for single-file only if one-file distribution is a hard requirement — and if so, use the untrimmed 54 MB variant until the trimmed one has been validated on real hardware.

---

## Sources

- [Apple Silicon: unclear that published binaries need to be signed — dotnet/runtime #48387](https://github.com/dotnet/runtime/issues/48387)
- [Running .NET single-file binary on M1 causes app to be "killed" — dotnet/runtime #79267](https://github.com/dotnet/runtime/issues/79267)
- [Support macOS ad-hoc signing on all platforms — dotnet/sdk #34917](https://github.com/dotnet/sdk/issues/34917)
- [Can osx-arm64 be published under a Windows x64 machine? — dotnet/runtime #66574](https://github.com/dotnet/runtime/discussions/66574)

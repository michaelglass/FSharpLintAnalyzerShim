# Changelog

## Unreleased

## 0.8.0-alpha.1 - 2026-12-26

- feat: a key of `fsharplint.json` that matches no FSharpLint rule or setting is now reported as an `FL0000` warning (`FSharpLint.UnboundConfigKey`) naming the key and the file. FSharpLint ignores such a key without a word, so a misspelled rule, or rules wrapped in a group (`"typography": { "enabled": true, "config": { … } }`), never ran and the lint looked clean. A config with such keys now gives findings until they are fixed. Keys starting with `_`, such as `_comment`, are treated as annotations.
- feat: the first file a process lints logs one line to stderr with the version, commit and path of the `FSharpLint.Core` in use, since an analyzer host can bundle a copy of its own.

## 0.7.0-alpha.1 - 2026-12-21

- fix: a `fsharplint.json` added nearer a file is now used by a long-running analyzer host. The shim cached which config each directory resolved to, so a new config between a file and the one it first found was never discovered. The walk up from each file now runs on every lint (one `File.Exists` per ancestor directory), and each parsed config is cached by its file's path and the SHA-256 of its bytes, so it is re-parsed only when those bytes change. A malformed config, once fixed, stops reporting `FSharpLint.ConfigError` without a restart.
- fix: an `ignoreFiles` `**` segment now matches zero or more directories, so `**/obj/**/*.fs` also ignores `obj/Debug/net10.0/X.fs`. It used to match exactly one directory. The fix is in the bundled `FSharpLint.Core` fork; `*` still matches within a single segment.

## 0.6.0-alpha.1 - 2026-10-19

- fix: files listed in `ignoreFiles` are no longer linted. FSharpLint applies `ignoreFiles` only when it lints a whole project itself; the shim lints one file at a time through `lintParsedFile`, which never checks it, so every ignored file (a generated one, typically) was reported anyway. The shim now asks FSharpLint's own matcher (`IgnoreFiles.shouldFileBeIgnored`) before linting a file.
- fix: an edit to `fsharplint.json` is now seen by a long-running analyzer host. The parsed config was cached per directory for the life of the process, so a daemon kept linting with the settings it first read, while a host that keys its result cache on the config file stored those results under the new settings. Each cached config now remembers the text it was parsed from and is re-read when the file changes or is deleted.
- fix: the package project now builds with `TreatWarningsAsErrors` and `GenerateDocumentationFile`, and references `Microsoft.SourceLink.GitHub` 10.0.303, so the published package links its symbols to the source on GitHub. The package's bundled dependencies now leave out runtime-specific (`runtimes/<rid>/…`) copies explicitly. NuGet already dropped the one such copy, a Windows build of `System.Security.Cryptography.Pkcs`, with warning NU5118, so the package contents are unchanged.
- deps: build tooling fsprojlint 0.10.0-alpha.20 → 0.10.0-alpha.21 (it now lints the root package project) and fssemantictagger 0.14.0-alpha.20 → 0.14.0-alpha.22.
- docs: add `docs/index.md`, kept in step with the README by SyncDocs (the intro, build and run, configuration and suppression, and development sections), plus links to the other docs pages. With a docs target in place, the local tool syncdocs goes 0.13.0-alpha.4 → 0.13.0-alpha.8, whose `check` requires one.
- deps: build tooling fssemantictagger 0.14.0-alpha.20, fsprojlint 0.10.0-alpha.20, RefStamp 0.1.0-alpha.4.
- chore: bump local dev-tool coverageratchet 0.15.0-alpha.19 → 0.15.0-alpha.20. `coverageratchet loosen` (`mise run coverage-loosen`) now lowers only the floors of files that fail, and only the failing number; it no longer tightens or removes a passing file's override.
- chore: bump local dev-tool coverageratchet 0.15.0-alpha.12 → 0.15.0-alpha.19. The coverage reader now measures every `.fs`/`.cs`/`.vb` source and recognises test code by directory rather than by a "Test" file name.

## 0.5.0-alpha.1 - 2026-09-29

- fix(security): the bundled `FSharpLint.Core`'s `System.Security.Cryptography.Xml` goes
  9.0.0 → 10.0.10 (GHSA-37gx-xxp4-5rgx, High). The fork now pins the patched version itself
  instead of suppressing NU1903.
- chore: the bundled `FSharpLint.Core` fork is now based on upstream FSharpLint v0.27.0, which
  fixes a hint false positive on interpolated strings without `sprintf`.
- chore: bump local dev-tool fssemantictagger 0.14.0-alpha.4 → 0.14.0-alpha.12. The release tagger now reads a `feat!:` / `BREAKING CHANGE:` entry in `## Unreleased` as a floor the API diff cannot lower, so a declared breaking change can no longer ship as a patch or minor.

## 0.4.0-alpha.2 - 2026-09-20

- fix(security): the bundled FSharpLint fork now builds with `Microsoft.SourceLink.GitHub`
  10.0.303 (was 8.0.0), which uses the patched `Microsoft.Build.Tasks.Git` for
  CVE-2026-62900 (GHSA-23fw-v26w-5fgq). The fork is consumed from its remote branch rather
  than a local path.

## 0.4.0-alpha.1 - 2026-08-30

- perf: update the bundled `FSharpLint.Core` fork to avoid building AST breadcrumbs
  for every node in `UselessBinding` and extracting expression source for
  non-wildcard bindings in `FavourIgnoreOverLetWild`. On the 16k-line regression
  fixture, the two isolated hot paths fall from 138 MB to 36 MB allocated and
  from 908 ms to 58 ms respectively; the existing whole-file lint benchmark is
  back below its unchanged 250 ms ceiling.

## 0.3.0-alpha.8 - 2026-08-17

- chore: bump local dev-tools — coverageratchet 0.15.0-alpha.8 → 0.15.0-alpha.10, syncdocs 0.13.0-alpha.2 → 0.13.0-alpha.3, fsprojlint 0.10.0-alpha.11 → 0.10.0-alpha.13, fsdocs-tool 21.0.0 → 22.1.0.
- deps: bump `Microsoft.Testing.Extensions.CodeCoverage` 18.8.0 → 18.9.0; forward-pin `System.Security.Cryptography.Xml` 10.0.9 → 10.0.10 via repo-root `Directory.Build.props` (10.0.9 gained new High-severity advisories: GHSA-23rf-6693-g89p, -8q5v-6pqq-x66h, -cvvh-rhrc-wg4q, -g8r8-53c2-pm3f, -mmjf-rqrv-855v). Clears the advisory on the shim's own projects; the bundled `FSharpLint.Core` git-dep still pins 10.0.9 via its own CPM (needs an upstream bump).
- chore: adopt the RefStamp ref-stamp guard via repo-root `Directory.Build.props` (`PrivateAssets="all"`; build/test-inert) to satisfy fsprojlint 0.10.0-alpha.13's "local packs are ref-stamped" check.

## 0.3.0-alpha.7 - 2026-07-02

- fix: no more `FSharpLint.InternalError` ("ProjectOptions are not available" / NRE) when the analyzer host supplies **TransparentCompiler** check results (fshw does). Root cause was in the bundled `FSharpLint.Core`'s two-phase `ProjectOptions` lazy — `FSharpProjectContext.get_ProjectOptions()` throws by design under TransparentCompiler, and rules using the library heuristics (`AsynchronousFunctionNames` & co.) force that lazy. Fixed at source on `michaelglass/FSharpLint` `perf/two-phase-lint-api` (`0901c230`: degrade to `None` so heuristics fall back to `Unlikely`); the shim re-pins the Paket commit and adds a TransparentCompiler regression test. Notably this fired on files that fall back to FSharpLint's *default* config (which enables those rules) — e.g. NuGet-injected compile items like xunit.v3's `_content/DefaultRunnerReporters.fs`, where per-file config discovery finds no repo `fsharplint.json`.

## 0.3.0-alpha.6 - 2026-06-25

- security: bump the **bundled** `FSharpLint.Core`'s transitive `System.Security.Cryptography.Xml` 9.0.0 → 10.0.9 (GHSA-37gx-xxp4-5rgx, High). The shim's own projects already pinned 10.0.9 via repo-root `Directory.Build.props` (alpha.3/alpha.5), but `FSharpLint.Core` — pulled as a Paket git-dependency `ProjectReference` — sits under the fork's own `Directory.Build.props`, which shadows the repo-root override (MSBuild uses the nearest `Directory.Build.props` walking up, not a merge). So the bundled copy still resolved 9.0.0 and was merely NU1903-suppressed. Fixed at source on `michaelglass/FSharpLint` `perf/two-phase-lint-api` (CPM `PackageVersion` + net10-scoped `PackageReference`, dropping the NU1903 suppression); the shim re-pins the Paket commit so the bundled `FSharpLint.Core` now resolves 10.0.9 with zero 9.0.0 in the restore graph.

## 0.3.0-alpha.5 - 2026-06-24

- Bump `FSharp.Analyzers.SDK` 0.36.0 → 0.37.2 (now ships FCS 43.12.201, on the same 43.12 line the shim is built against — **resolves the `FL0000` host-incompatibility caveat** from 0.3.0-alpha.4), `FSharp.Core` 10.1.204 → 10.1.301, `System.Security.Cryptography.Xml` 10.0.8 → 10.0.9.

## 0.3.0-alpha.4 - 2026-06-12

- feat: emit a single `FL0000` Warning (`FSharpLint.HostIncompatible`) naming both
  FCS versions when the analyzer host's FCS minor version differs from the line the
  shim is built against, instead of crashing with a `TypeLoadException` /
  `MissingMethodException` deep inside linting. `fsharp-analyzers` 0.36.0 ships FCS
  43.10.101 while the shim is built against 43.12.204, so loading the shim directly
  into that host surfaces this diagnostic and produces no lint results for the run;
  run it under an analyzer host on the FCS 43.12 line. Documented in the README
  "Host compatibility" section.
- feat: surface a malformed `fsharplint.json` as an `FL0000` Warning
  (`FSharpLint.ConfigError`) naming the file and the parse error, then lint with
  FSharpLint's default configuration instead of failing the whole file with an
  Info-severity message that buried the raw exception and never named the config.
  The diagnostic is cached per directory.
- fix: report internal lint failures and recovered lint exceptions as `Warning`
  rather than `Info` so CI analyzer hosts (which suppress `Info`/`Hint`) no longer
  silently hide a degraded or failed lint run.
- chore: bump local tools — coverageratchet 0.15.0-alpha.8, fssemantictagger
  0.13.0-alpha.13, fsprojlint 0.10.0-alpha.9.

## 0.3.0-alpha.3 - 2026-05-28

- security: pin transitive `System.Security.Cryptography.Xml` to 10.0.8 (9.0.0 has GHSA-37gx-xxp4-5rgx, High severity) via repo-root `Directory.Build.props`.
- Bump `FSharp.Compiler.Service` 43.12.202 → 43.12.204 and the coupled `FSharp.Core` 10.1.202 → 10.1.204 (both stay inside the 10.1.* pin).

## 0.3.0-alpha.2 - 2026-05-28

- Bump `Microsoft.Testing.Extensions.CodeCoverage` 18.6.2 → 18.7.0.
  Other external deps held: FSharp.Compiler.Service stays at 43.12.202 and
  FSharp.Core at 10.1.202 to remain binary-compatible with analyzer hosts
  (fshw pins FCS 43.12.202) and FSharpLint.Core's central pin; FSharp.Analyzers.SDK
  stays at 0.36.0. No YamlDotNet dependency exists (this FSharpLint branch uses
  JSON config).
- Config lookup: cache the resolved `ConfigurationParam` on every directory
  along the walk path, not just the starting directory. With N source
  directories sharing one root `fsharplint.json`, each lookup now short-
  circuits on the first cache hit rather than re-walking to the root.

## v0.2.0-alpha.2

- **Migrate to FSharp.Compiler.Service 43.12.202** (was 43.10.101).
  Required to avoid `MissingMethodException: LetOrUse.get_isBang()` when
  hosted by analyzer runners built against FCS 43.12 (the current Ionide /
  fshw stack). Shim fsproj now pins FCS 43.12.202 explicitly, overriding
  the SDK 0.36.0 transitive pin at 43.10.101. FSharp.Core bumped to 10.1.202
  to match.
- Add LICENSE file (MIT)
- Wire up fsprojlint linting in mise.toml
- Update NuGet dependencies to latest versions
- Bump internal tool versions (coverageratchet, syncdocs, fssemantictagger, fsprojlint) across multiple rounds

## v0.2.0-alpha.1

- Make package publishable to NuGet with bundled dependencies and release workflow
- Add coverage support: CodeCoverage package, coverage-ratchet config, updated mise.toml
- Fix release workflow: set `no-build-pack=false` for BundleDeps target

## v0.1.0-alpha.1

- Initial implementation: all 97 FSharpLint rules exposed as an FSharp.Analyzers.SDK analyzer
- Add fantomas formatting, linting, and CI
- Document rule suppression and add Numpsy attribution
- Add integration tests for fsharplint suppression directives
- Add paket to CI and suppress NU1608 warnings in test project
- Adopt reusable build workflow from MichaelsWackyFsPackageTools
- Add NuGet Trusted Publishing setup
- Enable paket-restore in CI workflow
- Fix: lint FL0065 in tests (`x = []` -> `List.isEmpty`)
- Fix mise.toml release tasks to match fssemantictagger CLI syntax

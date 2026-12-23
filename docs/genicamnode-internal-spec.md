# Spec: GenICamNode leaves the public API

Issue #22, level standard, type change, zone genicam. Written on 2026-12-17 against `main` at
`4fd2d03`, before any change. `NON VÉRIFIÉ` marks what was not checked.

## Decision already taken

alex, 2026-12-17: remove `GenICam.GenICamNode` from the public API by making it `internal`,
with a changelog line, rather than making it reachable. The accessors keep their #20
behaviour (they throw `AravisException` on a `GError`); the tests keep reaching the class
through `InternalsVisibleTo`.

## Premises checked on `4fd2d03`

- `GenICamNode` is `public` (`AravisSharp/GenICam/GenICamNode.cs:15`) and its only
  constructor is `internal` (`:34`), as in v0.8.36 (`git show v0.8.36:…`, lines 10 and 22).
- Nothing in the library constructs it: `new GenICamNode` appears only in the test project
  (`ConcurrencyTests`, `ErrorInfoTests`, `HandleLifetimeTests`). No public member returns,
  takes or exposes one; `NodeMap.GetNode` returns a `FeatureInfo`.
- `AravisSharp.Examples`, `docs/COMPREHENSIVE_API.md`, `docs/FEATURE_BROWSER_GUIDE.md` and
  the other guides never use it. It is named only in file trees (`README.md:211`,
  `CLAUDE.md:71`, `docs/PROJECT_SUMMARY.md:51`, `AravisSharp/GenICam/README.md:61`), in a
  `<see cref>` of the public doc comment of `Camera` (`AravisSharp/Camera.cs:13`), in the
  `[Unreleased]` changelog (#7, #20, thread safety) and in past specs under `docs/`.
- `GenICamNodeType` (`GenICamNode.cs:207`) is public and used only by
  `GenICamNode.NodeType`, which is always `Unknown` (`DetermineNodeType` is a stub, `:171`).
  Nothing reads `NodeType`, tests included. The public enum `FeatureType`
  (`AravisSharp/GenICam/FeatureAccessMode.cs:30`), returned by `NodeMap.GetFeatureDetails`,
  already carries a feature's type. Once `GenICamNode` is internal, `GenICamNodeType` is a
  public type that no public member uses.
- The repository has no public API baseline (no `PublicAPI.*.txt`, no package validation):
  the change is checked by a reflection test.
- Binary compatibility: an assembly compiled against v0.8.36 that names the type (a
  `typeof(GenICamNode)`, a parameter of its own) would fail to load it. No such code can hold
  an instance; the changelog states the removal under *Removed*.

## Acceptance criteria

| # | Must happen | Must NOT happen |
|---|---|---|
| AC-1 | `AravisSharp.GenICam.GenICamNode` is not visible outside the assembly (`Type.IsVisible` false) | the class keeps a public path from outside |
| AC-2 | `AravisSharp.GenICam.GenICamNodeType` is not visible outside the assembly (deleted or internal, gate 1 question 1) | a public type that no public member uses |
| AC-3 | The accessors keep the #7 and #20 behaviour: the existing tests of `ConcurrencyTests`, `ErrorInfoTests` and `HandleLifetimeTests` pass unchanged | any test rewritten to fit |
| AC-4 | `CHANGELOG.md` has a *Removed* line for #22 (wording, gate 1 question 2) | — |
| AC-5 | No public doc comment points at `GenICamNode` (`Camera.cs:13`); file trees mark it internal | a `cref` to an internal type in public docs |
| AC-6 | Whole suite green on net8.0 and net10.0; CI green on the branch | — |

## Plan

1. Red: `PublicSurfaceTests`, finding each of the two types by name in the AravisSharp
   assembly and asserting it is absent or not visible. It compiles and fails on `4fd2d03`.
2. Green: `internal sealed class GenICamNode`; `GenICamNodeType` per question 1.
3. Docs: `Camera.cs` remark, the four file trees, `AravisSharp.Tests/README.md` (new file, test
   count), `CHANGELOG.md` per question 2.
4. Whole suite on both TFMs, reviews (OCR, `ecc:csharp-reviewer`, devil's advocate), CI.

`sealed`: an internal class with no subclass. Behaviour is unchanged.

## Gate 1 questions

1. **`GenICamNodeType`.** (a, recommended) Delete it, with `NodeType` and the
   `DetermineNodeType` stub: always `Unknown`, read by nothing, and duplicated by the public
   `FeatureType`. (b) Make it internal and keep the stub.
2. **Changelog.** (a, recommended) One *Removed* line for #22, and drop `GenICamNode` from
   the `[Unreleased]` lines of #7, #20 and thread safety, which would otherwise describe in
   the same release a type that is no longer public. (b) Keep those lines and only add the
   *Removed* line.

## Gate 1 (alex, 2026-12-17)

Spec and plan approved. Question 1: (a), `GenICamNodeType`, `NodeType` and
`DetermineNodeType` are deleted. Question 2: (a), one *Removed* line for #22, and
`GenICamNode` dropped from the `[Unreleased]` lines of #7, #20 and thread safety.

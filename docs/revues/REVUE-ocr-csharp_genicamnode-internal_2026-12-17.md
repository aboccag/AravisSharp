# OCR review (delegation mode), #22 GenICamNode internal, 17.12.2026

Range `4fd2d03` to `2bf225d`, branch `claude/fix-22-genicamnode-internal-06d3f1`. OCR
selected 3 reviewable files (`PublicSurfaceTests.cs`, `Camera.cs`, `GenICamNode.cs`; the 7
Markdown files are out of its scope) and gave the default checklist (correctness, security,
performance, maintainability, test coverage). The review itself was done by the host agent on
the `+` lines.

## Findings

- High: none.
- Medium, fixed:
  - `PublicSurfaceTests` looked both types up by name and asserted `type?.IsVisible ?? false`
    is false: a typo in a name, or the wrong namespace, made `GetType` return `null` and the
    test pass without checking anything. Now `GenICamNode` is checked through
    `typeof(GenICamNode)` (reachable through `InternalsVisibleTo`; a rename fails to compile),
    and the deletion of `GenICamNodeType` is asserted with `Assert.Null`, next to an
    `Assert.NotNull` on `AravisSharp.GenICam.FeatureType` that proves the lookup resolves
    names in that namespace and assembly.
- Low (notes, not fixed): the reflowed remark of `Camera` leaves a short line.

Removing `GC.SuppressFinalize` from `GenICamNode.Dispose` is safe: the class is sealed and
declares no finalizer, so the call did nothing.

# C# review (`ecc:csharp-reviewer`), 17.12.2026

Fresh agent, range `4fd2d03...2bf225d`. Verdict: AC-1 to AC-6 and the gate 1 decisions met;
no High or Medium. Build 0 errors; whole suite on a copy, net8.0 and net10.0: 695 passed,
0 failed, 20 skipped of 715 each. Low remarks:

1. The run/skip line of `AravisSharp.Tests/README.md` was not updated for the 2 new tests
   (which never skip). Fixed: 389/18 in Debug, 391/16 in Release. Its figures were already
   5 short of the total before #22 (387 + 18 = 405 against 410); not explained here.
2. `GC.SuppressFinalize` left `Dispose()` outside the spec's wording. Kept: the class is
   sealed and declares no finalizer (nor did it at `4fd2d03` or v0.8.36), so the call did
   nothing; stated in the commit message.

# Devil's advocate reading, 17.12.2026

Fresh agent (Opus), range `4fd2d03...2bf225d` plus the uncommitted OCR fix. No blocking
objection.

- Should fix, done: the committed test passed on a misspelled name (mutation: class public
  again and `GenIcamNode` in the data, test green). The OCR fix closes it; the agent also
  showed a public `GenICamNodeType` re-added in namespace `AravisSharp` still passed, so the
  test now also asserts that no exported type is named `GenICamNode` or `GenICamNodeType`.
- Should fix, done: the *Removed* line for #22 starts with **Breaking** for code that names
  either type (a compile error; an assembly built against 0.8.36 fails when it loads the
  type). `GenICamNodeType` was a public enum any user could name.
- Note, done: the line keeps a link to the unreleased #7 and #20 changes to the class.
- Notes, not changed: the XML doc of the internal class is still emitted in
  `AravisSharp.xml` (compiler behaviour for every internal member; IntelliSense ignores it);
  no API baseline (package validation against 0.8.36) exists to catch a removal
  mechanically, a possible follow-up issue. The agent's first net8.0 run had 9 transient
  `GigEStreamTests` failures (57/57 on rerun; NON VÉRIFIÉ cause, likely a concurrent use of
  the GigE simulator); the host's full runs had none.

# Suite after the review fixes, 23.12.2026

`dotnet test AravisSharp.Tests/` in the worktree, Fake camera only: net8.0 and net10.0 each
695 passed, 0 failed, 20 skipped of 715.

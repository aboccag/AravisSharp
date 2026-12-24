# Spec: remove the `g_object_set_*` / `g_object_get_*` shims

Issue #36, type change, zone interop. Written on 2026-12-23 against `main` at `81bbaa0`, before
any code change.

## Decision already taken

alex, 2026-12-23: remove the six `[Obsolete]` methods of `GLibNative` before 0.8.36.1. This
reverses question 3 of `docs/gobject-property-checks-spec.md` (#14), whose premise was wrong: it
took an earlier build for the published 0.8.36.

## Premises checked on `81bbaa0`

- The published 0.8.36 (`96eaedb`) contains none of the six: read in its source, and by
  reflection on the package downloaded from nuget.org (#35). `v0.1.0` declares them; it was
  never published on nuget.org.
- Nothing calls them but `AravisSharp.Tests/GObjectPropertyTests.cs`: no use in the library, the
  examples or the package smoke test.
- They are managed methods (`GLibNative.cs`, from the comment "v0.8.36 entry points" to
  "Helper methods"), with two private members of their own: `LegacyPropertyShimMessage` and
  `LegacyEnumType`.
- `SetBoolProperty` and `GetBoolProperty` (internal) are called only by the shims and by tests.
  `GTypeBoolean`, `g_value_set_boolean` and `g_value_get_boolean` (private) serve only them.
- `Stream.cs:338` (XML documentation of `ConfigureGigEDefaults`) says 0.8.36 set the initial
  packet timeout to 1 s. `v0.1.0` did; 0.8.36 sets 1 ms.

## Acceptance criteria

| # | Must happen | Must NOT happen |
|---|---|---|
| AC-1 | None of the six methods exists in the assembly, public or not | a call site left behind |
| AC-2 | The int, uint and enum helpers used by `Stream` are untouched; their tests pass unchanged | a test of a kept helper rewritten or removed |
| AC-3 | No comment, XML documentation or changelog entry attributes the shims or the 1 s timeout to 0.8.36 | past specs and reviews rewritten |
| AC-4 | The rest of the public surface is identical | another public member changed |
| AC-5 | Whole suite green on net8.0 and net10.0; CI green on the branch | |

## Plan

1. Red: a reflection test asserts that the six names are absent; it fails on `81bbaa0`.
2. Green: delete the shims and their two private members, and the shim tests
   (`LegacyShims_*`, `LegacyShim_*`, `LegacyGObjectAccessors_*`), which have no subject left.
3. Bool helpers, per question 1.
4. Documentation: `Stream.cs:338`, the `GLibNative` changelog entry, and a dated addendum in
   `docs/gobject-property-checks-spec.md` that points here.
5. Public surface compared before and after by reflection (AC-4), whole suite, reviews, CI.

Integration after #33, whose branch edits the same changelog entry.

## Gate 1 questions

1. **Boolean helpers.** (a, recommended) Delete `SetBoolProperty`, `GetBoolProperty` and their
   three private members with their tests: no caller is left, and `Stream` has no boolean
   property to set. (b) Keep them, tested but unused.
2. **Level.** The zone is critical, so the profile gives *complete*: council, silent-failure and
   test reviews, red team. (a, recommended) *Standard*: the change only deletes managed methods
   that no code calls and no published version contains; no native declaration in use, handle or
   lifetime is touched. (b) *Complete*.

## Gate 1 (alex, 2026-12-23)

Spec and plan approved, level standard. Question 1: (a), the boolean helpers and their three
private members are deleted. Question 2: (a), standard.

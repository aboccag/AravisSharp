# Spec: GenICamNode read accessors and the GError

Issue #20, level standard, type change, zone genicam. Written on 2026-11-19 against `main`
at `fbc62eb`, before any change. `NON VÉRIFIÉ` marks what was not checked.

## Premises checked on `fbc62eb`

- `GenICamNode.IsAvailable`, `IsImplemented`, `IsLocked` and `GetValueAsString`
  (`AravisSharp/GenICam/GenICamNode.cs:60-114`) pass a `GError` pointer to Aravis and then
  only clear it (`GLibNative.ClearError`): a native error becomes `false`, `null`, or for `GetValueAsString` on an integer, float or boolean node a meaningless string that Aravis still formats (`arvgcfeaturenode.c:543-555`).
  `SetValueFromString` on the same class throws through `AravisException.TakeGError`
  (`:116-132`), with the domain and code that #10 added.
- **No user of the library can reach these members.** The constructor of `GenICamNode` is
  internal, in v0.8.36 already (`git show v0.8.36:AravisSharp/GenICam/GenICamNode.cs`, line
  22) and today (`:34`), and no public member of the library returns a `GenICamNode`:
  `NodeMap.GetNode` returns a `FeatureInfo`. The class is public, but only the test project
  constructs it, through `InternalsVisibleTo`. The behaviour change therefore breaks no
  caller.
- Measured on the Fake camera with a throw-away probe over its 25 features: Aravis sets a
  real `GError` in `arv_gc_feature_node_get_value_as_string` for the three command nodes
  (`AcquisitionStart`, `AcquisitionStop`, `TriggerSoftware`: `arv-gc-error-quark`, code 11,
  "Don't know how to set value from string"). `arv_gc_feature_node_is_available`,
  `_is_implemented` and `_is_locked` set no error on any of the 25 features: an error of
  these three cannot be provoked on the Fake camera.
- `FeatureDetails.FromNode` calls the same four functions and also clears their errors
  (`AravisSharp/GenICam/FeatureDetails.cs:79-97`). That path is public
  (`NodeMap.GetFeatureDetails`) and its behaviour was decided in #10: feature metadata is
  optional, an Aravis error leaves the field unset. Out of scope here.
- `ErrorInfoTests` already builds a `GenICamNode` on the Fake camera and checks the domain
  and code of a real `GError` from `SetValueFromString`
  (`AravisSharp.Tests/ErrorInfoTests.cs:86-110`), and has a helper that creates a `GError`
  with `g_error_new_literal` (`:130-150`).

## Acceptance criteria

| # | Must happen | Must NOT happen |
|---|---|---|
| AC-1 | Each accessor decided at gate 1 (question 1) throws `AravisException` with the domain and code of the native `GError`, through `AravisException.TakeGError`, like `SetValueFromString`; the `GError` is freed exactly once. | A `GError` leaked or freed twice; an error turned into `false` or `null`. |
| AC-2 | `GetValueAsString` on a command node of the Fake camera throws `AravisException` with domain `arv-gc-error-quark` and code 11: a test with a real `GError`, red against `main` first. | A test with a synthetic error only. |
| AC-3 | The accessors still return the value when Aravis sets no error: `GetValueAsString` on `Width`, and the three `Is*` on an ordinary feature. | A regression on the normal path. |
| AC-4 | Disposal is still checked first: `ObjectDisposedException` after the node or its camera is disposed. `LeaseCoverageTests` still passes. | — |
| AC-5 | XML docs of the changed accessors name the exception; changelog entry, saying that no public member returns a `GenICamNode` in v0.8.36. | — |
| AC-6 | The whole suite passes on the Fake camera, net8.0 and net10.0. No change to `aravis/` or to the P/Invoke declarations. | — |

## Open questions (gate 1)

1. **Which accessors throw.**
   - (a) All four, through one shared check. Get and set agree, and an `IsAvailable` that
     could not be evaluated no longer looks like "not available". For the three `Is*` the
     error path cannot be tested with a real `GError` on the Fake camera (see the
     premises): it is the same shared check as `GetValueAsString`, which is tested.
   - (b) `GetValueAsString` only, the one whose error is real and testable. The three `Is*`
     keep answering `false` on an error.

   Recommendation: (a).
2. **`GenICamNode` cannot be obtained through the public API.** This issue only fixes its
   accessors. Whether the class should be made reachable (for example a `NodeMap` method
   returning a node) or removed from the public surface is a separate decision.
   (a) Open a follow-up issue for it. (b) Leave it.
   Recommendation: (a): a public class nobody can construct is either missing a factory or
   should not be public.

## Gate 1 decision

2026-11-19, alex: 1a and 2a. The four accessors throw through one shared check; the
reachability of `GenICamNode` is issue #22.

## Plan

1. Red tests in `ErrorInfoTests`: `GetValueAsString` on `AcquisitionStart` (domain and
   code), and the normal path of the four accessors.
2. The shared check and the accessors decided; XML docs; changelog.
3. Whole suite on the Fake camera, net8.0 and net10.0.
4. Reviews: OCR and `ecc:csharp-reviewer`.
5. Hardware: `ErrorInfoTests` and `HandleLifetimeTests` on one real camera (the node
   accessors on real GenICam data).
6. Merge `--no-ff` with `Closes #20`.

## Reviews

16.12.2026, on `526341f` (rebased on `a74687e`). OCR (delegation mode, range `a74687e..HEAD`;
retained `GenICamNode.cs` and `ErrorInfoTests.cs`, excluded `CHANGELOG.md` and this spec,
read by hand) and `ecc:csharp-reviewer`: no Critical or High finding. Both checked that each
`GError` is freed exactly once and that the new test is red on the base code.

Applied:
- Medium (C#): `AravisSharp.Tests/README.md` did not list the two new tests (20 and 407).
- Low (OCR, C#): the accessors relied on locals being zeroed (`out IntPtr error`) and had no
  `finally`. They now set `IntPtr error = IntPtr.Zero` and free it in a `finally`, like
  `Camera` and `Device`; the check is named `CheckError`, as there.
- Low (C#): on a failed read of an integer, float or boolean node, Aravis 0.8.36 sets the
  `GError` and still returns a formatted string (`arvgcfeaturenode.c:543-555`): the old code
  returned a meaningless value, not only `null`. Changelog and problem statement corrected;
  `<returns>` of `GetValueAsString` added.

Not applied:
- Low (OCR): the test pins code 11 (`ARV_GC_ERROR_SET_FROM_STRING_UNDEFINED`), the code Aravis
  0.8.36 uses for the getter too. AC-2 asks for the exact code; re-check on an Aravis upgrade.
- Low (OCR, C#): no error-path test of the three `Is*`; the Fake camera has no `pIs*`
  condition, so they return their constant early. Accepted at gate 1 (1a).
- Low (C#): `CheckError` now exists in `Camera`, `Device` and `GenICamNode` with the same body.
  Moving it to `AravisException` is a refactoring outside #20.

## Verification

16.12.2026, Debug, Fake camera, system libaravis 0.8.36.
- Whole suite at `526341f`: net8.0 and net10.0, 496 passed, 0 failed, 19 skipped each.
- Whole suite after the review fixes: same counts.
- Hardware, after the review fixes: `ErrorInfoTests` and `HandleLifetimeTests` on the Cognex
  CIC-300 21398719 (GigE, a Cognex-branded Basler), `ARAVIS_TEST_DEVICE_ID` set: 33 passed,
  0 failed, 0 skipped on net8.0 and on net10.0.
- Not checked: the Basler and Opto Engineering cameras, not discovered that day; a real
  `GError` from the three `Is*`.

## Devil's advocate

16.12.2026, independent reading of `1c5a7a8`: favourable. Its whole-suite run on HEAD
reproduced 496 passed, 0 failed, 19 skipped per framework, and the red of the new test on
the base code. Acted on:
- The issue asks for a real-`GError` test of each changed accessor; only `GetValueAsString`
  has one, as decided at gate 1 (1a). Stated on the issue and in the merge commit. A custom
  fake-camera XML (`arv_set_fake_camera_genicam_filename`) with a failing `pIs*` might give
  the three `Is*` a real `GError`: not tried.
- The changelog entry changes released members: moved from Fixed to Changed.

Not acted on: the tests README table omits several classes and its totals (405, 387 run)
were already wrong on main, independently of #20; `FeatureDetails.FromNode` still drops the
same `GError`s (out of scope, #10 decision).

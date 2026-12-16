# Review: C# of #24, the image view and pixel conversions

Issue #24, level complet. Spec: `docs/imaging-seam-spec.md`. Red team: `REDTEAM_imaging-seam_2026-12-16.md`.

## Pass 1 (2026-12-16, diff `8ed9306...1aaaaba`)

Reviewers, all on the most capable model, read-only, given the spec, the diff and the question
only:
- language reviewer `ecc:csharp-reviewer` ("is this code robust and safe?");
- silent failure hunter `ecc:silent-failure-hunter`;
- test analyst `ecc:pr-test-analyzer` (mutations run in a scratchpad copy);
- OCR (`open-code-review`), run by the implementer: 11 files retained, none excluded, no High
  or Medium.

Orchestrator's own run on `1aaaaba`: `dotnet test AravisSharp.Tests/`, 627 passed, 19 skipped,
0 failed on net8.0 and on net10.0 (baseline `8ed9306`: 496 / 19 / 0).

| # | Severity | Source | Finding | Disposition |
|---|---|---|---|---|
| R1 | High | red team RT-1 | Part 0's size is not bounded by the buffer: USB3 GenDC (`arvuvstream.c:252`, `:328`), GigE multipart (`arvgvstream.c:504-520`). The view can run past native memory. Checked in the Aravis source by the orchestrator. | Fix round 1, item 1 |
| R2 | Medium | C# reviewer, silent failure hunter | No payload-type or part-data-type check before the image getters: a JPEG or non-image part gives criticals and a misleading error, or a plausible wrong image from stale part metadata. Checked against `arv_buffer_part_is_image` (`arvbuffer.c:36-50`). | Fix round 1, item 2 |
| R3 | Medium | test analyst | The padding passed by `ReadImage` is untested (fake camera never pads): an `xPadding = 0` mutant survives. | Fix round 1, item 3 |
| R4 | Medium | C# reviewer, silent failure hunter | `FromPayload` reports every fault as "too few bytes". | Fix round 1, item 4 |
| R5 | Medium | test analyst | Two mutants of the int.MaxValue stride check survive. | Fix round 1, item 5 |
| R6 | Medium | test analyst | K5 (native reads under one lease) has no behavioural test. | Fix round 1, item 6 |
| R7 | Low | all three | `SaveToPgm` leaves an empty file when the buffer is refused. | Fix round 1, item 7 |
| R8 | Low | silent failure hunter | Implicit fallbacks in the conversion switches (Mono8, RGB8). | Fix round 1, item 8 |
| R9 | Low | C# reviewer | No test for `ReadImage` on a pushed buffer. | Fix round 1, item 9 |
| R10 | Low | test analyst, silent failure hunter | AC-7 test does not require exception tags; Mono saturation and the overlap scope undocumented. | Fix round 1, item 10 |
| R11 | Low | test analyst | K4 order with a short and overlapping destination; payload check in the throwing reader. | Fix round 1, item 11 |
| R12 | Low | C# reviewer | The exports now need libaravis ≥ 0.8.25 (`arv_buffer_get_image_data`). | Fix round 1, item 12 (CHANGELOG) |
| R13 | Low | silent failure hunter | Count Mono samples clamped to 255. | Set aside: documented instead (R10); a counter adds API for a diagnostics path. |

Areas checked with no finding: the lease in `ReadImage` (null check first, one lease, native
calls on `lease.Handle` only, lease returned when the reader throws); the P/Invoke
declarations (`guint` → `uint`, `const void*` → `IntPtr`, `size_t*` → `out UIntPtr`, cdecl);
`long` size arithmetic; `GetRow` bounds; the Bayer kernel against the removed code (CFA table,
rounding, stride); BGR/BGRA swaps against the old `Bgr24`/`Bgra32` decode; `ImageHelper`'s
public signatures and PNG/JPEG colour types; the view cannot escape the callback; no vacuous
test (every Theory has data, no assertion in a catch).

## Pass 2 (2026-12-16, delta `0c12ebd...c0559de`, fix round 1)

`ecc:csharp-reviewer` on the delta, and the red team's pass 2 (see its report). Orchestrator's
run on `2a5ecb3`: 656 passed, 19 skipped, 0 failed on net8.0 and net10.0.

- R1, R2 (in `ReadImage`), R4 to R12: closed (`ReadImageBoundsTests`, `ReadImageRefusalTests`,
  `ImageViewTests`, `ImagingSeamTests`, the RT-1 tests without their Skip).
- R3: partly closed, the padding was tested on `ViewOfPart` only. Fixed in round 2.
- N1, Medium: the exports read the pixel format before checking the payload type (same as red
  team RT-3). Decided by alex in addendum B: the exports keep `NotSupportedException`, checked
  before the pixel format. Fixed in round 2.
- Low: `ForgedBuffer` and the RT tests duplicated the layout constants. Fixed in round 2.
- Red team RT-2 (received size above the allocation, pre-existing): addendum B, residual risk,
  follow-up #28.

## Pass 3 (2026-12-16, delta `0f1da47...f404566`, fix round 2), and the devil's advocate

`ecc:csharp-reviewer` on the delta: R3, N1 and the Low closed. Orchestrator's run on `f404566`:
660 passed, 20 skipped (RT-2), 0 failed on net8.0 and net10.0.

- Medium (reviewer and devil's advocate): the exports' docs promised `InvalidOperationException`
  for a buffer with no part, the code threw `NotSupportedException` after a GLib critical.
  Fixed in round 3 (`a6d45f7`): no part is a refusal reason, `NotSupportedException`, no
  critical.
- Low: no export test on an image payload whose part 0 is not 2D; the CHANGELOG called it
  unchanged; the RT-3 class summary was stale. Fixed in round 3 (`dbdfdb6`, `2b3e413`).

Devil's advocate (fresh agent, whole diff `8ed9306...HEAD`): favourable with conditions. Before
the merge: the docs point above (fixed); CI green (alex: push the branch and open a PR); #25's
text contradicted the alpha decision (comment on #25, 2026-12-16); publishing `docs/revues/`
(alex: publish as is). Follow-ups: public pixel-format constants outside `Native`; a 32-bit
and a BGR conversion for UI toolkits and OpenCvSharp; RT-2 in #28.

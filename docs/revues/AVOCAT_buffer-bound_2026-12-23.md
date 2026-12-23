# Devil's advocate: buffer allocation bound (#28), 23.12.2026

Read: spec and gate 1, issue #28 with its comments, `git diff origin/main...HEAD` at `df2a0af`, the
four review reports, and the Aravis 0.8.36 C source. While this review ran, `origin/main` (#22) was
merged into the branch (`391d469`): it changes no line of `Buffer.cs`, `Native/` or `Utilities/`.
`AravisSharp/...` line numbers below are those of `391d469`.

## Verdict

**Favourable, on one condition: the CI run of the head to be merged is green to the end, package
smoke jobs included (A-1).** I found no defect in the bound. The other findings are Low and can be
fixed or set aside in writing.

## What was run

On scratch copies, fake camera only, `ARAVIS_TEST_DEVICE_ID` unset, `ARAVIS_SOURCE_DIR` set:

| Run | Result |
|---|---|
| `df2a0af`: bound, RedTeam, header, interop pin, lease, ReadImage and imaging seam tests | net8.0 and net10.0: 123 passed, 0 failed, 1 skipped (RT-4) each |
| `391d469`: bound, ReadImage, header, lease and public surface tests | net8.0 and net10.0: 99 passed, 0 failed, 0 skipped each |
| Mutant on `df2a0af`, net8.0: check removed from `ReadImage` | 5 of the 8 bound tests fail, the new export test and the popped-buffer test included |
| RT-4 without its Skip, net8.0 | fails: test host crashed, `GLib-ERROR ... failed to allocate 9223372036854775807 bytes` |

## Findings

### Medium

**A-1. The new GObject calls have never run on Windows or macOS, and CI has never been green on this
branch.** `AravisSharp/Buffer.cs:59-60`, `:90-92`; `.github/package-smoke/Program.cs:58`.
- Evidence: the only completed run (50122434744, on `093a92f`) failed: the osx-arm64 job got no
  runner ("The job was not acquired by Runner of type hosted"). An infrastructure failure, but it
  skipped pack and every package smoke job. The test job runs on Ubuntu only. Run 51450186196 on the
  merged head was still queued at the time of writing.
- Why it matters: the design is fail-closed. If the recorded size did not come back on a platform,
  every popped frame would be refused there, for every user. I have no evidence that it happens.
  The smoke app reads `GetDataSpan()` on popped buffers, so it would detect it.
- Suggestion: do not merge before the smoke jobs of the four runners and the distro images pass.

### Low

**A-2. "Blocks sent again" can be read as ordinary packet resend.** `CHANGELOG.md`, #28 entry.
- Evidence: Aravis ignores a packet whose id was already received (`arvgvstream.c:929-937`), so a
  normal GigE resend is not counted twice. Over-reception needs different packet ids that carry
  overlapping offsets. As written, a user on a lossy network may expect refused frames.
- Suggestion: "blocks sent under different packet ids at one offset are all counted; an ordinary
  packet resend is not".

**A-3. The test README's run and skip counts were not updated.** `AravisSharp.Tests/README.md`,
"Against the fake camera, 389 run and 18 are skipped".
- Evidence: this branch raises the total (420 after the merge) but leaves that sentence as it is on
  `origin/main`. The table was already incomplete there: several test files, `RedTeam/` included,
  have no row, while issue #28 reports 723 tests per framework (704 passed, 19 skipped).
- Suggestion: update or drop the sentence; completing the table is a separate task.

**A-4. Several Low review findings are neither closed nor set aside in writing.**
- Evidence: I found no decision in the spec, the commit message of `df2a0af` or the issue comments
  for: silent-failure L3 (tests pass without libaravis; its report suggests a follow-up), the optional
  `finally` part of L4, C# I1 and I2, and test review G7 (all optional). G1, G5 and G6 are set aside by
  the test review itself. The table below gives the state of each finding.
- Suggestion: one line in the issue setting them aside. None needs code before the merge.

**A-5. The advice to push a refused buffer back is only in `GetData`.** `AravisSharp/Buffer.cs:294-299`.
- Evidence: silent-failure L4 asked for it in the `GetData` / `ReadImage` remarks. `ReadImage` is the
  accessor most image code calls, and its remarks do not say it. An application that catches the
  exception and continues without pushing runs its stream out of buffers.
- Suggestion: one sentence in the `ReadImage` remarks.

**A-6. The constructor comment gives the wrong reason.** `AravisSharp/Buffer.cs:57-58`.
- Evidence: "No allocation reaches UIntPtr.MaxValue bytes (g_malloc aborts first)". `ToUIntPtr`
  (`:597-606`) already limits the size to `long.MaxValue` on 64-bit, so size + 1 cannot wrap whatever
  `g_malloc` does. A fix of RT-4 would make the comment false.
- Suggestion: cite `ToUIntPtr` instead of the abort.

## Acceptance criteria and scope

- Issue AC-1 and AC-2: delivered. RT-2 runs without its Skip with its final assertion unchanged, and
  all five accessors are bounded.
- Spec AC-1, AC-2, AC-4 and AC-5: covered by tests that pass in my runs. AC-6: the header, interop pin
  and lease tests pass; I did not rerun the reference-count mutants.
- Spec AC-3: the "within the allocation" tests pass. The green whole suite is reported by the issue
  (704 passed, 19 skipped) and by the reviews before `df2a0af`; I did not rerun it, and nobody
  reports it on `391d469`.
- Scope: nothing beyond the spec except the `ImageHelper` XML docs and export test, and the addendum to
  `docs/imaging-seam-spec.md`, all of which answer review findings. The check is named
  `EnsureWithinAllocation`, not `BoundedData` as in the plan: no consequence.

## State of the review findings

| Finding | State |
|---|---|
| Silent-failure M1 (export docs) | closed in `df2a0af`; text matches the code |
| Silent-failure L1, C# L1 (sizes named) | closed in `df2a0af` |
| Silent-failure L2, C# L2, test G3 (message asserted) | closed for AC-5 and the `ReadImage` test; the RT-2 assertion is frozen by the spec |
| Test G2 (`ReadImage` on a popped buffer), G4 (exports) | closed in `df2a0af` |
| Silent-failure L4 (push back) | partly closed: A-5; examples unchanged |
| Silent-failure L5 (header check only in CI) | closed: the header test passes locally with the headers |
| Silent-failure L6 (old spec) | closed by the addendum |
| Silent-failure L3; C# I1, I2; test G7 | no decision recorded: A-4 |
| Test G1, G5, G6 | set aside by the test review itself |
| C# I3, I4; red team L-1, L-2 | reported as needing no action or outside #28 |
| RT-4, C# I5 | tracked by #34 (`478aa15`) |

`df2a0af` changes docs, comments and tests, no executable library line. I found nothing wrong in it
beyond A-5.

## Would a working application break?

I found no legitimate case.
- **Larger or reused buffers:** accepted, since only received > allocated is refused.
- **GigE image frames:** Aravis cuts each block at the allocation (`arvgvstream.c:566-575`).
- **USB3:** the transfers are sized within the allocation (`arvuvstream.c:375-379`, `:744`), so the
  received size cannot exceed it.
- **Undersized buffer on the fake camera:** Aravis checks the size before it fills the buffer
  (`arvfakecamera.c:773`).
- **Buffers from elsewhere:** `FromOwnedHandle` is internal and no public member of `Stream`, `Camera`
  or `Device` exposes its handle, so none reaches a wrapper.

An application that today receives over-received multipart frames without crashing will get an
exception. That is the decision of gate 1 (Q1).

## Opinion on RT-4 (not counted against this diff)

Real, reproduced here, and already on `origin/main`. **Fix it separately, not in #28.** The suggested
fix (managed or `g_try_malloc` memory given to `arv_buffer_new_full` with a destroy notify) changes who
owns the memory of every buffer, in the critical zone, and would need its own spec and reviews. This
diff does not make it worse. Commit `478aa15`, made while this report was being written, tracks it as
#34; it came after my test runs.

## NON VÉRIFIÉ

- Windows and macOS (A-1), 32-bit, and any real GigE multipart device.
- The whole suite on `391d469`.
- The mutation results of the C# and test reviews, apart from the one mutant above.

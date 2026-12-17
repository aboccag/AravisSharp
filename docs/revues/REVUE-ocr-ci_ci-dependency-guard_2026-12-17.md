# Reviews of #27 (CI guard of a dependency-free package; Examples build), 17.12.2026

Range `d1268fc..4403a6e`. Level standard: OCR review and language review (CI YAML and shell,
general-purpose Opus agent), then a devil's advocate. No security trigger: no secret, no new
permission, no untrusted input in an expression.

## OCR (`open-code-review:delegate-review`, range mode)

3 reviewable files (the two scripts, the workflow); the docs are excluded by OCR. No High or
Medium: both scripts fail closed (`set -euo pipefail`, wrong argument count, unreadable archive,
missing tool); `needs:` names an existing job; the new job has `timeout-minutes`; the only
expression in a `run:` is `needs.pack.outputs.version`, already used the same way next to it.

## CI YAML and shell (general-purpose Opus agent)

No Critical, High or Medium. Checked by running the scripts on clean, dirty and synthetic
packages (dependency in or out of a group, split by newline or tab, CRLF) and on the built smoke
apps; macOS bash 3.2 and Git Bash on Windows considered.

| Severity | Finding | Outcome |
| --- | --- | --- |
| Low | The nuspec regex missed `<dependency/>`, a prefixed or a differently cased element | Fixed, `2226244` |
| Low | A runner without `jq` failed with no `::error::` line | Fixed, `2226244` |
| Low | The deps check does not report when frame acquisition fails first | Kept: diagnostic only |

## Devil's advocate (fresh Opus agent)

UNFAVORABLE before CI and before these fixes:

| Point | Outcome |
| --- | --- |
| The smoke check listed packages, the issue names assemblies: a DLL packed inside AravisSharp passed | Fixed, `4d4a2ab`, spec addendum A; checked on synthetic `deps.json` (`lib/` DLL and RID-specific DLL fail, native asset passes) |
| The hint suggested `PrivateAssets="all"`, which breaks consumers for a runtime dependency | Fixed, `4d4a2ab` |
| AC-1 was checked on the script before the fixes | The AC-1 throwaway branch was rebased on `4d4a2ab` and run again |
| A sample package churn on nuget.org can block a release | Accepted at gate 1 |
| Debug only is not a hole: nothing in the Examples depends on the configuration | No change |

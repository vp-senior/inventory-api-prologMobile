---
name: prove-test
description: Prove that a new or changed test actually guards a fix or defensive check, as CLAUDE.md requires - remove the guarded code, watch the test fail, put it back. Use after adding a bug fix or a safeguard and its test, before calling the work done.
---

# Prove a test guards its fix

CLAUDE.md: "Every bug fix and every defensive check needs a test that fails without it. Check
that it does: remove the fix, watch the test fail, put the fix back."

Do this for each safeguard you added or changed, one at a time.

1. **Start green.** Run the test and confirm it passes:
   `dotnet test --filter "FullyQualifiedName~<TestClass>.<Test_name>"`

2. **Neutralise the safeguard, and only it.** Make the smallest edit that disables it: delete the
   check, invert the condition, return early. Do not touch the test. Write down exactly what you
   changed so you can undo it precisely.

3. **Watch it fail.** Run the same filter. It must fail, and fail *for the right reason*: the
   assertion that describes the guarded behaviour, not a compile error or an unrelated exception.
   If it fails to compile, pick a neutralisation that compiles.

4. **Restore the code** by reversing your edit. Do not use `git checkout` / `git restore` on the
   file: that would also throw away the real change you are proving. Then run `git diff` on the
   file and confirm it is back to the intended version.

5. **Green again.** Run the filtered test, then the full `dotnet test`.

## Reporting

For each safeguard, report one line: what you removed, which test failed, and its failure message.
If the test still **passed** with the safeguard removed, say so plainly. That means either the test
does not exercise it or the code is redundant (the README records two such cases); fix the test or
explain why the code stays, and do not report the check as proven.

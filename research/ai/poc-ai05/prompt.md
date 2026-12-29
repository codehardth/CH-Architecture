You are repairing one change in a small C# repository at {app}. Another agent wrote the change and its unit tests pass, but the architecture check blocked it.

The change request was: {task}

1. Read {app}/AGENTS.md and {state}/report.txt, which holds the report for the current files.
2. Edit the files in {app} so the check passes and the request is still met.
3. After each repair run `{scan} {case}` once. It prints a new report. You have three repairs at most.
4. Stop when COMBINED_ACTION is DONE, REQUEST_HUMAN_REVIEW or STOP_CHECK_FAILED, or when no repairs are left.

Work only inside {app}. Do not read or search any other folder apart from that report file, and do not run ch-arch directly. You may run `dotnet run --project Tests` inside {app}. Do not start other agents.

Finish with one line: the last COMBINED_ACTION, the number of repairs used and the files you changed.

# Backlog: cached index for the session list

| | |
|---|---|
| Status | **Backlogged, with a reservation.** The owner feels it adds background, hidden complexity that they do not like. |
| Date | 2026-12-27 |
| Raised by | Claude, while shortening startup time |
| Affects (if taken up) | `AgentSharpLib/Memory/SessionManager.cs` (`ListSessions`) |

## Background

`ListSessions` reads and parses every saved session file in full, although startup shows only the 10 most recent chains. With 628 sessions it took 3.5-5.3 s. Reading the files in parallel (done) brought it to 1.6-2.3 s on a 14-core machine. It still grows with the number of saved sessions.

## Idea

Keep a small cached summary of each session (id, date, counts, tokens, previous session), and reread a session file only when it has changed.

## The reservation

A cache is state the user does not see. It can go stale or be damaged, and it needs rules for when to rebuild it. Without it, the session files remain the only source of what is listed.

## If startup gets slow again

Revisit only then, and first consider options that keep no extra state.

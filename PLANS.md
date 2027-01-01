# SpawnDev.SpawnJS: plans

What TJ asked for, with date and state. Read it at the start of a session, add a new wish the same day, go through it before each release.
Collected on 2026-12-28 from TJ's messages in old sessions. Older wishes may be missing: add them when they turn up.

| Date | Wish | State |
|---|---|---|
| 12-01, 12-02 | `Array<T>.ToArray()` faster, by one call instead of an element at a time | Done: ranges and `foreach` read the array in one call, see CHANGELOG |
| 12-19 | The overloads of Web Bluetooth that were missing | Done, `_DevComms/2026-12-18-1925-Data-TO-TagLink-...-done.md` |
| 12-24 | A needed release does not wait for the one-a-day rule | holds |
| 2027-01-01 (Seven) | .NET keeps going in a hidden page: Safari and Firefox gave it about one step a second | Built (`SpawnJSRuntime.StepsByMessage`, 3.0.25), tests pass in Chrome. 374 tests green; Seven's table is right in Safari 18.4 and 27 and Firefox, and 2,306 WebTorrent tests pass with it. Open: TJ's word for nuget.org; Chrome's hidden page took 2 s longer in two runs, not looked into |
| standing | Changes to marshallers need TJ's word first | holds |
| standing (July, August) | No `JSObject` of Microsoft inside; nothing hung onto `globalThis`, so that several apps fit into one window; safe for trimming | holds |

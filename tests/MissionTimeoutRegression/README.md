# Mission timeout regression checks

Run from the repository root with .NET 10 installed.

```powershell
dotnet run --project tests/MissionTimeoutRegression -c Release
```

The harness compiles the production timer parser, timeout recovery handler and abandon task directly. Game services, addons and native mission calls are replaced with fakes. It covers queued crafting/navigation waits, every mission execution state, rank-based reporting, zero-time display parsing, blocking windows, fishing cleanup, retry throttling and unavailable native pointers.

An in-game check is still needed to verify that the current client exposes the timer text and responds to the report button. Artisan repeat-mode shutdown and the scheduler tick integration also require client verification.

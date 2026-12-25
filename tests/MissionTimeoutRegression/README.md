# Mission timeout regression checks

Run from the repository root with .NET 10 installed.

```powershell
dotnet run --project tests/MissionTimeoutRegression -c Release
```

The harness compiles the production timer parser, timeout recovery handler and abandon task directly. It uses fakes for game services, addons and native mission calls. It covers queued crafting and navigation, mission ranks, zero-time display parsing and blocking windows.

The harness also simulates a report closing the card while the expired mission is still active. It checks that the card opens at most once, that each report attempt gets a chance to clear the mission, and that the plugin stops when the game still holds the mission after recovery. A ranked mission is never abandoned as part of expiry recovery.

An in-game check is still needed to verify that the current client exposes the timer text and responds to the report button. Artisan repeat-mode shutdown and the scheduler tick integration also require client verification.

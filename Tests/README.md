# Tests

| Project | What it covers | Needs |
|---|---|---|
| `WinSonic.Model.Tests` | Talking to servers (escaping, reverse-proxy subpaths, errors, large libraries), loading every kind of item, odd values in every field of the API models, and credential migration | Nothing; runs in about a second |
| `WinSonic.UITests` | The real app driven with mouse input through UI Automation | A deployed x64 Debug build |
| `FakeSubsonic` | A Subsonic server on localhost with a fixed library, shared by both | - |

## Model tests

```
dotnet test Tests/WinSonic.Model.Tests
```

GitHub Actions runs them on every push to master and every pull request (`.github/workflows/ci.yml`), and also builds
the app and the UI test project. The UI tests themselves only run locally.

## UI tests

1. Deploy the current build: `powershell -File Tests/deploy-dev.ps1`. It builds x64 Debug and registers the
   development package from the build output (a plain `dotnet build` does not update the installed app).
   It closes WinSonic if it's running.
2. Run the tests, and don't use the mouse or keyboard while they run (they click in the app):
   `dotnet test Tests/WinSonic.UITests`

The tests start WinSonic with `--ui-test-server=<address>`. In that mode the app uses a fresh, separate settings
container and only the fake server, so your own servers, saved credentials and settings are never read or changed.

If your package family name differs (another publisher), set `WINSONIC_AUMID`, e.g. `Kikikan.WinSonic_53mkxsvvqmv4w!App`.

## What gets a test

Each test covers a real scenario that has broken or easily could, named after what the user does.
Don't add tests for their own sake.

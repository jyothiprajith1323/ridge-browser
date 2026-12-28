# Open the Ridge test version on Windows

This is a test version, not a browser for daily use. It opens four small local pages, two for each of two sites. Ordinary websites are refused, and nothing is saved when it closes.

## What you need

- Windows 11, signed in as a normal user. Do not use "Run as administrator": Ridge then closes at once with exit code 10.
- The [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/), version 157 or later. Windows 11 normally has it.
- Nothing else. The built folder contains .NET.

## Open it

1. Open the folder with the built program. On the development laptop it is `C:\RidgeLive\app`.
2. Start `Ridge.Shell.exe`. Windows may warn that the program is unknown, because it is not signed.
3. The first start after the PC was switched on takes longer.

## Try it

| Do this | You should see |
|---|---|
| Choose **Beta** in the list of tabs | The Beta page, and `beta.ridge.invalid` in the address field |
| Follow the link to the second page, then press Alt+Left | The second page, then the first one again |
| Follow **This outside link is refused** | A message that it was refused. The page stays |
| Type `example.com` in the address field | A message that ordinary websites are off |
| Press Ctrl+K | A search for commands. The page is hidden while it is open |
| Close the window | It goes at once. Its temporary folder is removed |

## If it does not open

Ridge ends with a number that says why. In PowerShell: `$p = Start-Process .\Ridge.Shell.exe -PassThru -Wait; $p.ExitCode`

| Number | Meaning |
|---|---|
| 10 | Started as administrator |
| 11 | WebView2 is missing or too old |
| 12 | Its temporary folder could not be made safely |
| 13 | The browser engine did not start |
| 14 | Closing took longer than 15 seconds, so it was cut short. The next start cleans up |

## Build it yourself

With the .NET 10 SDK, from `apps\native-shell`:

```powershell
dotnet publish src\Ridge.Shell -c Release -r win-x64 --self-contained -p:RestoreLockedMode=false -m:2 -o C:\RidgeLive\app
```

What was tested, and what was not, is in the [acceptance matrix](ACCEPTANCE_MATRIX.md).

# Claude Limits

A small Windows 11 taskbar button that shows your **Claude Code usage limits**. It sits right next to the "show hidden icons" arrow. Click it and a native WinUI 3 flyout slides up with your 5-hour and weekly limits, the same numbers claude.ai shows.

![Flyout above the taskbar](docs/flyout.png)

- Every limit your plan has: 5-hour, weekly for all models, and weekly per model.
- When each limit resets, in your local time.
- The button's ring fills with your most-used limit. It turns amber at 80% and red at 95%, or earlier if Claude flags a limit.
- The flyout follows the system theme and uses the system's acrylic backdrop.
- Text follows the Windows display language: English, Türkçe, Deutsch, Español, Français and 日本語. Anything else falls back to English. To force a language, start it with `--lang en`.
- Right-click the button for Refresh, Open usage on claude.ai, Start with Windows, and Quit.

> Unofficial. Not affiliated with or endorsed by Anthropic.

## Install

1. Download `ClaudeLimits-win-x64.zip` (or `-win-arm64`) from [Releases](../../releases).
2. Extract it to a short path, for example `%LOCALAPPDATA%\ClaudeLimits`. Windows App SDK fails to load from very deep folders.
3. Run `ClaudeLimits.exe`. It adds **Claude Limits** to the Start menu and, on first run, turns on **Start with Windows** (you can turn that off from the right-click menu). Launching it again from the Start menu opens the panel.

To uninstall: right-click the button, turn off **Start with Windows**, choose **Quit**, then delete the folder and the **Claude Limits** shortcut in `%APPDATA%\Microsoft\Windows\Start Menu\Programs`.

You need Windows 11 (Windows 10 2004 or later should work but is untested) and [Claude Code](https://claude.com/claude-code) signed in with a Claude account (`claude`, then `/login`).

## How it works

- **Sign-in.** It reads the sign-in Claude Code already stores in `%USERPROFILE%\.claude\.credentials.json`. It asks for no password or key of its own.
- **Usage.** It asks `https://api.anthropic.com/api/oauth/usage`, the endpoint Claude Code uses for `/usage`. It refreshes every 5 minutes and when you open the flyout, at most once a minute. If the server rate limits it, it backs off.
- **Expired token.** When the access token has expired, it refreshes it the same way Claude Code does and writes the new token back to that file. Claude Code notices the change and keeps working. Nothing leaves your machine except these two requests to Anthropic.
- **Cache.** The last answer is cached in `%LOCALAPPDATA%\ClaudeLimits\last-usage.json`, so the numbers show at once after a restart.
- **The button.** It is a small layered window owned by the taskbar and placed against the notification area, so no shell extension is involved. It hides for full-screen apps and when an auto-hidden taskbar is out of view.

## Build

```powershell
dotnet build -c Release -p:Platform=x64    # or ARM64
```

You need the .NET 10 SDK. The output is a self-contained, unpackaged Windows App SDK app in `bin\<platform>\Release\...\win-<arch>\`. Pushing a `v*` tag builds both architectures and publishes a release.

## License

MIT

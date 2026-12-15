AoE4MapCLI edits Age of Empires IV scenarios, validates JSON plans and renders native map previews. The Windows x64 ZIP includes the CLI and three Skills for map editing, camera work and film production.

AoE4MapCLI is licensed under the Apache License, Version 2.0 (Apache-2.0). See `AoE4MapCLI.LICENSE.txt` in the ZIP. The license does not cover the game, editor or third-party assets.

1. Download the `win-x64.zip` asset, not the source archive. Compare its SHA-256 with the accompanying `.sha256` file.
2. Extract it beside `EssenceEditor.exe` in your Age of Empires IV installation. Check for existing `SKILL.md` and `skills/` files before extracting.
3. Run `.\AoE4MapCLI.BridgeHost.exe --version` and `.\AoE4MapCLI.BridgeHost.exe probe` in PowerShell. Use `--help` for commands.

Requires Windows x64 and .NET Framework 4.7.2 or later (included with Windows 10 22H2 and Windows 11). No .NET SDK or modern .NET runtime installation is required. The ZIP contains no game files. Map commands load the installed editor, rendering needs a graphics session, and video recording also needs FFmpeg with libx264.

Release CI tests the extracted package, sample plans and Skill recipes without the game. It does not simulate matches or verify in-game behavior.

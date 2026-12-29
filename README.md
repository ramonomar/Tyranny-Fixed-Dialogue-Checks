# Fixed Dialogue Checks

Fixed Dialogue Checks keeps dialogue skill requirements in **Tyranny** from rising as you level up. By default, an Average Lore check requires 30 Lore at both level 1 and level 20. Tyranny still uses the original scaled difficulty to calculate skill XP.

## Existing saves

You can continue your current campaign. The plugin applies to future dialogue checks and leaves earlier choices and rewards intact.

## Requirements

| Component | Tested version |
| --- | --- |
| Tyranny for 64-bit Windows | `1.2.1.160` (Steam) |
| BepInEx 5 for Unity Mono (Windows x64) | `5.4.23.6` |
| HarmonyX (included with BepInEx) | `2.9.0.0` |

The plugin uses the game's runtime and the copy of HarmonyX in `BepInEx\core\0Harmony.dll`. You need the .NET SDK only to [build from source](#build-from-source).

## Compatibility

Automated testing covered only the Steam build listed above. **The GOG edition is untested.**

The plugin does not check the game version or storefront. It makes no calls to Steamworks or GOG Galaxy.

Even editions with the same version number can have different game code. BepInEx must be able to load the plugin for `Tyranny.exe`, and the dialogue methods in `Assembly-CSharp.dll` must contain the [expected difficulty lookups](#how-it-works).

## Installation

> [!IMPORTANT]
> **Tyranny won't start with `Type = Application`.**
>
> Look for `BepInEx\config\BepInEx.cfg` in the game folder. If the file is missing, try launching Tyranny once with BepInEx installed to generate it.
>
> With Tyranny closed, open the file. Under `[Preloader.Entrypoint]`, change `Type = Application` to `Type = MonoBehaviour` and save the file.

1. Download [`FixedDialogueChecks-1.1.0.zip`](https://github.com/ramonomar/Tyranny-Fixed-Dialogue-Checks/releases/download/v1.1.0/FixedDialogueChecks-1.1.0.zip) and extract it into the game folder. Replace the old DLL if prompted.
2. Check that the DLL is at `BepInEx\plugins\FixedDialogueChecks\FixedDialogueChecks.dll`. Keep only one copy of this DLL under `BepInEx\plugins`.
3. Launch Tyranny and [verify the installation](#verify-the-installation).

The ZIP contains only the plugin DLL in its installation folder. Leave the game assemblies and BepInEx core files in place. You can leave the [plugin settings](#configuration) at their defaults.

### Verify the installation

Open `BepInEx\LogOutput.log` after launching Tyranny. With the default settings, look for this message from `Fixed Dialogue Checks`.

```text
Dialogue skill checks use reference level 1. XP uses the original scaled difficulty.
```

In a dialogue, check an option with a skill requirement before and after leveling up. The number should stay the same. Bonuses and penalties still affect whether you meet it.

If the log has no entries for the plugin, check that BepInEx loaded and that the DLL is under `BepInEx\plugins`.

## Configuration

After the first successful launch with the plugin installed, close Tyranny and open `BepInEx\config\tyranny.fixeddialoguechecks.cfg`. Changes take effect the next time you start the game.

```ini
[General]
Enabled = true
ReferenceLevel = 1
```

Set `ReferenceLevel` to a whole number from 1 to 99. Each dialogue option keeps its difficulty tier. The plugin uses the same row of the game's skill table throughout the campaign.

| Reference level | Easy | Average | Hard | Very Hard |
| ---: | ---: | ---: | ---: | ---: |
| 1 (default) | 20 | 30 | 35 | 45 |
| 5 | 24 | 38 | 43 | 53 |
| 10 | 29 | 48 | 53 | 63 |
| 15 | 34 | 58 | 63 | 73 |
| 20 | 39 | 68 | 73 | 83 |

For example, `ReferenceLevel = 10` makes an Average check require 48 points even at the start of the game. These values come from Tyranny's `DefaultSkill` table. Other mods that edit the table can change them.

Set `Enabled = false` to restore the original requirements while keeping the plugin installed.

## Uninstallation

1. Close Tyranny.
2. Delete `BepInEx\plugins\FixedDialogueChecks\FixedDialogueChecks.dll`. Leave BepInEx and your other plugins in place.
3. Launch Tyranny again.

Tyranny resumes scaling dialogue requirements. You can also delete `BepInEx\config\tyranny.fixeddialoguechecks.cfg` if you no longer need your settings.

## Build from source

Use a local installation of Tyranny with BepInEx 5 on Windows. The project targets .NET Framework 3.5 (`net35`) and was built with .NET SDK `10.0.116`.

Open PowerShell in the repository root. By default, the build looks for Tyranny in Steam's library under `Program Files (x86)`. The installed plugin does not use this path.

The [project](FixedDialogueChecks.csproj) reads the game's Mono and Unity assemblies from `Data\Managed` and loads BepInEx and HarmonyX from `BepInEx\core`. Choose the command for the output you want.

```powershell
# Build the plugin
dotnet build -c Release

# Build the plugin and create dist\FixedDialogueChecks-1.1.0.zip
dotnet build -c Release -t:Package
```

If Tyranny is installed elsewhere, pass the folder containing `Tyranny.exe` as `TyrannyDir`.

```powershell
$gameDir = Read-Host 'Path to the folder containing Tyranny.exe'
dotnet build -c Release -t:Package "-p:TyrannyDir=$gameDir"
```

To save the path for both builds and tests, create `Directory.Build.local.props` in the repository root and replace `PATH_TO_TYRANNY` with your game folder. Git ignores this file.

```xml
<Project>
  <PropertyGroup>
    <TyrannyDir>PATH_TO_TYRANNY</TyrannyDir>
  </PropertyGroup>
</Project>
```

The build produces `bin\Release\net35\FixedDialogueChecks.dll`. Building and testing leave the game folder unchanged.

To install your build, close Tyranny and copy the DLL to `BepInEx\plugins\FixedDialogueChecks\`. Create the folder if needed.

### Running the tests

After building the plugin, run the [test script](tests/Verify.ps1) with Windows PowerShell 5.1. Choose the command that matches your installation.

```powershell
# Use the project settings
powershell.exe -NoProfile -NonInteractive -File .\tests\Verify.ps1

# Use the game folder entered above
powershell.exe -NoProfile -NonInteractive -File .\tests\Verify.ps1 -TyrannyDir $gameDir
```

The [tests](tests/DialogueTests.cs) run the game's dialogue and reward methods in a separate process with simulated scene objects, skill scores and XP settings. They check all 99 levels, all four difficulty tiers, player and party checks, scripted attempts, and patch removal. They compare the displayed requirement with the actual threshold and check XP against the original scaled difficulty.

The tests stop before applying rewards to a character. They do not launch Unity or load a save. To check the in-game interface, [verify the installation](#verify-the-installation).

## How it works

The [plugin](src/Plugin.cs) patches `Assembly-CSharp.dll` in memory. The file on disk stays intact. The BepInEx plugin ID and HarmonyX patch owner are both `tyranny.fixeddialoguechecks`.

[Three HarmonyX patches](src/DialoguePatch.cs) change how Tyranny checks and displays skill requirements in dialogue.

| Game method | What the patch changes |
| --- | --- |
| `Conditionals.IsPlayerScaledSkillValue` | Compares the Fatebinder's effective skill with the requirement at the reference level. |
| `Conditionals.IsPartyScaledSkillValue` | Uses the same fixed requirement when checking party members. |
| `NodeQualifierScaledValueTarget.ComputeQualifierString` | Displays the requirement used by the skill check in the game's own label format. |

These patches cover Lore, Athletics, Subterfuge and other skills that use the same dialogue checks. They leave fixed numeric requirements, attribute checks, special `PLAYER_ALWAYS` checks, locks, traps and world map ambushes unchanged.

The game still uses the original difficulty for `NodeQualifierScaledValueTarget.GetDifficultyValue` and `Scripts.AttemptSkillCheck`. For example, at level 20 an Average check based on your level requires 30 Lore with the default settings, while `Game.CharacterStats.GetSkillCheckXP` uses 68. The game scales the reward according to the absolute difference between your effective skill and 68. Checks marked `NoXP` still award nothing.

Each patch expects exactly one matching difficulty lookup. If HarmonyX cannot find the expected instructions, the plugin logs the error and attempts to remove its own patches.

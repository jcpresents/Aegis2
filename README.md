# Growth Mass v0.4 — HAR compatibility source release

**Build required.** See [INSTALL-v0.4.md](INSTALL-v0.4.md) for installation, XML rules, changes and validation limits. The archive has no compiled v0.4 DLL. The following material is retained as historical v0.3 documentation; the former compiled binary and test logs are not included.

## Local RimWorld 1.7 build (2026-12-04)

This checkout can be built for RimWorld 1.7 Waylith/.NET 10. Its source project references `Assembly-CSharp.dll`, `UnityStubs.dll`, `Waylith.dll`, Harmony's 1.7 assembly, and HAR's `AlienRace.dll`. HAR is required; Anthromorphs remains optional. The binary is not intended for Unity-based RimWorld 1.6. The older build instructions and uncompiled-delivery statements below describe the original preview.

The developer-gizmo Harmony pass-through postfix was corrected so its enumerable result is the first parameter. The compiled-code smoke suite includes a regression check for that failure.

RimWorld 1.7 race compatibility reads HAR's native, live body-type lists. Anthromorph rules keep their defaults and substitutions without copied adult allowlists. An explicit `allowedBodyTypes` rule still narrows HAR's supported list; disabling `respectHarBodyTypes` allows unsupported HAR shapes unless an explicit rule blocks them. The separate juvenile setting still prevents body swaps by default. See [INSTALL-v0.4.md](INSTALL-v0.4.md) for the race authoring and test procedure.

From the RimWorld installation directory, rebuild and test with:

```powershell
dotnet build Mods/GrowthMass/Source/GrowthMass.csproj -c Release -p:ManagedDir="PATH TO RIMWORLD" -p:HarmonyDll="PATH TO 0Harmony.dll" -p:HarDll="PATH TO AlienRace.dll"
dotnet run --project Mods/GrowthMass/Tests/SmokeTests.csproj -- "PATH TO RIMWORLD"
python Mods/GrowthMass/Tests/check_defs.py
```

Close RimWorld before rebuilding because it locks the installed DLL. `Build.ps1` also defaults to this installation layout; if script-signing policy blocks it, use the direct `dotnet build` command above.

The C# smoke tests execute the compiled mod's stage selection, hysteresis boundaries, large jumps, profile reset, validation, and curve evaluation using the installed game assemblies. The Python checks validate shipped XML, definition references, curve ordering, and reference timing arithmetic. Neither suite simulates a colony or verifies visual rendering, save migration, or elapsed growth on a live pawn. The startup log is under the RimWorld user-data directory's `Logs/Player.log`.

Standalone Harmony mod, same package ID and hediff defName as v0.1. Replace rather than install alongside v0.1. Back up saves. No custom sprites or Chaos dependency required. Source only: compilation and in-game tests are still required. The inherited render hooks are experimental.

## Build and install

Install the .NET SDK, RimWorld and Harmony. In PowerShell from the GrowthMass folder:

```powershell
.\Build.ps1 -ManagedDir 'C:\Games\RimWorld\RimWorldWin64_Data\Managed' -HarmonyDll 'C:\path\to\0Harmony.dll'
```

Use your real paths (Steam Harmony workshop ID 2009463077; choose the matching version's Assemblies folder). The project targets net472 and may need a NuGet restore. Copy the GrowthMass folder into RimWorld/Mods; enable Harmony, then Growth Mass. Human Sandbox can be loaded alongside it. Check startup log for each `[Growth Mass] Installed ...` line. Any warning indicates a feature may not work. 1.6/1.7 metadata is inherited, not tested compatibility.

## Authoring

- `Defs/GrowthDefs/Settings.xml`: global mass cap, default profile, optional Mass-stat addition, refresh interval, development commands and text. The 1000 kg value is a tuning default, not a C# constant. The hediff XML has a deliberately high technical severity ceiling; normal limits are enforced by the API.
- `Profiles.xml`: profile display text, optional `maxMass` (0 inherits global), normalized curves and stage thresholds. Curves use `(progress, value)` points in ascending order, typically covering 0 through 1. Body width and height curves multiply the main body scale. Head scale is an absolute relative-to-vanilla scale, not multiplied by the body scale. Physical BodySize is a separate multiplier. At zero mass, all effects are neutral and the original body type is restored.
- `Stages.xml`: reusable stages with optional `bodyType`, `maleBodyType`, `femaleBodyType`, `bodyScale`, `headScale`, `bodySizeMultiplier`, `headOffset` (X/Z), `statFactors`, `statOffsets`, notification settings. Missing body type restores original. Body-type replacements are discrete, not interpolated textures. Set custom BodyTypeDef references to use your own body and matching apparel assets. A sex-specific reference takes precedence over generic bodyType.
- `HediffDefs/GrowthMass.xml`: health-condition name and description. XML class and defName identifiers should remain stable once saved.

Stage thresholds use fractions, not kilograms. Highest threshold <= normalized mass wins. Crossing several thresholds in one operation applies only the destination stage, and only its notification. Regression notification is configured on the destination stage. Profile changes are silent but emit events. Growth mass persists in severity; profile and baseline body type are saved. Changing a limit changes normalized progress; API writes clamp mass. Profile assignment preserves kilograms up to the new limit. Existing v0.1 pawns use the default profile.

Notifications accept `{PAWN}`, `{STAGE}`, `{PROFILE}`, `{MASS}` tokens. `letterDef` is a vanilla or custom LetterDef; `enabled`, `playerOnly`, `notifyOnGrowth`, `notifyOnRegression` control delivery. For custom stat curves use e.g. `<li><stat>MoveSpeed</stat><factor><points><li>(0,1)</li><li>(1,0.8)</li></points></factor></li>`. Optional `offset` uses same curve syntax and defaults to zero. Stage stat factors/offsets use `<li><stat>MoveSpeed</stat><value>0.9</value></li>`. Order: curve factor then offset, stage factor then offset, optional growth kg addition to Mass. The stat postfix may not appear in vanilla stat breakdowns or affect callers that bypass StatExtension. BodySize may itself affect vanilla Mass; measure before enabling combined systems to avoid counting growth twice. Disable `addGrowthToMassStat` if another mod owns mass.

## API (game thread only)

Reference GrowthMass.dll. `using GrowthMass;`

```csharp
GrowthAPI.SetProfile(pawn, "GM_Hybrid");
GrowthAPI.SetMass(pawn, 350f);
GrowthAPI.AddMass(pawn, 25f);
GrowthAPI.RemoveMass(pawn, 10f);
float kg = GrowthAPI.GetMass(pawn);
float cap = GrowthAPI.GetMaxMass(pawn);
float progress = GrowthAPI.GetNormalized(pawn);
var profile = GrowthAPI.GetProfile(pawn);
var stage = GrowthAPI.GetStage(pawn);
var bodyScale = GrowthAPI.GetBodyScale(pawn); // Vector2 X/Z
float headScale = GrowthAPI.GetHeadScale(pawn);
float size = GrowthAPI.GetBodySizeFactor(pawn);
```

Events: `MassChanged(Pawn,float old,float current)`, `StageChanged(Pawn,GrowthStageDef old,GrowthStageDef current)`, `ProfileChanged(Pawn,GrowthProfileDef old,GrowthProfileDef current)`. MassChanged reports API mutations, not arbitrary writes to Hediff.Severity. Direct severity edits are reconciled periodically for visuals/stages. Prefer API writes. The old MaxMass constant is now a property; recompile consumers and use GetMaxMass(pawn) for profile caps. No psychic energy is consumed or granted automatically. To connect Chaos, write a bridge in Chaos or a separate integration mod: call SetMass with its overflow balance or AddMass with the positive delta from trep_OverflowGained; choose one model, not both. Do not enable automatic mass feedback without considering psychic capacity dependence on Mass.

## Test checklist

1. Start disposable Human Sandbox save, enable Dev Mode, select adult humanlike pawn. Four Growth commands should appear. Select each profile using the profile menu.
2. Titan at 0/500/1000 kg should use original body type with 1/2/3x root scale. Bulk at 350/700 should switch to Fat/Hulk with little size change. Hybrid at 300/650 should switch to Fat/Hulk while growing continuously.
3. Reset each path; original body type and scale should return. Save/reload mid-stage, then reset. Test profile switching and removing the hediff.
4. Check all directions, apparel, hair/headgear, portraits, beds, zoom levels, weapons and shadows. The root patch is intended to scale descendants together; separate head scaling/offsets and cache bypass need particular testing. Missing graphics or unexpected scale must be addressed before production use.
5. Check Health tab severity, actual BodySize/Mass, stage notifications and dev log. Change global cap to 2000, restart and verify thresholds at twice the kg. Try per-profile overrides. Check other mods that alter body type, mass, or rendering for conflicts.

No live texture interpolation, animation, custom art, automatic currency bridge, or literal branching choice tree in this version. Config edits are loaded at game startup. No compile or runtime verification in the delivery environment.

## v0.3 changes (supersede earlier timing/threshold instructions)

- `GetMass` and `GetNormalized` still return stored/target currency. `GetRealizedMass` and `GetRealizedNormalized` return actual transformation progress. Scale, stage, stats and added physical mass follow realized progress. v0.2 saves missing the new field initialize at their existing mass; this migration is intended, not game-tested.
- `growthSeconds` / `regressionSeconds` in Settings are full-range travel times at 60 game ticks per second (20/30 by default). Profile values of -1 inherit; 0 is instant. A half-range move takes half the specified time. Pausing stops progression. Refresh cadence defaults to 6 ticks; actual game tick scheduling may be coarser.
- `exitThreshold` is optional on each checkpoint and defaults to its entry threshold. A stage persists until progress drops strictly below the exit threshold. Zero mass always restores baseline. Included Bulk entries are 0.35/0.70 and exits 0.30/0.65; Hybrid entries 0.30/0.65 and exits 0.25/0.60. The final destination stage alone is applied on large jumps. Avoid duplicate stages/thresholds in a profile. Profile switching recalculates the stage without hysteresis or letters.
- `physicalMassCurve` is a factor applied to realized kg, multiplied by stage `physicalMassFactor`. Both default to 1. `GetAddedPhysicalMass` returns that contribution, not total biological mass. The existing optional Mass stat patch adds this to vanilla's result; it does not isolate vanilla biological weight. Keep it disabled if another system owns mass or if vanilla BodySize is already adding unwanted weight. It is enabled by default to preserve v0.2 behavior.
- `headOffsetXCurve` and `headOffsetYCurve` optionally add normalized-progress offsets to the stage's head offset. Missing curves contribute zero. Units are render-local X/Z.
- `exitNotification` on a stage uses the same structure/tokens as `notification`, but fires on leaving the stage (configure growth/regression flags accordingly). No effects or abilities are automatically applied.
- New API: `SetMassImmediate(pawn, kg)` bypasses the timing delay; `GetRealizedMass`, `GetRealizedNormalized`, `GetAddedPhysicalMass`, `GetHeadOffset`; event `RealizedMassChanged(Pawn,float old,float current)` fires on realized updates. Existing MassChanged is target currency. API calls are game-thread only. Other mods should not write severity directly if they require target events.
- Fifth dev gizmo, Growth inspector, opens a read-only snapshot menu with profile, stage, target, realized, cap, scale and physical contribution; includes immediate reset. All displayed field labels are customizable via the pipe-separated `inspectorFormat`. Reopen to refresh. It is not a live slider or full custom window.
- Graphics tree invalidation is limited to stage/body changes, entering/leaving zero and forced updates. Continuous scaling relies on the inherited live rendering and cache bypass hooks; portraits may need extra invalidation, and actual cache behavior is unverified.

### Additional regression checks

1. Set Titan from 0 to 1000 at normal speed: target immediately 1000; realized reaches 500 after 600 game ticks and 1000 after 1200 ticks. Reset: 1800 ticks for full regression. Try pause and save/reload halfway through growth.
2. Bulk: use immediate API or let changes settle. At 350 enter Broad; at 320 remain Broad; at 299 revert. At 700 enter Hulk; at 660 remain Hulk; at 649 regress to Broad. At zero restore original body. Test changing profiles in the hysteresis band.
3. Change the cap to 2000 and verify normalized thresholds double in kg, with unchanged full-range duration. Set physicalMassCurve to constant 0.5 and verify realized 400 contributes 200 kg, independently of body scale.
4. Check notifications and events when moving both directions. Check game log for Harmony failures, apparel/portrait scaling and Mass stat interactions before using a real save.

Deferred: actual branching, random individual variation, live XML reload, generic stage effects, custom inspector slider, physical world interaction and texture blending. No automatic Psychic Energy integration. No compile/runtime tests were possible in the delivery environment.

## Titan movement speed

Titan remains the default profile. Its MoveSpeed multiplier falls linearly from
1.0 at zero realized growth to 0.75 at full realized growth (0.875 halfway).
The curve uses normalized progress, so the full-growth penalty remains 25%
regardless of Chaos's configured shared overflow/growth cap. Regression restores
speed along the same curve. This multiplies the otherwise calculated movement
speed; it does not change the base movement stat. Other profiles are unchanged.
Tune Titan's `stats/MoveSpeed/factor` points in `Defs/GrowthDefs/Profiles.xml` and
restart RimWorld. No DLL rebuild is required for curve edits.

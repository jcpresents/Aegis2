# Growth Mass v0.4 — HAR compatibility (source release)

**Build required.** Build this source against RimWorld 1.7, Harmony and HAR with the system .NET 10 SDK. Do not copy the v0.3 DLL into this release: it cannot deserialize the new race rule Defs.

## Installation (Windows, RimWorld 1.7)

1. Close RimWorld. Back up your existing `Mods/GrowthMass` folder and any customized XML outside the game's Mods folder. Keep the backup until a disposable test save passes. Do not have both versions active (same package ID).
2. Extract the `GrowthMass` folder from this ZIP into `RimWorld/Mods/`, replacing the old folder with a clean folder. Merge your custom settings/profiles/stages into the new files as needed. The original supplied v0.3 configurations are retained, including Titan's movement curve and the 1000 kg limit.
3. In PowerShell, open the new `GrowthMass` folder and run:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\Build.ps1
   ```
   The existing local build layout expects RimWorld 1.7 game assemblies in the game root and Harmony and HAR in the Steam workshop library. If your paths differ, pass them explicitly:
   ```powershell
   .\Build.ps1 -ManagedDir 'PATH TO RIMWORLD GAME DLL FOLDER' -HarmonyDll 'PATH TO HARMONY 1.7\0Harmony.dll' -HarDll 'PATH TO HAR 1.7\AlienRace.dll'
   ```
   If PowerShell script execution is blocked, use `powershell -ExecutionPolicy Bypass -File .\Build.ps1` with the same arguments. Requires the .NET 10 SDK, not only a runtime.
4. Confirm `Assemblies/GrowthMass.dll` was created and the build succeeded before launching. Recommended order: Harmony, Core/DLCs, HAR, Anthromorphs (if installed), Growth Mass, then consumers such as Trep Chaos. HAR is required; Anthromorphs remains optional. Keep the original Growth Mass package ID and API; no new Chaos dependency is introduced.
5. Test with a disposable save. See the checklist below. If the build or game fails, keep using the backed-up v0.3 with Titan until the errors are resolved.

## Compatibility behavior

- All existing profiles and currency mechanics remain intact. Race defaults apply only if no explicit profile is assigned to the hediff. Anthromorphs share the [weighted induced profile distribution](README.md#induced-profile-distribution) with other humanlike pawns unless a race rule specifies a default.
- `respectHarBodyTypes` (true) checks the live `ThingDef_AlienRace.alienRace.generalSettings.alienPartGenerator.bodyTypes` list, including HAR's extension of vanilla humans and newly registered types. If that list is missing or empty, Growth conservatively preserves/restores the original body and logs once per race. A valid list is not proof that all body/apparel/addon textures exist for arbitrary third-party mods. Setting this false permits unsupported shapes on HAR races unless an explicit `allowedBodyTypes` rule restricts them; juvenile protection remains controlled separately by `adultBodyChangesOnly`.
- `adultBodyChangesOnly` (true) prevents discrete body swaps for juvenile pawns; currency, physical growth and rendering scale still apply. Set false only if you supply suitable juvenile assets and intentionally want that behavior.
- An unavailable body swap restores the baseline shape while the selected profile's original mass, scale and stage effects continue. Bulk is still a subtle enlargement curve, not automatically converted to Titan. A custom race-specific stage may increase the scale factor if desired.
- Anthromorph rules are active only when `AveryTheKitty.XenohumansAnthromorphs` is installed. All nine updated races use the natural profile to choose sprites at induced checkpoints. Titan never changes body shape. HAR's race definitions supply the supported body types; these rules contain no duplicate adult lists.
- The existing root scaling hook is retained. The optional `inheritBodyScaleForHead` race setting bypasses independent head scale and offset so the head inherits root scale. It is false by default, preserving current appearance. The inspector shows the requested head scale and head mode (an inherited anisotropic scale has no single scalar). Individual HAR addon scaling or rendering has not been verified and is not separately patched.
- Existing public API methods, profile/stage IDs, hediff ID, Harmony ID, serialized fields and assembly name are unchanged. New API methods: `GrowthAPI.GetRaceRule(pawn)` and `GrowthAPI.ResolveBodyType(pawn, profile, stage)`; the latter returns null for preserve/restore baseline. Call body resolution on the game thread. Save migration and binary consumer interoperability remain untested in game.

## Configuring more races

`Defs/GrowthDefs/RaceRules_Anthromorphs.xml` is a working example for the supplied port. Add another file under `Defs/GrowthDefs/` for additional races or edit these rules. Use a unique `defName` and the race's **ThingDef** identifier (not the pawn kind or HAR RaceSettings). For optional mods use the matching package ID in `MayRequire` on the whole Def. Put each race in only one rule; duplicate assignments log a warning and the first rule in ordinal defName order wins. No XML hot reload; restart after edits.

```xml
<Defs>
  <GrowthMass.GrowthRaceRuleDef MayRequire="example.racemod">
    <defName>GM_ExampleRace</defName>
    <races><li>ExampleRaceThingDef</li></races>
    <defaultProfile>GM_Hybrid</defaultProfile>
    <allowedBodyTypes><li>Male</li><li>Female</li><li>Hulk</li></allowedBodyTypes>
    <bodyTypeSubstitutions>
      <li><from>Fat</from><to>Hulk</to></li>
    </bodyTypeSubstitutions>
    <stageOverrides>
      <li>
        <profile>GM_Hybrid</profile>
        <stage>GM_Broad</stage>
        <bodyScaleFactor>1.15</bodyScaleFactor>
        <headScaleFactor>1.05</headScaleFactor>
      </li>
      <li>
        <stage>GM_NaturalHeavy</stage>
        <bodyType>Hulk</bodyType>
      </li>
    </stageOverrides>
    <inheritBodyScaleForHead>false</inheritBodyScaleForHead>
  </GrowthMass.GrowthRaceRuleDef>
</Defs>
```

For induced stages using `naturalStageSteps`, put sprite overrides on the corresponding natural stage and keep scale overrides on the induced stage. For fixed-sprite custom stages, resolution follows this order. explicit profile or race/global default → stage → matching profile-specific stage override (otherwise generic stage override) → sex-specific body override or generic override or original stage body → single body substitution → configured allowlist (if nonempty) → HAR allowlist (if enabled). `preserveOriginalBody` or a substitution with no `to` returns baseline. Omit `allowedBodyTypes` for automatic HAR-only checking; when both are present, the candidate must pass both. Use `maleBodyType`/`femaleBodyType` in stage overrides as needed. Multipliers are relative to the existing profile/stage scale; they apply even if shape changes are rejected. Do not add new body types to a whitelist until the race mod defines their graphics and any required apparel/addon paths. To change a full race progression tree, define a new `GrowthProfileDef` with its own curves/checkpoints and make it that race's default.

## Verification and tests

Static tests executed in delivery environment:

- Original XML validation, hysteresis reference cases and timing arithmetic: passed.
- Nine races uniquely covered, 27 stage outcomes via reference model: passed.
- Installed Anthromorph race definitions and 135 directional native body sprites checked directly: passed.

Run `python Tests/check_defs.py` and `python Tests/check_race_rules.py [path-to-port-folder-or-zip]` to repeat. The race check uses the installed port by default. `Tests/Program.cs` contains compiled-code checks for HAR discovery, substitutions, restrictions and restoration; run after successful build:

```powershell
dotnet run --project .\Tests\SmokeTests.csproj -- 'PATH TO RIMWORLD GAME DLL FOLDER'
```

Use `-p:GameDir=... -p:HarDll=... -p:HarmonyDll=...` before `--` if the assemblies differ from the default layout, and pass the game directory, HAR DLL and Harmony DLL after `--` for runtime resolution.

In-game checks:

1. With Harmony, HAR and Growth Mass, check a vanilla adult in Titan, Bulk and Hybrid at zero, each checkpoint and full growth. Reset and switch profiles. Confirm the original body returns; check the Growth inspector and log. Confirm a child cannot switch to adult Fat/Hulk with the default setting.
2. With HAR and the unofficial Anthromorphs port, repeat for a Felinemorph, Bovinemorph and Dragomorph/Gnollmorph. Titan should preserve shape; Bulk should advance a thin pawn to normal, then to the natural profile’s Fat or Hulk sprite when natural appearance is enabled. Hybrid has the same shape mapping but different scale curves/thresholds. Use immediate reset or allow realized mass to reach the threshold. Inspect all directions, tails, horns, ears, headgear, apparel, portraits, zoomed-out views and bed rendering.
3. Save mid-growth, reload, regress to zero, remove the hediff and switch profiles. Check Trep Chaos integration only after Growth Mass and HAR pass standalone. If head/addon alignment is wrong, test `inheritBodyScaleForHead=true` on the affected race rule and report screenshots/logs; that setting changes head behavior and is not a guarantee of attachment compatibility.
4. With HAR installed and another HAR race mod present, test an unsupported body type and ensure it preserves the original form. Check for new red errors before using a permanent save.

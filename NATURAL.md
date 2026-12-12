# Natural Growth

Enable **Natural Growth** in Growth Mass settings. It starts off. Appearance, metabolism, recreational exercise and inspection text have their own switches. This uses the existing Harmony and HAR dependencies. No other gameplay mod is required.

## Mod authors

[Defaults and examples](Defs/GrowthDefs/Natural.xml) live in GM_Natural. A reference human has a 60 kg baseline. The raw Mass stat base times race baseBodySize sets each pawn's nominal kilograms. All bands, bounds, curve inputs, thresholds and equilibrium band widths use reference kilograms. For a race with a 90 kg baseline, multiply those weights by 1.5.

The first matching population wins. Omitted races and sex match any. Insert specific rules **before** the last catch-all. A population without a match is excluded. For example, these are two separate list entries.

```xml
<li>
  <races><li>MyRace</li></races>
  <sex>Female</sex>
  <bands>
    <li><min>50</min><max>65</max><weight>3</weight></li>
    <li><min>65</min><max>85</max><weight>1</weight></li>
  </bands>
</li>
<li><races><li>OtherRace</li></races><eligible>false</eligible></li>
```

NaturalProfileDef selects by relative weight among profiles whose races list is empty or includes the pawn. Zero weight allows explicit assignment only. Copy a profile, give it a unique defName, and use any number of distinct GrowthStageDef references starting at zero. Enter at threshold and regress below exitThreshold. Set bodyType or maleBodyType and femaleBodyType on the stage. Hulk and custom BodyTypeDefs work through the same path. The existing race substitutions, stage-only overrides for sprites, allowlists and live HAR checks apply. Missing sprites keep the original body. Width, height and head curves continue independently unless the race inherits head scaling. Stage bodyScale, headScale and headOffset also apply. Optional stage notification uses the existing message fields and direction flags. Natural stages do not apply induced stat effects.

The single Thing.Ingested result adds nutrition to a saved pool. Every interval ticks, a fraction digests over digestionDays. Expenditure uses the pawn's fed food fall per day, basalFactor, individual metabolism (initially 1 ± variation) and a fraction of the activity difference from idle. Activity rules are ordered and match job and/or workType defNames. Sleep and enabled exercise take precedence. Unmatched jobs use aggressive mental state, walking or idle. Exercise weights the existing outdoor walk joy choice and respects its normal restrictions. kgPerNutrition converts net energy. returnRate nudges mass toward the initial range per day outside equilibriumBand. No hunger, food need, physical BodySize or job queue is written.

## GrowthAPI

- NaturalGrowthEnabled reports the global switch.
- GetNaturalGrowth(pawn) returns a nullable NaturalSnapshot, including suspended data. Fields are Kilograms, Baseline, Equilibrium, Metabolism, KgPerDay (smoothed), Profile and Stage.
- GetEffectiveBodyMass(pawn) returns nominal or active natural weight plus realized added physical growth. This excludes inventory, injuries and other stat adjustments. The game's Mass stat receives only the natural difference from baseline before the existing induced modifiers.
- SetNaturalWeight(pawn, kg, resetEquilibrium = false) clamps to racial bounds. SetMetabolism(pawn, factor) accepts finite positive factors. SetNaturalProfile(pawn, profile) checks race support and resets stage hysteresis. Call setters on the game thread with an eligible living adult and the feature enabled. They initialize as needed and throw for invalid inputs or unavailable simulation.

GetMass, GetRealizedMass, provider capacity and independent ownership keep their existing meanings. Induced scaling takes priority while realized growth is positive. A resolved induced sprite temporarily owns the body. When released, the current natural stage resumes.

## Saves and limits

State is deep-scribed with each pawn under gmNaturalGrowth. New adults generated with the feature active use the full distribution. Existing adults initialize on a staggered map update or meal, sampling inside their current sprite's range where possible. Unmatched shapes stay until a stage change. Turning off restores owned sprites and suspends the saved pool, weight and profile. Off-map simulation pauses to avoid charging for meals that world simulation may never report. Weight is retained through travel. Custom feeding that bypasses Thing.Ingested is invisible. The baseline is captured at assignment. Live race conversions and changes to the reference weight need separate migration review.

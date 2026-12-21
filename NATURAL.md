# Natural Growth

Enable **Natural Growth** in Growth Mass settings. It starts off. Appearance, metabolism, recreational exercise and inspection text have their own switches. This uses the existing Harmony and HAR dependencies. No other gameplay mod is required.

## Natural body profiles

| Active Biotech gene | Profile | Below 65 kg | From 65 kg | From 95 kg |
| --- | --- | --- | --- | --- |
| No active Body_Hulk, including games without Biotech | Standard (GM_Standard) | Thin | Male or Female | Fat |
| Body_Hulk active, including alongside other body genes | Hulk (GM_HulkBuild) | Thin | Male or Female | Hulk |

Adult female humans and all nine supported female Anthromorphs insert two stages between Female and the top stage on both profiles. Curvy enters at 75 kg and regresses below 72 kg. Extra Curvy enters at 85 kg and regresses below 82 kg. The optional `femaleHumanAdditions` list in each profile controls these thresholds. If either sprite is unsupported, the standard three stages apply. Male pawns keep the three stages above. A race rule can opt in with `useFemaleHumanStages` when HAR registers both shapes and the race supplies matching textures.

GrowthMass now owns the `Curvy` and `Curvy_Huge` body definitions and matching human textures. Update RaceSandbox alongside GrowthMass to avoid duplicate registration. Enable GrowthMass before opening saves that reference the original Curvy body. RimSprite Distribution can still target `Curvy` by name.

These entry weights are for a 60 kg baseline. The top stage lasts until weight falls below 92 kg, and normal lasts until below 62 kg. Both profiles use the same curves and metabolism. HAR still checks available sprites. The natural profile also supplies the visible sprite during induced growth.

Natural Growth checks genes at initialization, on reconciliation and on staggered updates, even with metabolism paused. Gene changes keep the saved weight, equilibrium, rate and reserves. Existing Slender and Stocky references are retained for loading only. When enabled, these migrate to the applicable profile and its Standard thresholds, which can change appearance.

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

NaturalProfileDef selects by relative weight among eligible profiles. An empty races list accepts all races. Optional bodyGene names a gene by defName. With requireGene true the gene must be active, and with false it must be absent or inactive. Omit bodyGene to ignore genes. Marking a profile retired prevents both automatic and manual selection. Zero weight allows explicit assignment only. Copy a profile, give it a unique defName, and use any number of distinct GrowthStageDef references starting at zero. Enter at threshold and regress below exitThreshold. Set bodyType or maleBodyType and femaleBodyType on the stage. Hulk and custom BodyTypeDefs work through the same path. The existing race substitutions, stage-only overrides for sprites, allowlists and live HAR checks apply. Missing sprites keep the original body. Width, height and head curves continue independently unless the race inherits head scaling. Stage bodyScale, headScale and headOffset also apply. Optional stage notification uses the existing message fields and direction flags. Natural stages do not apply induced stat effects.

The single Thing.Ingested result adds nutrition to a saved pool. Every interval ticks, a fraction digests over digestionDays. Expenditure uses the pawn's fed food fall per day, basalFactor, individual metabolism (initially 1 ± variation) and a fraction of the activity difference from idle. Activity rules are ordered and match job and/or workType defNames. Sleep and enabled exercise take precedence. Unmatched jobs use aggressive mental state, walking or idle. Exercise weights the existing outdoor walk joy choice and respects its normal restrictions. kgPerNutrition converts net energy. returnRate nudges mass toward the initial range per day outside equilibriumBand. No hunger, food need, physical BodySize or job queue is written.

## GrowthAPI

- NaturalGrowthEnabled reports the global switch.
- GetNaturalGrowth(pawn) returns a nullable NaturalSnapshot, including suspended data. Fields are Kilograms, Baseline, Equilibrium, Metabolism, KgPerDay (smoothed), Profile and Stage.
- GetEffectiveBodyMass(pawn) returns nominal or active natural weight plus realized added physical growth. This excludes inventory, injuries and other stat adjustments. The game's Mass stat receives only the natural difference from baseline before the existing induced modifiers.
- SetNaturalWeight(pawn, kg, resetEquilibrium = false) clamps to racial bounds. SetMetabolism(pawn, factor) accepts finite positive factors. SetNaturalProfile(pawn, profile) checks race and gene eligibility and resets stage hysteresis. Call setters on the game thread with an eligible living adult and the feature enabled. They initialize as needed and throw for invalid inputs or unavailable simulation.

GetMass, GetRealizedMass, provider capacity and independent ownership keep their existing meanings. Natural width, height and head scale are multiplied by the corresponding induced visual factors. The existing GetBodyScale and GetHeadScale APIs still report induced factors. The growth inspector shows combined values. Physical mass, BodySize and movement curves are unchanged.

## Induced checkpoints

Titan keeps the natural sprite. Bulk advances one visible step at 35% realized growth and two at 70%, dropping back below 65% and 30%. Hybrid advances at 30% and 65%, dropping back below 60% and 25%. The percentages use the current induced limit.

| Adult female human or Anthromorph | First checkpoint | Second checkpoint |
| --- | --- | --- |
| Thin | Female | Curvy |
| Female | Curvy | Extra Curvy |
| Curvy | Extra Curvy | Fat or Hulk |
| Extra Curvy | Fat or Hulk | Fat or Hulk |
| Fat or Hulk | Same | Same |

| Other supported adults | First checkpoint | Second checkpoint |
| --- | --- | --- |
| Thin | Normal | Fat or Hulk |
| Normal | Fat or Hulk | Fat or Hulk |
| Fat or Hulk | Same | Same |

The top sprite comes from the pawn's natural profile. The steps are relative to the current natural stage, so weight or gene changes can change appearance during growth. Induced mass never enters the natural weight calculation. With Natural Growth or appearance off, these checkpoints preserve the underlying sprite. HAR still gates the projected body. The underlying saved stage and its hysteresis are untouched. Old saves retain the same induced stage identifiers.

## Saves and limits

State is deep-scribed with each pawn under gmNaturalGrowth. New adults generated with the feature active use the full distribution. Existing adults initialize on a staggered map update or meal, sampling inside their current sprite's range where possible. Unmatched shapes stay until a stage change. Turning off restores owned sprites and suspends the saved pool, weight and profile. Off-map simulation pauses to avoid charging for meals that world simulation may never report. Weight is retained through travel. Custom feeding that bypasses Thing.Ingested is invisible. The load pass runs after provider registration. Returning pawns also reconcile at spawn. Neither path advances the metabolic clock. A saved body is released only while the pawn still wears the sprite GrowthMass applied. A different sprite is respected until a natural transition. Turning off appearance suspends shape and scaling while the mass adjustment continues. Turning off metabolism freezes the reserve and weight, including new food deposits. Turning off the master switch also removes natural mass contributions.

Existing natural records are reused. Race size or mass changes rescale weight, equilibrium and trend by the new-to-old baseline ratio and apply current limits. A replacement profile is drawn only if the existing one is unavailable or incompatible. Metabolism and nutrition are retained. Each staggered update checks eligibility and live HAR body support, even when metabolism is paused. Juveniles wait for adulthood. Changing referenceKg in an established save reinterprets reference thresholds and limits, so review the consequences before doing so.

## Tuning GM_Natural

| XML field | Units and effect |
| --- | --- |
| referenceKg, minKg, maxKg | Reference kg. Raise the reference to reduce the absolute scale of configured weights for a given race. Bounds clamp both current and equilibrium weight. |
| populations, bands | First matching race and sex rule. eligible=false excludes a group. Higher weight increases a band's relative frequency. Inside a band, min and max bound a uniform draw. |
| NaturalProfileDef.weight, races | Relative chance among compatible profiles, independent of the weight draw. An empty race list is universal. |
| threshold, exitThreshold | Reference kg. Wider gaps make reversals less frequent. An exit should sit above the preceding entry. |
| interval | Ticks between samples, staggered by pawn. A day has 60,000 ticks. Smaller intervals catch shorter jobs at higher cost. Default 600. |
| variation | Fractional spread of a uniform draw around 1. At 0.1 the range is 0.9 to 1.1. Higher individual rates burn more. |
| basalFactor | Multiplier on vanilla fed food fall. Lowered from 1.08 to 1.04 to reduce losses during ordinary activity. |
| activityShare | Fraction of the difference between the activity multiplier and 1 applied to cost. Lowered from 0.28 to 0.26 to moderate work costs and the sleep discount. |
| activities, sleep, idle, walking, combat, exercise | Relative expenditure multipliers. The first matching job or work type wins after sleep and exercise. Combat is the aggressive mental state fallback. Explicit attack jobs have separate rules. |
| walkChanceFactor | Relative weight of vanilla recreational walks when exercise is enabled. Larger values favor walks without scheduling them. |
| digestionDays | Time constant in days. About 63% of an ingested amount leaves the reserve within one time constant. Larger values smooth meals and increase the initial lag. |
| kgPerNutrition | Kg gained or lost per net unit of nutrition before correction. Larger values speed both directions. |
| equilibriumBand | Half-width around the individual anchor in reference kg. Reduced from 3 to 2 to start correcting drift earlier. |
| returnRate | Fraction per day of deviation outside the band removed before clamping. Raised from 0.025 to 0.04 to limit long-term drift. Upward correction is limited by digestion. |

## Developer tools

With developer mode enabled, select an adult and open the existing Growth Mass tools menu, then **Natural Growth…**. Inspection works on suspended records. The population summary uses initialized pawns on this map only. Trends are stored one-day exponential estimates, not forecasts. Recent nutrition and expenditure use the same decay period and start at zero for older saves.

Enable the master setting to initialize or edit natural characteristics. Use the sliders for absolute or relative weight, rate, equilibrium and reserve. Reserve edits are not recorded as meals. Select a compatible profile or reconcile after editing definitions. Reset uses the pawn's deterministic generation seed and the current distributions. Randomize uses a new seed. Both replace only the natural record and clear its reserve and trend. Simulate spends the current reserve at the current activity and hunger rate for 1–60 days with no new meals. It changes the pawn's natural state without advancing the world.

## Reproducing the balance matrix

From the mod root after a Release build, run the following commands.

```powershell
dotnet run --project Tests/SmokeTests.csproj -- ../..
dotnet run --project Tests/SmokeTests.csproj -- ../.. --balance .tmp/balance.csv
```

Use an existing output directory. The second command reads the shipped XML, calls the production integrator and writes 324 rows. It samples 15, 60 and 180 days for 50, 70 and 105 kg starts at the mean and both ends of the configured metabolic range. It models 8 hours asleep, 12 working and 4 idle. Research, Sow and Mine stand for the three work patterns. Starting reserves are empty.

Scarce, reference and abundant give fixed daily totals of 1.1, 1.6 and 2.2 nutrition in two equal portions. The meals scenario instead depletes a unit food need every 150 ticks at 1.6 per day. At 30% it queues a 0.9 nutrition meal after a modeled 2,100-tick delay, waiting until awake. These are controlled scenarios. Actual eating depends on job priorities, food access, bed, traits and genes. The game hook uses the full nutrition returned by Thing.Ingested, even when the vanilla food bar caps out.

Tests/LiveNatural.cs.txt is an opt-in test assembly source for a disposable installation only. It exercises native reloads, edits test pawns and changes test settings. Never compile it into the installed mod.

### Additional nutrition expenditure

Providers can call GrowthAPI.ReportNutritionExpenditure(pawn, amount) once after actually reducing the native food need for an extra physiological cost. Pass native nutrition units, excluding ordinary hunger. Do not report planned costs, forecasts or ingestion. The return value is the amount reflected in natural accounting. Nothing here changes hunger or induced growth.

With natural growth and metabolism enabled, the charge first cancels undigested nutrition. While spawned, any remainder is saved and included once in the next natural update. While unspawned, natural intake and metabolism pause, so only existing undigested nutrition is debited. Disabled metabolism, unsupported pawns and invalid amounts return zero. Older saves start with zero outstanding expenditure.

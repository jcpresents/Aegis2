# Growth provider and limit API (Phase 6C)

GrowthMass owns each pawn's transformation. The hediff stores independent growth, one requested mass per named provider, and each provider's optional capacity offer. Severity is the resolved target; `realizedMass` is the actual physical transformation.

## Profile policy

`GrowthProfileDef.limitPolicy` defaults to `ProfileOnly`. Without a rangeProvider its effective limit is the profile's base `Limit`; offers are saved but inactive. `AllowProviderExpansion` opts a profile into an effective limit equal to the greater of its base limit and all valid offers on that pawn. Independent growth remains capped at the base limit. Every external request is capped at the effective limit. Offers must be finite and strictly positive. No production profile opts in by default.

An authorized capacity offer establishes a shared physical ceiling for the pawn. It is not an exclusive allowance for the offering provider: another registered provider's request may use that ceiling under `AllowProviderExpansion`.

```xml
<!-- Set this inside a complete GrowthProfileDef. -->
<limitPolicy>AllowProviderExpansion</limitPolicy>
```

## Optional provider-relative progress

Add `<rangeProvider>your.package.id:subsystem</rangeProvider>` to a ProfileOnly profile to use one provider's positive offer for normalized curves while its request wins or ties a positive target. The provider owns its resource cap and should settle requests against it before publishing. GetMaxMass is the larger of the base and this offer. Only this provider can use the extra acceptance. Independent and other contributions retain their base limits. AllowProviderExpansion remains the separate shared policy.

GetTransformationRange returns the winning offer, even below base. Without a winning offer a named profile uses its base range. Both GetNormalized and GetRealizedNormalized clamp against this range. Timing for a named profile always uses base units per configured full duration. Enlarging the offer leaves the rate unchanged. A range-only change can refresh the stage without a MassChanged or EffectiveLimitChanged event. For measurements read the current range directly.

For first assignment, call GrowthAPI.TryInitialProfile(pawn, preference) from a generation postfix before growthmass.core finalizes the ordinary draw on GeneratePawn(PawnGenerationRequest). It returns false for existing automatic, explicit or race choices. A profile read can itself establish an automatic choice. Offer the preference before the first read. The selected automatic ID uses the existing gmInducedProfile save field.

## Public API

```csharp
GrowthAPI.RegisterProvider("your.package.id:subsystem");
float target = GrowthAPI.SetProviderGrowth(pawn, "your.package.id:subsystem", requestedKg, offeredCapacityKg);
float targetWithoutOffer = GrowthAPI.SetProviderGrowth(pawn, "your.package.id:subsystem", requestedKg, null);
float targetAfterWithdrawal = GrowthAPI.WithdrawProviderCapacity(pawn, "your.package.id:subsystem");
float targetAfterRelease = GrowthAPI.ReleaseProvider(pawn, "your.package.id:subsystem");
float baseLimit = GrowthAPI.GetBaseMaxMass(pawn);
float effectiveLimit = GrowthAPI.GetMaxMass(pawn);
float independentRequested = GrowthAPI.GetIndependentMass(pawn);
float independentAccepted = GrowthAPI.GetAcceptedIndependentMass(pawn);
float? offer = GrowthAPI.GetProviderOfferedCapacity(pawn, "your.package.id:subsystem");
IReadOnlyList<GrowthProviderContribution> providers = GrowthAPI.GetProviderContributions(pawn);
```

`SetProviderGrowth` changes request and offer atomically. Null withdraws the offer while retaining the request. `WithdrawProviderCapacity` changes only the offer. `ReleaseProvider` removes both. The Phase 6B `SetProviderMass` signature remains available and changes only the request, preserving any existing offer. `GetProviderMass` returns the uncapped request. A `GrowthProviderContribution` snapshot exposes read-only `ProviderId`, `RequestedMass`, `AcceptedMass`, and nullable `OfferedCapacity`; the collection is sorted by provider ID and cannot mutate saved state. Read and release operations on absent providers do not create a hediff.

Provider IDs are case-sensitive and have exactly one colon with nonempty namespace and purpose segments; segments accept letters, digits, dots, underscores and hyphens. Register at startup or in `LoadedGame`. Updates require registration and finite nonnegative requested mass. Identical updates have no limit or mass event. `EffectiveLimitChanged(Pawn, oldKg, newKg)` fires for effective limit transitions; `MassChanged` fires only when the resolved target changes, and `RealizedMassChanged` fires only when actual kilograms change.

`SetMass`, `AddMass`, `RemoveMass`, and developer controls operate on independent growth, capped by the base profile limit. `SetMassImmediate` advances instantly only when independent growth controls the target, or when no provider requests positive growth. A profile change clamps independent growth to its new base limit and resets stage hysteresis, while preserving external requests and offers. No callbacks into providers occur during mass or limit evaluation.

## Realized state and persistence

When a limit falls, the target is clamped immediately, but realized kilograms remain unchanged and regress through the configured duration. Normalized target and realized progress are bounded to `[0,1]`. Physical mass and absolute kilogram graphic conditions use actual realized kilograms; normalized curves, stages and conditional graphics use the current transformation range. A limit-only transition refreshes stage and graphics without a fabricated realized-mass event. Map graphics and portraits use the existing renderer dirty call.

The hediff saves `growthContributionVersion`, `independentGrowthMass`, `growthProviderMasses`, `realizedMass`, and `lastLimit`. A Phase 6B provider record without `offeredCapacity` loads with no offer. Older saves without ownership records initialize independent growth once from saved severity. Saved providers remain through deserialization so installed mods can register during startup or `LoadedGame`; GrowthMass removes unregistered requests and offers on the first playable update afterward. Registering later cannot restore a removed record. Restart after changing installed provider mods; hot removal is unsupported.

Direct severity writes bypass ownership and events. The next API mutation or profile change resolves from saved contributions. Historical Chaos growth cannot be assigned automatically to independent or external ownership; Chaos documents an explicit opt-in inspection and migration procedure for that ambiguity.

## Inspecting ownership in game

Enable Development mode, select an eligible pawn, and open the Growth inspector gizmo. It reports the selected profile and stage, target and realized kilograms, base and effective limits, realized normalized progress, independent requested and accepted kilograms, and a row for each provider's ID, requested and accepted kilograms, and capacity offer. The add, remove, and reset gizmos edit **independent** growth only. The immediate reset likewise cannot erase another provider's request. Save under a new name before changing a historical pawn's ownership; inspect each provider record and its source mod first. A legacy severity loaded as independent growth is ambiguous, so neither GrowthMass nor Chaos silently transfers it.

The resolved target is the largest of accepted independent growth and every accepted provider request. Requests are never summed. For example, independent 250 kg, provider A 500 kg and provider B 700 kg resolve to 700 kg, subject to the pawn's effective limit. A provider must register its stable ID before writing and must release its own record when its condition ends. Chaos registers `trep.chaos:psychic-overflow`; its combined psychic overflow requests the same number of growth kilograms and its overflow capacity is a separate offer. GrowthMass owns physical limits and interpolation; Chaos owns stored energy.

For a dedicated expanding profile, keep the definition inactive until explicitly installed and selected. A complete example lives in Chaos's `Examples/trep_ChaosGrowthProfile.xml`. The policy field is part of the profile definition:

```xml
<GrowthMass.GrowthProfileDef>
  <defName>MyExpandingProfile</defName>
  <label>expanding growth</label>
  <maxMass>1000</maxMass>
  <limitPolicy>AllowProviderExpansion</limitPolicy>
  <!-- Add valid stages and progression curves for the desired appearance. -->
</GrowthMass.GrowthProfileDef>
```

For conditional HAR graphics, a body addon's `<conditions>` list may contain the following alongside HAR race, gender, body-type or apparel conditions. The values use realized growth, not target mass:

```xml
<li Class="GrowthMass.ConditionGrowthState">
  <profile>GM_Bulk</profile>
  <minStage>GM_Broad</minStage>
  <minKg>400</minKg>
</li>
```

`minProgress` and `maxProgress` use realized kilograms divided by GetTransformationRange; changing an accepted capacity offer can therefore change eligibility without changing realized kilograms. Stage ranges follow numerically ordered profile checkpoints and their hysteresis. See `Examples/GM_ConditionalAddons.xml.disabled` for an inactive directional human addon with separate stage and kilogram examples. Removing the example patch restores production appearances.

## Load cleanup and undiscoverable pawns

The first playable update after a load removes unregistered provider records from pawns in `PawnsFinder.AllMapsWorldAndTemporary_AliveOrDead`. This covers ordinary map and world pawns but cannot guarantee discovery of a pawn owned inside another mod's nested or emergency holder. GrowthMass deliberately has no dependency on a containment mod. If a provider mod is removed while such a pawn is hidden, its stale record may survive the initial sweep. The conservative generic follow-up is a deferred, idempotent `CleanupPawnProviders(pawn)` at a normal pawn activation/ownership boundary after provider registration has finished, or an explicitly public cleanup method that a holder invokes when it releases a pawn. It must not purge records during deserialization or before installed mods can register, and it must not advance stasis-held pawns. This proposal is not implemented here; inspect a formerly hidden pawn after release before relying on an orphan request being gone.

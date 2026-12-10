# Growth provider and limit API (Phase 6C)

GrowthMass owns each pawn's transformation. The hediff stores independent growth, one requested mass per named provider, and each provider's optional capacity offer. Severity is the resolved target; `realizedMass` is the actual physical transformation.

## Profile policy

`GrowthProfileDef.limitPolicy` defaults to `ProfileOnly`. Its effective limit is the profile's base `Limit`; offers are saved but inactive. `AllowProviderExpansion` opts a profile into an effective limit equal to the greater of its base limit and all valid offers on that pawn. Independent growth remains capped at the base limit. Every external request is capped at the effective limit. Offers must be finite and strictly positive. No production profile opts in by default.

An authorized capacity offer establishes a shared physical ceiling for the pawn. It is not an exclusive allowance for the offering provider: another registered provider's request may use that ceiling under `AllowProviderExpansion`.

```xml
<!-- Set this inside a complete GrowthProfileDef. -->
<limitPolicy>AllowProviderExpansion</limitPolicy>
```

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

When a limit falls, the target is clamped immediately, but realized kilograms remain unchanged and regress through the configured duration. Normalized target and realized progress are bounded to `[0,1]`. Physical mass and absolute kilogram graphic conditions use actual realized kilograms; normalized curves and stage and conditional graphics use the current effective limit. A limit-only transition refreshes stage and graphics without a fabricated realized-mass event. Map graphics and portraits use the existing renderer dirty call.

The hediff saves `growthContributionVersion`, `independentGrowthMass`, `growthProviderMasses`, `realizedMass`, and `lastLimit`. A Phase 6B provider record without `offeredCapacity` loads with no offer. Older saves without ownership records initialize independent growth once from saved severity. Saved providers remain through deserialization so installed mods can register during startup or `LoadedGame`; GrowthMass removes unregistered requests and offers on the first playable update afterward. Registering later cannot restore a removed record. Restart after changing installed provider mods; hot removal is unsupported.

Direct severity writes bypass ownership and events. The next API mutation or profile change resolves from saved contributions. Historical Chaos growth cannot be assigned automatically to independent or external ownership; Chaos migration belongs to Phase 6D.

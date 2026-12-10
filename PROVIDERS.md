# Growth provider API (Phase 6B)

GrowthMass is the sole owner of the pawn's physical transformation. A pawn's `GM_GrowthMass` hediff stores independent growth and one requested mass per named provider. Its existing severity is the resolved target, and its `realizedMass` field continues to track actual transformation. Phase 6B resolves the largest contribution and caps it at the current profile limit. Provider capacity offers, alternate combination policies and normalized-limit transitions are deferred to Phase 6C.

Call this API on the game thread after referencing `GrowthMass.dll`:

```csharp
GrowthAPI.RegisterProvider("your.package.id:subsystem"); // once during startup or LoadedGame
float target = GrowthAPI.SetProviderMass(pawn, "your.package.id:subsystem", requestedKg);
float requested = GrowthAPI.GetProviderMass(pawn, "your.package.id:subsystem");
float targetAfterRelease = GrowthAPI.ReleaseProvider(pawn, "your.package.id:subsystem");
float independent = GrowthAPI.GetIndependentMass(pawn);
IReadOnlyList<GrowthProviderContribution> contributions = GrowthAPI.GetProviderContributions(pawn);
```

`GrowthProviderContribution` has read-only `ProviderId`, `RequestedMass`, and `AcceptedMass` properties. The list is a sorted snapshot; changing the pawn later does not change a previous snapshot. `AcceptedMass` is the requested mass capped at the current profile limit. `GetProviderMass` returns the uncapped request. Provider IDs are case-sensitive, stable across saves, and contain exactly one colon separating nonempty namespace and purpose segments. Each segment accepts letters, digits, dots, underscores and hyphens. Use a package ID as the namespace. Repeated registration is harmless. `SetProviderMass` requires prior registration, accepts only finite nonnegative kilograms, and replaces the previous request for that provider. `ReleaseProvider` and read operations do not create a hediff for an absent pawn/provider. `SetProviderMass` and `ReleaseProvider` return the resolved target in kilograms, like `SetMass`.

`SetMass`, `AddMass`, and `RemoveMass` modify only independent growth. Add/remove use the independent contribution as their starting point; a larger provider cannot alter their arithmetic. Existing `GetMass` and `GetNormalized` report the resolved target. `GetRealizedMass` and `GetRealizedNormalized` report actual transformation. Developer growth and reset controls use the independent API, so a reset does not erase provider requests. `SetMassImmediate` retains standalone instant growth/reset. With providers present it advances instantly only when independent growth strictly controls the resolved target (or no provider requests positive growth). An independent request shadowed by a provider does not accelerate that provider's transformation.

The hediff saves `growthContributionVersion`, `independentGrowthMass` and `growthProviderMasses` alongside the existing severity and realized mass. A pre-provider save has no version marker; on load, independent growth is initialized once from saved severity. A provider-aware save with zero independent growth retains zero. Saved provider requests are not discarded during deserialization. Installed providers must register during startup or their `LoadedGame` callback. On the first playable update after load, GrowthMass removes requests whose IDs were not registered; target resolution and ordinary timed regression then apply. Registering after this cleanup cannot recover an already removed request. No callbacks into providers occur during mass calculations or cleanup. Restart the game after changing the installed provider mod set; runtime hot removal is not a supported ownership transition.

Direct writes to hediff severity bypass ownership and `MassChanged`; a later API write or profile change will resolve from the saved contributions and overwrite such a write. Historical Chaos growth cannot be assigned reliably to either independent or external ownership here; that migration decision belongs to Phase 6D. This phase does not alter Chaos or offer external profile limits. A profile change can reduce independent growth to the new limit, as before, while a provider's larger requested amount remains stored for later profile expansion.

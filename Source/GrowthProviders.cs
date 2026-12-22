using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace GrowthMass
{
    // Saved with each pawn's growth hediff. Requested mass is never overwritten by
    // profile clamping, so a later profile change can accept more of the request.
    public sealed class GrowthProviderRecord : IExposable
    {
        public string id;
        public float requestedMass;
        // Zero means no offer, including saves written before capacity offers existed.
        public float offeredCapacity;
        public void ExposeData()
        {
            Scribe_Values.Look(ref id, "id");
            Scribe_Values.Look(ref requestedMass, "requestedMass", 0f);
            Scribe_Values.Look(ref offeredCapacity, "offeredCapacity", 0f);
        }
    }

    public sealed class GrowthProviderContribution
    {
        public string ProviderId { get; }
        public float RequestedMass { get; }
        public float AcceptedMass { get; }
        public float? OfferedCapacity { get; }
        internal GrowthProviderContribution(string id, float requested, float accepted, float offer)
        { ProviderId = id; RequestedMass = requested; AcceptedMass = accepted; OfferedCapacity = offer > 0f ? offer : (float?)null; }
    }

    public static partial class GrowthAPI
    {
        private static readonly HashSet<string> registeredProviders = new HashSet<string>(StringComparer.Ordinal);

        // Use a stable namespace such as "author.mod:subsystem". IDs are ordinal
        // and case-sensitive; registration belongs in startup or LoadedGame.
        internal static bool ValidProviderId(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            int colon = id.IndexOf(':');
            if (colon < 1 || colon == id.Length - 1 || id.IndexOf(':', colon + 1) >= 0) return false;
            for (int i = 0; i < id.Length; i++)
            {
                if (i == colon) continue;
                char c = id[i];
                if (!(char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-')) return false;
            }
            return true;
        }
        private static void CheckId(string id)
        {
            if (!ValidProviderId(id)) throw new ArgumentException("Expected a stable, namespaced provider ID such as author.mod:subsystem.", nameof(id));
        }
        public static void RegisterProvider(string providerId)
        {
            CheckId(providerId);
            registeredProviders.Add(providerId);
        }
        public static float SetProviderMass(Pawn pawn, string providerId, float kilograms)
        {
            CheckId(providerId);
            if (float.IsNaN(kilograms) || float.IsInfinity(kilograms) || kilograms < 0f)
                throw new ArgumentOutOfRangeException(nameof(kilograms), "Provider mass must be finite and nonnegative.");
            if (!registeredProviders.Contains(providerId)) throw new InvalidOperationException("Register the growth provider before updating a pawn.");
            var h = Ensure(pawn); float old = GetMass(pawn);
            h.SetProvider(providerId, kilograms);
            return ApplyTarget(pawn, h, old);
        }
        // Atomically replace a provider's request and capacity offer. Null withdraws its offer.
        public static float SetProviderGrowth(Pawn pawn, string providerId, float kilograms, float? offeredCapacity)
        {
            CheckId(providerId);
            if (float.IsNaN(kilograms) || float.IsInfinity(kilograms) || kilograms < 0f)
                throw new ArgumentOutOfRangeException(nameof(kilograms), "Provider mass must be finite and nonnegative.");
            if (offeredCapacity.HasValue && (float.IsNaN(offeredCapacity.Value) || float.IsInfinity(offeredCapacity.Value) || offeredCapacity.Value <= 0f))
                throw new ArgumentOutOfRangeException(nameof(offeredCapacity), "An offered capacity must be finite and positive.");
            if (!registeredProviders.Contains(providerId)) throw new InvalidOperationException("Register the growth provider before updating a pawn.");
            var h = Ensure(pawn);
            float old = GetMass(pawn), oldLimit = GetMaxMass(pawn);
            h.SetProvider(providerId, kilograms, offeredCapacity, true);
            return ApplyTarget(pawn, h, old, oldLimit);
        }
        public static float WithdrawProviderCapacity(Pawn pawn, string providerId)
        {
            CheckId(providerId);
            var h = Condition(pawn);
            if (h == null) return 0f;
            var record = h.ProviderMasses.FirstOrDefault(x => x.id == providerId);
            if (record == null || record.offeredCapacity == 0f) return GetMass(pawn);
            return SetProviderGrowth(pawn, providerId, record.requestedMass, null);
        }
        // Returns the requested amount, including any portion above the current limit.
        public static float GetProviderMass(Pawn pawn, string providerId)
        {
            CheckId(providerId);
            return Condition(pawn)?.ProviderMasses.FirstOrDefault(x => x.id == providerId)?.requestedMass ?? 0f;
        }
        // Returns the resolved target after releasing this provider, without creating a hediff.
        public static float ReleaseProvider(Pawn pawn, string providerId)
        {
            CheckId(providerId);
            var h = Condition(pawn);
            if (h == null) return 0f;
            float old = GetMass(pawn);
            float oldLimit = GetMaxMass(pawn);
            if (!h.RemoveProvider(providerId)) return old;
            return ApplyTarget(pawn, h, old, oldLimit);
        }
        public static float GetIndependentMass(Pawn pawn) => Condition(pawn)?.IndependentMass ?? 0f;
        public static float GetAcceptedIndependentMass(Pawn pawn) => Mathf.Min(GetIndependentMass(pawn), GetBaseMaxMass(pawn));
        public static float? GetProviderOfferedCapacity(Pawn pawn, string providerId)
        {
            CheckId(providerId);
            float capacity = Condition(pawn)?.ProviderMasses.FirstOrDefault(x => x.id == providerId)?.offeredCapacity ?? 0f;
            return capacity > 0f ? capacity : (float?)null;
        }
        public static IReadOnlyList<GrowthProviderContribution> GetProviderContributions(Pawn pawn)
        {
            var h = Condition(pawn);
            if (h == null) return Array.AsReadOnly(Array.Empty<GrowthProviderContribution>());
            float limit = GetMaxMass(pawn);
            return Array.AsReadOnly(h.ProviderMasses.OrderBy(x => x.id, StringComparer.Ordinal)
                .Select(x => new GrowthProviderContribution(x.id, x.requestedMass, Mathf.Min(x.requestedMass, ProviderLimit(pawn, x.id, limit)), x.offeredCapacity))
                .ToArray());
        }
        internal static void CleanupPawnProviders(Pawn pawn)
        {
            var h = Condition(pawn);
            if (h == null) return;
            float old = GetMass(pawn);
            float oldLimit = GetMaxMass(pawn);
            if (h.RemoveUnregisteredProviders(id => registeredProviders.Contains(id))) ApplyTarget(pawn, h, old, oldLimit);
            // A saved stage may predate the profile's range policy even when the offer is unchanged.
            if (GetProfile(pawn)?.rangeProvider != null) h.Refresh(false);
        }
        internal static void CleanupUnregisteredProviders()
        {
            // Run after LoadedGame callbacks, when installed mods have registered IDs.
            foreach (var pawn in PawnsFinder.AllMapsWorldAndTemporary_AliveOrDead.Distinct().ToList())
            {
                CleanupPawnProviders(pawn);
                NaturalHooks.Reconcile(pawn);
            }
        }
    }

    public sealed class GrowthProviderLifecycle : GameComponent
    {
        private bool cleanupPending;
        public GrowthProviderLifecycle(Game game) { }
        public override void LoadedGame() => cleanupPending = true;
        public override void GameComponentUpdate()
        {
            if (!cleanupPending || Current.ProgramState != ProgramState.Playing || LongEventHandler.AnyEventNowOrWaiting) return;
            cleanupPending = false;
            GrowthAPI.CleanupUnregisteredProviders();
        }
    }
}

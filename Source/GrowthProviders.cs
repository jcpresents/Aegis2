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
        public void ExposeData()
        {
            Scribe_Values.Look(ref id, "id");
            Scribe_Values.Look(ref requestedMass, "requestedMass", 0f);
        }
    }

    public sealed class GrowthProviderContribution
    {
        public string ProviderId { get; }
        public float RequestedMass { get; }
        public float AcceptedMass { get; }
        internal GrowthProviderContribution(string id, float requested, float accepted)
        { ProviderId = id; RequestedMass = requested; AcceptedMass = accepted; }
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
            if (!h.RemoveProvider(providerId)) return old;
            return ApplyTarget(pawn, h, old);
        }
        public static float GetIndependentMass(Pawn pawn) => Condition(pawn)?.IndependentMass ?? 0f;
        public static IReadOnlyList<GrowthProviderContribution> GetProviderContributions(Pawn pawn)
        {
            var h = Condition(pawn);
            if (h == null) return Array.AsReadOnly(Array.Empty<GrowthProviderContribution>());
            float limit = GetMaxMass(pawn);
            return Array.AsReadOnly(h.ProviderMasses.OrderBy(x => x.id, StringComparer.Ordinal)
                .Select(x => new GrowthProviderContribution(x.id, x.requestedMass, Mathf.Min(x.requestedMass, limit)))
                .ToArray());
        }
        internal static void CleanupPawnProviders(Pawn pawn)
        {
            var h = Condition(pawn);
            if (h == null) return;
            float old = GetMass(pawn);
            if (h.RemoveUnregisteredProviders(id => registeredProviders.Contains(id))) ApplyTarget(pawn, h, old);
        }
        internal static void CleanupUnregisteredProviders()
        {
            // Run after LoadedGame callbacks, when installed mods have registered IDs.
            foreach (var pawn in PawnsFinder.AllMapsWorldAndTemporary_AliveOrDead.Distinct().ToList())
                CleanupPawnProviders(pawn);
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

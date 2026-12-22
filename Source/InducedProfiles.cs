using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Verse;

namespace GrowthMass;

public static partial class GrowthAPI
{
    // Reserve the automatic slot only before the first draw. Never change a saved choice.
    public static bool TryInitialProfile(Pawn pawn, GrowthProfileDef preference) =>
        preference != null && IsEligible(pawn) && pawn.thingIDNumber > 0 &&
        GetRaceRule(pawn)?.defaultProfile == null && (GetCondition(pawn) as Hediff_GrowthMass)?.profile == null &&
        InducedProfiles.TryAssign(pawn, preference);
}

internal static class InducedProfiles
{
    // Keep the automatic choice independent of optional natural data and manual hediff overrides.
    private static readonly ConditionalWeakTable<Pawn, GrowthProfileDef> Choices = new();

    internal static bool TryAssign(Pawn pawn, GrowthProfileDef preference) => Choices.TryAdd(pawn, preference);

    internal static GrowthProfileDef For(Pawn pawn)
    {
        if (pawn?.def?.race?.Humanlike != true || pawn.thingIDNumber <= 0) return null;
        return Choices.GetValue(pawn, Assign);
    }

    private static GrowthProfileDef Assign(Pawn pawn)
    {
        // Older saves can request a profile before generation hooks run. Leave Verse.Rand untouched.
        int seed = Gen.HashCombineInt(Current.Game?.World?.info?.Seed ?? 0, pawn.thingIDNumber);
        double roll = new Random(seed).NextDouble();
        return Pick(DefDatabase<GrowthProfileDef>.AllDefsListForReading, roll)
            ?? GrowthSettingsDef.Current.defaultProfile;
    }

    internal static GrowthProfileDef Pick(List<GrowthProfileDef> profiles, double roll)
    {
        static double Weight(float value) => float.IsFinite(value) && value > 0 ? value : 0;
        double total = 0;
        foreach (var profile in profiles) total += Weight(profile.assignmentWeight);
        double remaining = total * roll;
        foreach (var profile in profiles)
        {
            remaining -= Weight(profile.assignmentWeight);
            if (remaining < 0) return profile;
        }
        return null;
    }

    internal static void Expose(Pawn pawn)
    {
        if (Scribe.mode != LoadSaveMode.Saving && Scribe.mode != LoadSaveMode.LoadingVars) return;
        string name = Scribe.mode == LoadSaveMode.Saving ? For(pawn)?.defName : null;
        Scribe_Values.Look(ref name, "gmInducedProfile");
        if (Scribe.mode == LoadSaveMode.LoadingVars && !string.IsNullOrEmpty(name)
            && DefDatabase<GrowthProfileDef>.GetNamedSilentFail(name) is { } saved)
            Choices.AddOrUpdate(pawn, saved);
    }
}

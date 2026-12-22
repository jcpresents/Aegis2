using System;
using System.Linq;
using System.Runtime.CompilerServices;
using RimWorld;
using Verse;

namespace GrowthMass;

public readonly record struct NaturalSnapshot(float Kilograms, float Baseline, float Equilibrium,
    float Metabolism, float KgPerDay, NaturalProfileDef Profile, GrowthStageDef Stage);

public static partial class GrowthAPI
{
    public static bool NaturalGrowthEnabled => NaturalMod.Options?.enabled == true;
    /// Report actual extra native food expenditure, once, after the caller debits the need.
    /// This does not change hunger, feed a pawn, or affect induced growth providers.
    public static float ReportNutritionExpenditure(Pawn pawn, float amount)
    {
        if (!NaturalGrowthEnabled || !NaturalMod.Options.metabolism || pawn == null ||
            !(amount > 0) || !float.IsFinite(amount)) return 0;
        var state = pawn.Spawned ? NaturalState.Ensure(pawn) : NaturalState.Active(pawn);
        return state?.SpendNutrition(amount, pawn.Spawned) ?? 0;
    }

    public static NaturalSnapshot? GetNaturalGrowth(Pawn p) => NaturalState.Get(p)?.Snapshot;
    public static float GetEffectiveBodyMass(Pawn p) =>
        (NaturalState.Active(p)?.kg ?? NaturalState.Baseline(p)) + GetAddedPhysicalMass(p);

    public static void SetNaturalWeight(Pawn p, float kg, bool resetEquilibrium = false)
    {
        if (!float.IsFinite(kg)) throw new ArgumentOutOfRangeException(nameof(kg));
        var state = NaturalState.Require(p);
        state.kg = state.Clamp(kg);
        if (resetEquilibrium) state.anchor = state.kg;
        state.Refresh(p);
    }

    public static void SetMetabolism(Pawn p, float factor)
    {
        if (!float.IsFinite(factor) || factor <= 0) throw new ArgumentOutOfRangeException(nameof(factor));
        NaturalState.Require(p).rate = factor;
    }

    public static void SetNaturalProfile(Pawn p, NaturalProfileDef profile)
    {
        if (profile == null || !profile.SupportsPawn(p)) throw new ArgumentException(nameof(profile));
        var state = NaturalState.Require(p);
        state.profile = profile;
        state.stage = null;
        state.preserve = false;
        state.Refresh(p, true);
    }
}

internal sealed class NaturalState : IExposable
{
    public NaturalState() { }
    // Lives and saves with the pawn, including while it is unspawned. No global pawn registry.
    internal static readonly ConditionalWeakTable<Pawn, NaturalState> States = new();
    internal float kg, anchor, rate = 1, baseline, intake, trend;
    internal NaturalProfileDef profile;
    internal GrowthStageDef stage;
    internal bool preserve;
    private BodyTypeDef original, applied, observed;
    private string raceName;
    private Gender? lastGender;
    internal float recentIntake, recentCost;
    private float extraCost;
    internal float SpendNutrition(float amount, bool simulating)
    {
        // Natural ingestion pauses off map. Only already recorded intake can overlap there.
        float reserved = Math.Min(intake, amount);
        intake -= reserved;
        if (simulating) extraCost += amount - reserved;
        return simulating ? amount : reserved;
    }
    internal BodyTypeDef Underlying(Pawn p) => original ??
        (GrowthAPI.GetCondition(p) as Hediff_GrowthMass)?.UnderlyingBody ?? p.story?.bodyType;
    private static NaturalSettingsDef Config => NaturalSettingsDef.Current;
    internal NaturalSnapshot Snapshot => new(kg, baseline, anchor, rate, trend, profile, stage);
    internal float ReferenceWeight => kg * Config.referenceKg / baseline;
    private float Scale(SimpleCurve curve, float factor) =>
        Math.Max(.01f, GrowthProfileDef.Eval(curve, ReferenceWeight) * factor);
    internal UnityEngine.Vector2 BodyScale => new(Scale(profile.width, stage?.bodyScale ?? 1),
        Scale(profile.height, stage?.bodyScale ?? 1));
    internal float HeadScale => Scale(profile.head, stage?.headScale ?? 1);
    internal float Clamp(float value) => Math.Clamp(value, Config.minKg * baseline / Config.referenceKg,
        Config.maxKg * baseline / Config.referenceKg);

    public void ExposeData()
    {
        Scribe_Values.Look(ref raceName, "raceName");
        Scribe_Values.Look(ref recentIntake, "recentIntake");
        Scribe_Values.Look(ref recentCost, "recentCost");
        Scribe_Defs.Look(ref observed, "observedBody");
        Scribe_Values.Look(ref kg, "kg");
        Scribe_Values.Look(ref anchor, "equilibrium");
        Scribe_Values.Look(ref baseline, "baseline");
        Scribe_Values.Look(ref rate, "metabolism", 1f);
        Scribe_Values.Look(ref intake, "nutrition");
        Scribe_Values.Look(ref extraCost, "extraNutritionCost");
        Scribe_Values.Look(ref trend, "trend");
        Scribe_Values.Look(ref preserve, "preserve");
        Scribe_Defs.Look(ref profile, "profile");
        Scribe_Defs.Look(ref stage, "stage");
        Scribe_Defs.Look(ref original, "original");
        Scribe_Defs.Look(ref applied, "applied");
    }

    internal static NaturalState Get(Pawn p) => p != null && States.TryGetValue(p, out var state) ? state : null;
    internal static NaturalState Active(Pawn p) => GrowthAPI.NaturalGrowthEnabled && Get(p) is { profile: not null } state
        && state.raceName == p.def.defName && state.profile.Supports(p.def) && Eligible(p) ? state : null;
    internal static NaturalState Visible(Pawn p) => NaturalMod.Options?.appearance == true ? Active(p) : null;
    internal static bool Eligible(Pawn p) => GrowthAPI.IsEligible(p) && !p.Dead && p.story != null
        && p.DevelopmentalStage == DevelopmentalStage.Adult && Config.Population(p)?.eligible == true;
    internal static float Baseline(Pawn p) => Math.Max(.01f, p.def.statBases.GetStatValueFromList(StatDefOf.Mass, Config.referenceKg)
        * p.RaceProps.baseBodySize);

    internal static NaturalState Require(Pawn p) => Ensure(p)
        ?? throw new InvalidOperationException("Natural Growth requires an eligible living adult and enabled settings.");

    internal void Migrate(float nominal)
    {
        float ratio = baseline > 0 && float.IsFinite(baseline) ? nominal / baseline : 1;
        baseline = nominal;
        kg = Clamp(kg * ratio);
        anchor = Clamp(anchor * ratio);
        trend *= ratio;
    }

    internal static NaturalState Ensure(Pawn p, bool generated = false, int? seed = null)
    {
        var state = Get(p);
        if (!GrowthAPI.NaturalGrowthEnabled || !Eligible(p))
        {
            state?.Suspend(p);
            return null;
        }
        if (state != null)
        {
            float nominal = Baseline(p);
            bool raceChanged = state.raceName != p.def.defName;
            bool changed = raceChanged || nominal != state.baseline || state.lastGender != p.gender;
            if (changed)
            {
                state.Migrate(nominal);
                state.lastGender = p.gender;
                state.raceName = p.def.defName;
                if (raceChanged) state.observed = null;
            }
            if (state.profile?.SupportsPawn(p) == true)
            {
                if (changed) state.Refresh(p, true);
                return state;
            }
        }
        var rules = Config.Population(p);
        if (rules.bands.Count == 0) { state?.Suspend(p); return null; }
        Rand.PushState(seed ?? Gen.HashCombineInt(p.thingIDNumber, 173925));
        try
        {
            if (!DefDatabase<NaturalProfileDef>.AllDefsListForReading.Where(x => x.SupportsPawn(p) && x.weight > 0)
                .TryRandomElementByWeight(x => x.weight, out var selected))
            {
                state?.Suspend(p);
                Log.WarningOnce("[Growth Mass] No selectable natural profile for " + p.def.defName, p.def.shortHash + 872034);
                return null;
            }
            if (state == null)
            {
                float nominal = Baseline(p);
                var band = rules.bands.RandomElementByWeight(x => x.weight);
                state = new NaturalState { baseline = nominal, profile = selected, raceName = p.def.defName, lastGender = p.gender,
                    rate = Rand.Range(1 - Config.variation, 1 + Config.variation) };
                float sample = Rand.Range(band.min, band.max);
                if (!generated)
                {
                    // Preserve special sprites until the next real stage transition.
                    var body = (GrowthAPI.GetCondition(p) as Hediff_GrowthMass)?.UnderlyingBody ?? p.story.bodyType;
                    var ordered = selected.StagesFor(p).OrderBy(x => x.threshold).ToArray();
                    int index = Array.FindIndex(ordered, x => ResolveBody(p, x.stage) == body);
                    // Both vanilla heavy sprites represent the same weight band.
                    if (index < 0 && (body == BodyTypeDefOf.Fat || body == BodyTypeDefOf.Hulk))
                        index = Array.FindIndex(ordered, x => x.stage.bodyType == BodyTypeDefOf.Fat ||
                            x.stage.bodyType == BodyTypeDefOf.Hulk);
                    if (index < 0) state.preserve = true;
                    else
                    {
                        float low = Math.Max(Config.minKg, ordered[index].threshold);
                        float high = index + 1 < ordered.Length ? ordered[index + 1].threshold - .01f : Config.maxKg;
                        if (high >= low && low <= Config.maxKg)
                        {
                            // Sample the conditional distribution instead of piling up at the threshold.
                            high = Math.Min(high, Config.maxKg);
                            float Overlap(WeightBand b) => b.min == b.max
                                ? (b.min >= low && b.min <= high ? b.weight : 0)
                                : b.weight * Math.Max(0, Math.Min(high, b.max) - Math.Max(low, b.min)) / (b.max - b.min);
                            sample = rules.bands.TryRandomElementByWeight(Overlap, out var match)
                                ? Rand.Range(Math.Max(low, match.min), Math.Min(high, match.max))
                                : Math.Clamp(sample, low, high);
                        }
                        else state.preserve = true;
                    }
                }
                state.anchor = state.kg = state.Clamp(sample * nominal / Config.referenceKg);
                States.Add(p, state);
            }
            else
            {
                // Keep the current side of a hysteresis boundary when only the sprite changes.
                var previous = state.profile?.StagesFor(p).Find(x => x.stage == state.stage);
                state.stage = previous == null ? null : selected.StagesFor(p).Find(x =>
                    x.threshold == previous.threshold && x.ExitThreshold == previous.ExitThreshold)?.stage;
                state.profile = selected;
                state.preserve = false;
                // Biotech may already have written a new underlying sprite during gene changes.
                if (state.applied != p.story.bodyType) state.original = state.applied = null;
                state.observed = null;
            }
            state.Refresh(p, true);
            return state;
        }
        finally { Rand.PopState(); }
    }

    internal static BodyTypeDef ResolveBody(Pawn p, GrowthStageDef stage)
    {
        if (stage == null) return null;
        var rule = GrowthRaceRules.Get(p);
        var body = rule == null ? stage.ResolveBody(p) : rule.ResolveBody(null, stage, p.gender);
        return GrowthRaceRules.AllowsBodyType(p.def, rule, body, true) ? body : null;
    }

    internal void Refresh(Pawn p, bool force = false)
    {
        var previous = stage;
        stage = profile.Resolve(p, ReferenceWeight, previous);
        if (previous != null && previous != stage) preserve = false;
        var growth = GrowthAPI.GetCondition(p) as Hediff_GrowthMass;
        if (growth != null && (growth.CurrentStage?.naturalStageSteps > 0 || GrowthAPI.GetProfile(p)?.shapeMode == ShapeMode.NaturalProgression)) growth.Refresh(false);
        if (growth?.OverridesBody != true) ApplyBody(p);
        if (force || previous != stage) p.Drawer?.renderer?.SetAllGraphicsDirty();
        if (previous != null && stage != previous && !force)
        {
            var n = stage?.notification;
            bool gain = profile.StagesFor(p).Find(x => x.stage == stage)?.threshold >
                profile.StagesFor(p).Find(x => x.stage == previous)?.threshold;
            if (n?.enabled == true && (!n.playerOnly || p.Faction == Faction.OfPlayer)
                && (gain ? n.notifyOnGrowth : n.notifyOnRegression))
            {
                string Format(string s) => s.Replace("{PAWN}", p.LabelShort.ToString())
                    .Replace("{STAGE}", stage.LabelCap.ToString()).Replace("{PROFILE}", profile.LabelCap.ToString())
                    .Replace("{MASS}", kg.ToString("0.##"));
                Find.LetterStack.ReceiveLetter(Format(n.label), Format(n.text), n.letterDef ?? LetterDefOf.NeutralEvent, p);
            }
        }
    }

    internal void Suspend(Pawn p)
    {
        if ((GrowthAPI.GetCondition(p) as Hediff_GrowthMass)?.OverridesBody == true) return;
        if (applied != null) ApplyBody(p);
    }

    internal void ReleaseBody(Pawn p)
    {
        if (original != null && p.story?.bodyType == applied)
        {
            // A race conversion can invalidate both saved sprites. Prefer a supported fallback.
            var bodies = GrowthRaceRules.GetHarBodyTypes(p.def);
            var rule = GrowthRaceRules.Get(p);
            bool Allowed(BodyTypeDef b) => GrowthRaceRules.AllowsBodyType(p.def, rule, b, true);
            p.story.bodyType = Allowed(original) ? original :
                bodies?.FirstOrDefault(Allowed) ?? rule?.allowedBodyTypes.FirstOrDefault(Allowed) ?? original;
        }
        original = applied = observed = null;
    }

    internal void ApplyBody(Pawn p)
    {
        if (p.story == null) return;
        var current = p.story.bodyType;
        if ((applied ?? observed) is { } expected && current != expected)
        {
            // A later body writer owns the replacement until the next natural transition.
            original = applied = null;
            preserve = true;
        }
        var target = !preserve && Visible(p) != null ? ResolveBody(p, stage) : null;
        if (target == null)
        {
            ReleaseBody(p);
        }
        else if (target != current)
        {
            original ??= current;
            p.story.bodyType = applied = target;
        }
        observed = p.story.bodyType;
        if (current != observed) p.Drawer?.renderer?.SetAllGraphicsDirty();
    }

    internal void Update(Pawn p, float days)
    {
        var food = p.needs?.food;
        // Check live HAR lists and external sprite edits even while metabolism is paused.
        if ((GrowthAPI.GetCondition(p) as Hediff_GrowthMass)?.OverridesBody != true) ApplyBody(p);
        if (food == null || !NaturalMod.Options.metabolism) return;
        float daily = food.FoodFallPerTickAssumingCategory(HungerCategory.Fed, true) * 60000;
        if (daily <= 0 || !float.IsFinite(daily)) return;
        Advance(Config, days, daily, Config.Activity(p));
        if (profile.Resolve(p, ReferenceWeight, stage) != stage) Refresh(p);
    }

    internal void Ingest(float nutrition)
    {
        intake += nutrition;
        recentIntake += nutrition;
    }

    internal void Advance(NaturalSettingsDef c, float days, float daily, float activity)
    {
        float digested = intake * (1 - MathF.Exp(-days / c.digestionDays));
        intake -= digested;
        float cost = daily * c.basalFactor * rate * (1 + c.activityShare * (activity - 1));
        if (extraCost > 0 && days > 0)
        {
            cost += extraCost / days;
            extraCost = 0;
        }
        float decay = MathF.Exp(-days);
        recentIntake *= decay;
        recentCost += (cost - recentCost) * (1 - decay);
        float scale = baseline / c.referenceKg;
        float deviation = kg - anchor;
        float correction = MathF.CopySign(Math.Max(0, Math.Abs(deviation) - c.equilibriumBand * scale), deviation);
        // Equilibrium can reduce a deficit but cannot create mass without nutrition.
        float energy = (digested - cost * days) * c.kgPerNutrition;
        float delta = energy - Math.Max(-digested * c.kgPerNutrition, correction * c.returnRate * days);
        float next = Math.Clamp(kg + delta, c.minKg * scale, c.maxKg * scale);
        trend += ((next - kg) / days - trend) * (1 - decay);
        kg = next;
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace GrowthMass;

public sealed class WeightBand
{
    public float min, max, weight = 1;
}

public sealed class NaturalPopulation
{
    public List<ThingDef> races = new();
    public Gender sex = Gender.None;
    public bool eligible = true;
    public List<WeightBand> bands = new();
    internal bool Matches(Pawn p) => (sex == Gender.None || sex == p.gender)
        && (races.Count == 0 || races.Contains(p.def));
}

public sealed class ActivityRule
{
    public string job, workType;
    public float multiplier = 1;
    internal bool Matches(Pawn p) => (job == null || p.CurJobDef?.defName == job)
        && (workType == null || p.CurJob?.workGiverDef?.workType?.defName == workType);
}

public sealed class NaturalSettingsDef : Def
{
    public static NaturalSettingsDef Current => DefDatabase<NaturalSettingsDef>.GetNamed("GM_Natural");
    public List<NaturalPopulation> populations = new();
    public List<ActivityRule> activities = new();
    public float referenceKg = 60, minKg = 38, maxKg = 160;
    public int interval = 600;
    public float variation = .1f, kgPerNutrition = .55f, basalFactor = 1.04f;
    public float activityShare = .26f, digestionDays = .5f, equilibriumBand = 2, returnRate = .04f;
    public float sleep = .5f, idle = 1, walking = 1.4f, combat = 3, exercise = 3.5f;
    public float walkChanceFactor = 1.5f;
    public string masterLabel, metabolismLabel, appearanceLabel, exerciseLabel, readoutLabel, readoutFormat;

    internal NaturalPopulation Population(Pawn p)
    {
        foreach (var rule in populations)
            if (rule.Matches(p)) return rule;
        return null;
    }
    internal float Activity(Pawn p)
    {
        if (!p.Awake()) return sleep;
        if (p.CurJobDef?.defName == "GoForWalk" && NaturalMod.Options.exercise) return exercise;
        foreach (var rule in activities)
            if (rule.Matches(p)) return rule.multiplier;
        if (p.InMentalState && p.MentalStateDef.IsAggro) return combat;
        return p.pather?.Moving == true ? walking : idle;
    }

    public override IEnumerable<string> ConfigErrors()
    {
        foreach (var error in base.ConfigErrors()) yield return error;
        if (interval < 1 || !Positive(referenceKg) || !Positive(minKg) || !Positive(maxKg) || maxKg <= minKg)
            yield return "Expected a positive interval and ordered positive mass bounds.";
        if (!Positive(digestionDays) || !Positive(basalFactor) || !Positive(kgPerNutrition)
            || !(variation >= 0 && variation < 1) || !(activityShare >= 0 && activityShare <= 1)
            || !Nonnegative(equilibriumBand) || !Nonnegative(returnRate))
            yield return "Invalid metabolic constants.";
        if (interval > 60000 || digestionDays * 60000 < interval || returnRate * interval > 60000)
            yield return "Update interval exceeds a day or a digestion/equilibrium time constant.";
        if (equilibriumBand >= maxKg - minKg)
            yield return "Equilibrium band spans the entire weight range.";
        if (populations.Count == 0 || populations.Take(populations.Count - 1).Any(x => x.sex == Gender.None && x.races.Count == 0))
            yield return "Define populations and place any catch-all last. Earlier matches hide later entries.";
        if (populations.Any(x => x.races.Any(r => r?.race?.Humanlike != true) ||
            x.bands.Any(b => b.min < minKg || b.max > maxKg)))
            yield return "Use humanlike races and keep starting bands within the weight bounds.";
        if (activities.GroupBy(x => (x.job, x.workType)).Any(g => g.Count() > 1))
            yield return "Duplicate activity rule. Only the first match is used.";
        if (populations.Any(x => x.eligible && (x.bands.Count == 0 || x.bands.Any(b =>
            !Positive(b.weight) || !Positive(b.min) || !Positive(b.max) || b.max < b.min))))
            yield return "Eligible populations require positive weighted ranges.";
        if (activities.Any(a => (a.job == null && a.workType == null) || !Nonnegative(a.multiplier))
            || !new[] { sleep, idle, walking, combat, exercise, walkChanceFactor }.All(Nonnegative))
            yield return "Invalid activity rule or multiplier.";
    }
    private static bool Nonnegative(float v) => float.IsFinite(v) && v >= 0;
    private static bool Positive(float v) => float.IsFinite(v) && v > 0;
}

public sealed class NaturalProfileDef : Def
{
    public float weight = 1;
    public List<ThingDef> races = new();
    public List<GrowthCheckpoint> stages = new();
    public List<GrowthCheckpoint> femaleHumanAdditions = new();
    private List<GrowthCheckpoint> femaleChain;
    public SimpleCurve width, height, head;

    internal List<GrowthCheckpoint> StagesFor(Pawn pawn)
    {
        if (femaleHumanAdditions.Count == 0 || pawn?.gender != Gender.Female ||
            pawn.DevelopmentalStage != DevelopmentalStage.Adult ||
            (pawn.def != ThingDefOf.Human && GrowthRaceRules.Get(pawn)?.useFemaleHumanStages != true))
            return stages;
        foreach (var entry in femaleHumanAdditions)
            if (NaturalState.ResolveBody(pawn, entry.stage) == null) return stages;
        return femaleChain ??= stages.Concat(femaleHumanAdditions).OrderBy(x => x.threshold).ToList();
    }
    // Use a name so a missing optional DLC never produces a cross-reference error.
    public string bodyGene;
    public bool requireGene, retired;
    public bool SupportsPawn(Pawn pawn)
    {
        if (retired || pawn == null || !Supports(pawn.def)) return false;
        if (bodyGene == null) return true;
        var gene = ModsConfig.BiotechActive ? DefDatabase<GeneDef>.GetNamedSilentFail(bodyGene) : null;
        return (gene != null && pawn.genes?.HasActiveGene(gene) == true) == requireGene;
    }
    public bool Supports(ThingDef race) => races.Count == 0 || races.Contains(race);
    public GrowthStageDef DisplayStage(GrowthStageDef current, int steps) => DisplayStage(null, current, steps);
    public GrowthStageDef DisplayStage(Pawn pawn, GrowthStageDef current, int steps)
    {
        var stages = StagesFor(pawn);
        // Only the display changes. Respect XML threshold order even for unsorted lists.
        GrowthCheckpoint at = null;
        foreach (var entry in stages)
            if (entry.stage == current) { at = entry; break; }
        if (at == null) return null;
        while (steps-- > 0)
        {
            GrowthCheckpoint next = null;
            foreach (var entry in stages)
                if (entry.threshold > at.threshold && (next == null || entry.threshold < next.threshold))
                    next = entry;
            if (next == null) break;
            at = next;
        }
        return at.stage;
    }

    public GrowthStageDef Resolve(float kg, GrowthStageDef previous = null) => Resolve(null, kg, previous);
    public GrowthStageDef Resolve(Pawn pawn, float kg, GrowthStageDef previous = null)
    {
        var stages = StagesFor(pawn);
        // Most samples remain in one band. Avoid sorting or allocating in that case.
        if (previous != null)
        {
            float entered = -1, exit = -1, highest = -1;
            foreach (var checkpoint in stages)
            {
                if (checkpoint.stage == previous)
                {
                    entered = checkpoint.threshold;
                    exit = checkpoint.ExitThreshold;
                }
                if (checkpoint.threshold <= kg) highest = Math.Max(highest, checkpoint.threshold);
            }
            if (entered >= 0 && kg >= exit && highest <= entered) return previous;
        }
        return GrowthProfileDef.ResolveStage(stages, kg, previous);
    }

    public override IEnumerable<string> ConfigErrors()
    {
        foreach (var error in base.ConfigErrors()) yield return error;
        if (races.Any(x => x?.race?.Humanlike != true) || races.Distinct().Count() != races.Count)
            yield return "Profile races must be distinct humanlike races.";
        foreach (var curve in new[] { width, height, head })
            if (curve != null && (curve.PointsCount == 0 || curve.Any(p => !float.IsFinite(p.x) || !float.IsFinite(p.y) || p.y <= 0)))
                yield return "Scale curves need finite points and strictly positive scale.";
        foreach (var error in ValidateStages(stages)) yield return error;
        if (femaleHumanAdditions.Count > 0)
            foreach (var error in ValidateStages(stages.Concat(femaleHumanAdditions).ToList())) yield return error;
    }

    private IEnumerable<string> ValidateStages(List<GrowthCheckpoint> stages)
    {
        var ordered = stages.OrderBy(x => x.threshold).ToArray();
        for (int i=1; i<ordered.Length; i++)
            if (ordered[i].ExitThreshold <= ordered[i-1].threshold)
                yield return "Exit thresholds must remain above the previous entry threshold to allow regression.";
        if (!float.IsFinite(weight) || weight < 0 || stages.Count == 0 ||
            stages.Any(x => x.stage == null || !float.IsFinite(x.threshold) || !float.IsFinite(x.ExitThreshold)
                || x.ExitThreshold < 0 || x.ExitThreshold > x.threshold)
            || stages.Min(x => x.threshold) != 0 || stages.Select(x => x.stage).Distinct().Count() != stages.Count
            || stages.Select(x => x.threshold).Distinct().Count() != stages.Count)
            yield return "Set nonnegative weight and unique stages with distinct thresholds starting at zero.";
    }
}

using System;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace GrowthMass;

public enum ShapeMode { ExplicitStages, NaturalProgression, PreserveShape }

public sealed class ShapeCompensation
{
    public BodyTypeDef bodyType;
    public SimpleCurve width, height, headOffsetX, headOffsetY;
    internal static bool Valid(SimpleCurve curve, bool positive)
    {
        if (curve == null) return true;
        float last = -1;
        foreach (var point in curve)
        {
            if (!(point.x >= 0 && point.x <= 1 && point.x > last) ||
                !float.IsFinite(point.y) || (positive && point.y <= 0)) return false;
            last = point.x;
        }
        return last >= 0;
    }
    internal bool Valid() => Valid(width, true) && Valid(height, true) &&
        Valid(headOffsetX, false) && Valid(headOffsetY, false);
}

public readonly record struct ShapeAdjustment(float Width, float Height, Vector2 Offset);

public readonly record struct VisualShape(BodyTypeDef Underlying, NaturalProfileDef Chain,
    float? Baseline, float? VirtualWeight, GrowthStageDef Stage, BodyTypeDef Body)
{
    internal BodyTypeDef Override => Body == Underlying ? null : Body;

    // Read only. In particular, never call Ensure or consume the simulation RNG.
    internal static VisualShape Resolve(Pawn p, GrowthProfileDef profile, Hediff_GrowthMass growth)
    {
        if (p?.story == null) return default;
        var state = NaturalState.Get(p);
        var body = state?.Underlying(p) ?? growth?.UnderlyingBody ?? p.story.bodyType;
        var visible = NaturalState.Visible(p);
        if (visible is { preserve: false })
            body = NaturalState.ResolveBody(p, visible.stage) ?? body;
        var keep = new VisualShape(body, null, null, null, null, body);
        if (body == null || !GrowthRaceRules.AllowsDevelopment(p.DevelopmentalStage,
            GrowthSettingsDef.Current.adultBodyChangesOnly)) return keep;

        NaturalProfileDef chain = visible?.profile;
        GrowthCheckpoint start = null;
        if (visible != null)
        {
            if (visible.preserve || NaturalState.ResolveBody(p, visible.stage) != body) return keep;
            start = chain.StagesFor(p).Find(x => x.stage == visible.stage);
        }
        else
        {
            // Prefer race-specific rules, then higher weight and stable ID. Ambiguous
            // mappings within a chain cannot tell us which checkpoint to start on.
            foreach (var candidate in DefDatabase<NaturalProfileDef>.AllDefsListForReading)
            {
                if (!(candidate.weight > 0) || !candidate.SupportsPawn(p)) continue;
                if (chain != null && !Preferred(candidate, chain)) continue;
                GrowthCheckpoint match = null;
                foreach (var entry in candidate.StagesFor(p))
                {
                    if (NaturalState.ResolveBody(p, entry.stage) != body) continue;
                    if (match != null) { match = null; break; }
                    match = entry;
                }
                if (match != null) { start = match; chain = candidate; }
            }
        }
        if (start == null) return keep;
        var entries = chain.StagesFor(p);
        float anchor = visible?.ReferenceWeight ?? start.threshold;
        if (visible == null)
        {
            float upper = float.PositiveInfinity;
            foreach (var entry in entries)
                if (entry.threshold > anchor) upper = Math.Min(upper, entry.threshold);
            float reference = NaturalSettingsDef.Current.referenceKg;
            if (reference > anchor && reference < upper) anchor = reference;
        }
        float progress = GrowthAPI.GetRealizedNormalized(p);
        float delta = progress > 0 && profile?.shapeMode == ShapeMode.NaturalProgression &&
            profile.shapeWeightCurve?.PointsCount > 0 ? profile.shapeWeightCurve.Evaluate(progress) : 0;
        float kg = anchor + (float.IsFinite(delta) ? Math.Max(0, delta) : 0);
        var previous = growth?.visualChain == chain && GrowthAPI.GetProfile(p) == profile ? growth?.visualStage : null;
        var stage = kg > anchor ? chain.Resolve(p, kg, previous ?? start.stage) : start.stage;
        // Keep the highest compatible checkpoint up to the hysteretic result.
        float limit = start.threshold;
        foreach (var entry in entries)
            if (entry.stage == stage) limit = entry.threshold;
        var best = start;
        var resolved = body;
        foreach (var entry in entries)
            if (entry.threshold > best.threshold && entry.threshold <= limit &&
                NaturalState.ResolveBody(p, entry.stage) is {} allowed)
            { best = entry; resolved = allowed; }
        return new(body, chain, anchor, kg, best.stage, resolved);
    }

    static bool Preferred(NaturalProfileDef a, NaturalProfileDef b)
    {
        if ((a.races.Count > 0) != (b.races.Count > 0)) return a.races.Count > 0;
        return a.weight != b.weight ? a.weight > b.weight : string.CompareOrdinal(a.defName, b.defName) < 0;
    }
}

public static partial class GrowthAPI
{
    public static VisualShape GetVisualShape(Pawn p)
    {
        var profile = GetProfile(p);
        var shape = VisualShape.Resolve(p, profile, Condition(p));
        if (profile?.shapeMode == ShapeMode.ExplicitStages && GetRealizedMass(p) > 0)
            return shape with { Stage = GetStage(p), Body = p.story?.bodyType };
        return shape;
    }

    public static ShapeAdjustment Compensation(Pawn p)
    {
        var rules = GetProfile(p)?.shapeCompensation;
        if (rules is { Count: > 0 } && GetRealizedMass(p) > 0)
            foreach (var rule in rules)
                if (rule.bodyType == p.story?.bodyType)
                {
                    float x = GetRealizedNormalized(p);
                    return new(GrowthProfileDef.Eval(rule.width, x), GrowthProfileDef.Eval(rule.height, x),
                        new Vector2(GrowthProfileDef.Eval(rule.headOffsetX, x, 0),
                            GrowthProfileDef.Eval(rule.headOffsetY, x, 0)));
                }
        return new(1, 1, Vector2.zero);
    }
}

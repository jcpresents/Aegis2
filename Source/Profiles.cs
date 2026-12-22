using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace GrowthMass
{
    public sealed class GrowthSettingsDef : Def
    {
        public float maxMass = 1000f;
        public GrowthProfileDef defaultProfile;
        public string massFormat = "{0:0.0} kg";
        public float devStep = 100f;
        public string addLabel = "Growth +{0} kg", removeLabel = "Growth -{0} kg", resetLabel = "Growth reset", profileLabel = "Growth profile: {0}";
        public string addDescription = "Increase growth mass.", removeDescription = "Decrease growth mass.", resetDescription = "Restore baseline mass.", profileDescription = "Choose a growth profile.";
        public int refreshInterval = 6;
        public float growthSeconds = 20f, regressionSeconds = 20f;
        public string toolsLabel = "DEV: Growth", toolsDescription = "Inspect growth, adjust mass or choose a profile.";
        public string inspectorLabel = "Growth inspector", inspectorDescription = "Inspect target and realized growth.";
        public string inspectorFormat = "Profile: {0} | Stage: {1} | Target: {2:0.0} kg | Realized: {3:0.0} kg | Limit: {4:0.0} kg | Body: {5:0.00} x {6:0.00} | Head: {7:0.00} | Added physical mass: {8:0.0} kg | Body size factor: {9:0.00}";
        public string limitInspectorFormat = "Policy: {0} | Base limit: {1:0.0} kg | Effective limit: {2:0.0} kg | Normalized: {3:P1} | Independent: requested {4:0.0} kg, accepted {5:0.0} kg";
        public string providerInspectorFormat = "Provider {0}: requested {1:0.0} kg, accepted {2:0.0} kg, offered capacity {3}";
        public string noCapacityLabel = "none";
        public string noneLabel = "None", instantResetLabel = "Reset immediately";
        public bool addGrowthToMassStat = true;
        public bool respectHarBodyTypes = true, adultBodyChangesOnly = true;
        public string raceInspectorFormat = "Race: {0} | Race rule: {1} | Current body: {2} | Stage body: {3} | Resolved body: {4} | Head mode: {5}";
        public string preserveBodyLabel = "Keep original body";
        public string headIndependentLabel = "Independent", headInheritLabel = "Inherit body";
        public override IEnumerable<string> ConfigErrors()
        {
            foreach (var error in base.ConfigErrors()) yield return error;
            if (maxMass <= 0 || float.IsNaN(maxMass) || float.IsInfinity(maxMass)) yield return "maxMass must be finite and positive.";
            if (defaultProfile == null) yield return "defaultProfile is required.";
            if (refreshInterval < 1) yield return "refreshInterval must be positive.";
        }
        public static GrowthSettingsDef Current => DefDatabase<GrowthSettingsDef>.GetNamed("GM_Settings");
    }
    public enum GrowthLimitPolicy { ProfileOnly, AllowProviderExpansion }
    public sealed class GrowthProfileDef : Def
    {
        public ShapeMode shapeMode;
        public SimpleCurve shapeWeightCurve;
        public List<ShapeCompensation> shapeCompensation = new();
        public float assignmentWeight; // zero opts out of automatic assignment
        public float maxMass; // zero inherits global
        public string rangeProvider; // Optional provider whose offer defines full transformation.
        public GrowthLimitPolicy limitPolicy = GrowthLimitPolicy.ProfileOnly;
        public float growthSeconds = -1f, regressionSeconds = -1f;
        public SimpleCurve physicalMassCurve, headOffsetXCurve, headOffsetYCurve;
        public SimpleCurve bodyScaleCurve, bodyWidthCurve, bodyHeightCurve, headScaleCurve, bodySizeCurve;
        public List<GrowthCheckpoint> stages = new List<GrowthCheckpoint>();
        public List<GrowthStatCurve> stats = new List<GrowthStatCurve>();
        public float Limit => maxMass > 0f ? maxMass : Mathf.Max(0.001f, GrowthSettingsDef.Current.maxMass);
        public GrowthStageDef Stage(float progress) => ResolveStage(stages, progress, null);
        internal static GrowthStageDef ResolveStage(List<GrowthCheckpoint> stages, float progress, GrowthStageDef previous)
        {
            if (progress <= 0f || previous == null) return AtThreshold(stages, progress);
            return Hysteresis(stages, progress, previous);
        }
        private static GrowthStageDef AtThreshold(List<GrowthCheckpoint> stages, float progress)
        {
            GrowthStageDef best = null; float threshold = float.NegativeInfinity;
            foreach (var entry in stages)
                if (entry.stage != null && entry.threshold <= progress && entry.threshold >= threshold)
                { best = entry.stage; threshold = entry.threshold; }
            return best;
        }
        public GrowthStageDef HystereticStage(float progress, GrowthStageDef previous)
        {
            return ResolveStage(stages, progress, previous);
        }
        private static GrowthStageDef Hysteresis(List<GrowthCheckpoint> stages, float progress, GrowthStageDef previous)
        {
            var ordered = stages.Where(x => x.stage != null).OrderBy(x => x.threshold).ToList();
            int index = ordered.FindIndex(x => x.stage == previous);
            if (index < 0) return AtThreshold(stages, progress);
            while (index + 1 < ordered.Count && progress >= ordered[index + 1].threshold) index++;
            while (index >= 0 && progress < ordered[index].ExitThreshold) index--;
            return index >= 0 ? ordered[index].stage : null;
        }
        public override IEnumerable<string> ConfigErrors()
        {
            foreach (var error in base.ConfigErrors()) yield return error;
            if (!Enum.IsDefined(shapeMode)) yield return "Unknown shape mode.";
            if (shapeMode == ShapeMode.NaturalProgression && (shapeWeightCurve == null ||
                !ShapeCompensation.Valid(shapeWeightCurve, false) || shapeWeightCurve.Any(p => p.y < 0) ||
                shapeWeightCurve.Evaluate(0) != 0))
                yield return "NaturalProgression requires nonnegative virtual kg starting at zero on [0,1].";
            if (shapeCompensation.Any(x => x?.bodyType == null || !x.Valid()) ||
                shapeCompensation.GroupBy(x => x?.bodyType).Any(x => x.Count() > 1))
                yield return "Use unique compensation bodies, positive scales and finite curves on [0,1].";
            if (rangeProvider != null && (!GrowthAPI.ValidProviderId(rangeProvider) || limitPolicy != GrowthLimitPolicy.ProfileOnly))
                yield return "rangeProvider requires a namespaced provider ID and ProfileOnly.";
            if (!float.IsFinite(assignmentWeight) || assignmentWeight < 0f) yield return "assignmentWeight must be finite and nonnegative.";
            if (float.IsNaN(maxMass) || float.IsInfinity(maxMass) || maxMass < 0) yield return "maxMass must be finite and nonnegative.";
            if (!Enum.IsDefined(typeof(GrowthLimitPolicy), limitPolicy)) yield return "Unknown growth limit policy.";
            if (stages.Any(x => x.stage == null || x.threshold < 0 || x.threshold > 1 || x.ExitThreshold < 0 || x.ExitThreshold > x.threshold || float.IsNaN(x.threshold) || float.IsNaN(x.ExitThreshold))) yield return "Invalid stage or threshold.";
            if (stages.GroupBy(x => x.threshold).Any(g => g.Count() > 1) || stages.GroupBy(x => x.stage).Any(g => g.Count() > 1)) yield return "Checkpoints must have unique thresholds and stages.";
        }
        public static float Eval(SimpleCurve curve, float progress, float fallback = 1f) => curve == null ? fallback : curve.Evaluate(progress);
    }
    public sealed class GrowthCheckpoint { public float threshold; public float exitThreshold = -1f; public float ExitThreshold => exitThreshold < 0f ? threshold : exitThreshold; public GrowthStageDef stage; }
    public sealed class GrowthStatCurve { public StatDef stat; public SimpleCurve factor, offset; }
    public sealed class GrowthStageDef : Def
    {
        public BodyTypeDef bodyType, maleBodyType, femaleBodyType;
        // Positive values advance the visible natural sprite without modifying saved weight or stage.
        public int naturalStageSteps;
        public float bodyScale = 1f, headScale = 1f, bodySizeMultiplier = 1f;
        public Vector2 headOffset;
        public float physicalMassFactor = 1f;
        public GrowthNotification exitNotification;
        public List<StatModifier> statFactors = new List<StatModifier>(), statOffsets = new List<StatModifier>();
        public GrowthNotification notification;
        public BodyTypeDef ResolveBody(Pawn pawn) => (pawn.gender == Gender.Female ? femaleBodyType : maleBodyType) ?? bodyType;
    }
    public sealed class GrowthNotification
    {
        public bool enabled = true, notifyOnGrowth = true, notifyOnRegression, playerOnly = true;
        public string label = "Transformation", text = "{PAWN} has entered {STAGE}.";
        public LetterDef letterDef;
    }
}

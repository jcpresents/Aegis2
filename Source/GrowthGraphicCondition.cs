using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml;
using AlienRace.ExtendedGraphics;
using UnityEngine;
using Verse;

namespace GrowthMass
{
    // HAR constructs this from <li Class="GrowthMass.ConditionGrowthState">.
    // No state is stored on the pawn: every answer comes from realized growth.
    public sealed class ConditionGrowthState : Condition
    {
        private static readonly List<ConditionGrowthState> registered = new List<ConditionGrowthState>();
        private string profile, stage, minStage, maxStage;
        private float? minKg, maxKg, minProgress, maxProgress;
        private bool invalidReferences;

        public override void LoadDataFromXmlCustom(XmlNode xmlRoot)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (XmlNode child in xmlRoot.ChildNodes)
            {
                if (child.NodeType != XmlNodeType.Element) continue;
                if (!seen.Add(child.Name)) throw new FormatException("Duplicate GrowthMass condition field: " + child.Name);
                string value = child.InnerText.Trim();
                if (value.Length == 0) throw new FormatException("Empty GrowthMass condition field: " + child.Name);
                switch (child.Name)
                {
                    case "profile": profile = value; break;
                    case "stage": stage = value; break;
                    case "minStage": minStage = value; break;
                    case "maxStage": maxStage = value; break;
                    case "minKg": minKg = ParseNumber(value, child.Name); break;
                    case "maxKg": maxKg = ParseNumber(value, child.Name); break;
                    case "minProgress": minProgress = ParseNumber(value, child.Name); break;
                    case "maxProgress": maxProgress = ParseNumber(value, child.Name); break;
                    default: throw new FormatException("Unknown GrowthMass condition field: " + child.Name);
                }
            }
            if (profile == null && stage == null && minStage == null && maxStage == null &&
                !minKg.HasValue && !maxKg.HasValue && !minProgress.HasValue && !maxProgress.HasValue)
                throw new FormatException("GrowthMass condition needs at least one selector.");
            if (stage != null && (minStage != null || maxStage != null))
                throw new FormatException("Use either stage or minStage/maxStage.");
            if ((minKg.HasValue && minKg < 0f) || (maxKg.HasValue && maxKg < 0f) ||
                (minKg.HasValue && maxKg.HasValue && minKg > maxKg))
                throw new FormatException("GrowthMass kilogram bounds must be nonnegative and ordered.");
            if ((minProgress.HasValue && (minProgress < 0f || minProgress > 1f)) ||
                (maxProgress.HasValue && (maxProgress < 0f || maxProgress > 1f)) ||
                (minProgress.HasValue && maxProgress.HasValue && minProgress > maxProgress))
                throw new FormatException("GrowthMass progress bounds must be in [0,1] and ordered.");
            registered.Add(this);
        }

        private static float ParseNumber(string text, string field)
        {
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float result) ||
                float.IsNaN(result) || float.IsInfinity(result))
                throw new FormatException("Invalid GrowthMass " + field + ": " + text);
            return result;
        }

        public override bool Satisfied(ExtendedGraphicsPawnWrapper wrapper, ref ResolveData data)
        {
            Pawn pawn = wrapper?.WrappedPawn;
            var hediff = GrowthAPI.GetCondition(pawn) as Hediff_GrowthMass;
            if (hediff == null) return false; // GetStage alone returns a default stage without the hediff.
            var currentProfile = GrowthAPI.GetProfile(pawn);
            float mass = GrowthAPI.GetRealizedMass(pawn);
            return Matches(currentProfile, GrowthAPI.GetStage(pawn), mass,
                GrowthAPI.GetRealizedNormalized(pawn));
        }

        internal bool Matches(GrowthProfileDef currentProfile, GrowthStageDef currentStage, float mass, float progress)
        {
            if (invalidReferences || currentProfile == null) return false;
            if (profile != null && currentProfile.defName != profile) return false;
            if (stage != null && currentStage?.defName != stage) return false;
            if (minStage != null || maxStage != null)
            {
                int position = StageIndex(currentProfile, currentStage?.defName);
                if (position < 0) return false;
                int minimum = minStage == null ? 0 : StageIndex(currentProfile, minStage);
                int maximum = maxStage == null ? int.MaxValue : StageIndex(currentProfile, maxStage);
                if (minimum < 0 || maximum < minimum || position < minimum || position > maximum) return false;
            }
            return (!minKg.HasValue || mass >= minKg.Value) && (!maxKg.HasValue || mass <= maxKg.Value) &&
                   (!minProgress.HasValue || progress >= minProgress.Value) &&
                   (!maxProgress.HasValue || progress <= maxProgress.Value);
        }

        // Match HystereticStage's numerical order without sorting or allocating per graphic evaluation.
        private static int StageIndex(GrowthProfileDef currentProfile, string name)
        {
            float threshold = 0f;
            bool found = false;
            foreach (var entry in currentProfile.stages)
                if (entry.stage?.defName == name) { threshold = entry.threshold; found = true; break; }
            if (!found) return -1;
            int rank = 0;
            foreach (var entry in currentProfile.stages)
                if (entry.stage != null && entry.threshold < threshold) rank++;
            return rank;
        }

        internal string ReferenceError(Func<string, GrowthProfileDef> getProfile,
            Func<string, GrowthStageDef> getStage)
        {
            var selected = profile == null ? null : getProfile(profile);
            if (profile != null && selected == null) return "unknown profile " + profile;
            foreach (string name in new[] { stage, minStage, maxStage })
                if (name != null && getStage(name) == null) return "unknown stage " + name;
            if (selected != null)
            {
                foreach (string name in new[] { stage, minStage, maxStage })
                    if (name != null && StageIndex(selected, name) < 0)
                        return "stage " + name + " is not in profile " + profile;
                if (minStage != null && maxStage != null &&
                    StageIndex(selected, minStage) > StageIndex(selected, maxStage))
                    return "stage bounds are reversed in profile " + profile;
            }
            return null;
        }

        internal static void ValidateLoadedReferences()
        {
            foreach (var condition in registered)
            {
                string error = condition.ReferenceError(
                    name => DefDatabase<GrowthProfileDef>.GetNamedSilentFail(name),
                    name => DefDatabase<GrowthStageDef>.GetNamedSilentFail(name));
                if (error == null) continue;
                condition.invalidReferences = true;
                Log.Error("[Growth Mass] Invalid HAR growth condition: " + error);
            }
        }

        internal static bool CrossedContinuousBoundary(GrowthProfileDef profile, GrowthStageDef oldStage,
            GrowthStageDef newStage, float oldMass, float newMass, float oldLimit, float newLimit)
        {
            if (profile == null || oldMass < 0f || (oldMass == newMass && oldLimit == newLimit) || registered.Count == 0) return false;
            foreach (var condition in registered)
            {
                if (!condition.minKg.HasValue && !condition.maxKg.HasValue &&
                    !condition.minProgress.HasValue && !condition.maxProgress.HasValue) continue;
                if (condition.Matches(profile, oldStage, oldMass, Mathf.Clamp01(oldMass / oldLimit)) !=
                    condition.Matches(profile, newStage, newMass, Mathf.Clamp01(newMass / newLimit))) return true;
            }
            return false;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using AlienRace;
using RimWorld;
using Verse;

namespace GrowthMass
{
    // Optional race rules may also target vanilla races; HAR supplies supported body types.
    public sealed class GrowthRaceRuleDef : Def
    {
        public List<ThingDef> races = new List<ThingDef>();
        public GrowthProfileDef defaultProfile;
        public List<BodyTypeDef> allowedBodyTypes = new List<BodyTypeDef>();
        public List<GrowthBodySubstitution> bodyTypeSubstitutions = new List<GrowthBodySubstitution>();
        public List<GrowthRaceStageRule> stageOverrides = new List<GrowthRaceStageRule>();
        // Opt in only: bypass the separate head scale/offset so head inherits root scaling.
        public bool inheritBodyScaleForHead;
        public bool useFemaleHumanStages;

        public GrowthRaceStageRule FindStageOverride(GrowthProfileDef profile, GrowthStageDef stage)
        {
            if (stage == null) return null;
            return stageOverrides.FirstOrDefault(x => x.stage == stage && x.profile != null && x.profile == profile)
                ?? stageOverrides.FirstOrDefault(x => x.stage == stage && x.profile == null);
        }
        public BodyTypeDef ResolveBody(GrowthProfileDef profile, GrowthStageDef stage, Gender gender)
        {
            if (stage == null) return null;
            var change = FindStageOverride(profile, stage);
            if (change?.preserveOriginalBody == true) return null;
            var body = (gender == Gender.Female ? change?.femaleBodyType : change?.maleBodyType)
                ?? change?.bodyType ?? (gender == Gender.Female ? stage.femaleBodyType : stage.maleBodyType) ?? stage.bodyType;
            if (body == null) return null;
            // One substitution, not a chain. A preserve rule explicitly returns baseline.
            var substitution = bodyTypeSubstitutions.FirstOrDefault(x => x.from == body);
            return substitution == null ? body : substitution.to;
        }
        public bool AllowsConfiguredBody(BodyTypeDef body) => body != null && (allowedBodyTypes.Count == 0 || allowedBodyTypes.Contains(body));
        public override IEnumerable<string> ConfigErrors()
        {
            foreach (var e in base.ConfigErrors()) yield return e;
            if (races.Count == 0 || races.Any(x => x?.race == null || !x.race.Humanlike)) yield return "races must contain humanlike race ThingDefs.";
            if (races.Count != races.Distinct().Count()) yield return "races contains duplicates.";
            if (allowedBodyTypes.Any(x => x == null) || allowedBodyTypes.Count != allowedBodyTypes.Distinct().Count()) yield return "allowedBodyTypes contains missing or duplicate entries.";
            if (bodyTypeSubstitutions.Any(x => x == null || x.from == null) || bodyTypeSubstitutions.Where(x => x != null).GroupBy(x => x.from).Any(g => g.Count() > 1)) yield return "Body substitutions require unique from body types; omitted to means preserve baseline.";
            if (stageOverrides.Any(x => x == null || x.stage == null || !Positive(x.bodyScaleFactor) || !Positive(x.headScaleFactor)) || stageOverrides.Where(x => x != null).GroupBy(x => (x.profile, x.stage)).Any(g => g.Count() > 1)) yield return "Stage overrides require unique profile/stage pairs and finite positive scale factors.";
        }
        private static bool Positive(float v) => v > 0f && !float.IsInfinity(v) && !float.IsNaN(v);
    }
    public sealed class GrowthBodySubstitution { public BodyTypeDef from, to; }
    public sealed class GrowthRaceStageRule
    {
        public GrowthProfileDef profile; // omitted = all profiles using this stage
        public GrowthStageDef stage;
        public bool preserveOriginalBody;
        public BodyTypeDef bodyType, maleBodyType, femaleBodyType;
        public float bodyScaleFactor = 1f, headScaleFactor = 1f;
    }

    internal static class GrowthRaceRules
    {
        private static readonly Lazy<Dictionary<ThingDef, GrowthRaceRuleDef>> Rules = new Lazy<Dictionary<ThingDef, GrowthRaceRuleDef>>(BuildRules);
        private static readonly HashSet<ThingDef> WarnedMissingHarBodies = new HashSet<ThingDef>();
        private static Dictionary<ThingDef, GrowthRaceRuleDef> BuildRules()
        {
            var rules = new Dictionary<ThingDef, GrowthRaceRuleDef>();
            foreach (var rule in DefDatabase<GrowthRaceRuleDef>.AllDefsListForReading.OrderBy(x => x.defName, StringComparer.Ordinal))
                foreach (var race in rule.races)
                    if (race != null && !rules.TryAdd(race, rule))
                        Log.Warning("[Growth Mass] Duplicate race rule for " + race.defName + "; using " + rules[race].defName + ".");
            return rules;
        }
        internal static void Initialize() { var rules = Rules.Value; }
        internal static GrowthRaceRuleDef Get(Pawn pawn) => pawn?.def != null && Rules.Value.TryGetValue(pawn.def, out var rule) ? rule : null;
        internal static GrowthProfileDef DefaultProfile(Pawn pawn) => Get(pawn)?.defaultProfile ?? InducedProfiles.For(pawn) ?? GrowthSettingsDef.Current.defaultProfile;
        internal static GrowthRaceStageRule Stage(Pawn pawn) => Get(pawn)?.FindStageOverride(GrowthAPI.GetProfile(pawn), GrowthAPI.GetStage(pawn));
        internal static bool IsHarRace(ThingDef race) => race is ThingDef_AlienRace;
        // Read the live HAR list; other mods may register body types after definitions load.
        internal static List<BodyTypeDef> GetHarBodyTypes(ThingDef race) =>
            (race as ThingDef_AlienRace)?.alienRace?.generalSettings?.alienPartGenerator?.bodyTypes;
        internal static bool AllowsBodyType(ThingDef race, GrowthRaceRuleDef rule, BodyTypeDef body, bool respectHarBodyTypes)
        {
            if (body == null || (rule != null && !rule.AllowsConfiguredBody(body))) return false;
            if (!respectHarBodyTypes || !IsHarRace(race)) return true;
            var supported = GetHarBodyTypes(race);
            if (supported == null || supported.Count == 0)
            {
                if (WarnedMissingHarBodies.Add(race))
                    Log.Warning("[Growth Mass] No HAR body types for " + race.defName + "; keeping original body shape unless HAR protection is disabled.");
                return false;
            }
            return supported.Contains(body);
        }
        internal static BodyTypeDef Resolve(Pawn pawn, GrowthProfileDef profile, GrowthStageDef stage)
        {
            if (pawn?.story == null || stage == null) return null;
            if (stage.naturalStageSteps > 0)
            {
                var natural = NaturalState.Visible(pawn);
                if (natural == null) return null;
                var display = natural.profile.DisplayStage(pawn, natural.stage, stage.naturalStageSteps);
                return NaturalState.ResolveBody(pawn, display);
            }
            var settings = GrowthSettingsDef.Current;
            if (!AllowsDevelopment(pawn.DevelopmentalStage, settings.adultBodyChangesOnly)) return null;
            var rule = Get(pawn);
            var body = rule == null ? stage.ResolveBody(pawn) : rule.ResolveBody(profile, stage, pawn.gender);
            return AllowsBodyType(pawn.def, rule, body, settings.respectHarBodyTypes) ? body : null;
        }
        internal static bool AllowsDevelopment(DevelopmentalStage stage, bool adultBodyChangesOnly) =>
            !adultBodyChangesOnly || stage == DevelopmentalStage.Adult;
    }
}

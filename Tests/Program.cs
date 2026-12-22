using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Xml;
using GrowthMass;
using HarmonyLib;
using AlienRace;
using AlienRace.ExtendedGraphics;
using RimWorld;
using Verse;

class Program
{
    public static bool SkipDirty() => false; // Headless test has no initialized rendering scheduler.
    static int Main(string[] args)
    {
        string game = Path.GetFullPath(args.Length > 0 ? args[0] : ".");
        bool balance = args.Length > 1 && args[1] == "--balance";
        string har = Path.GetFullPath(!balance && args.Length > 1 ? args[1] : Path.Combine(game, "../../workshop/content/294100/839005762/1.7/Assemblies/AlienRace.dll"));
        string harmony = Path.GetFullPath(!balance && args.Length > 2 ? args[2] : Path.Combine(game, "../../workshop/content/294100/2009463077/1.7/Assemblies/0Harmony.dll"));
        AssemblyLoadContext.Default.Resolving += (ctx, name) => {
            if (name.Name == "AlienRace") return ctx.LoadFromAssemblyPath(har);
            if (name.Name == "0Harmony") return ctx.LoadFromAssemblyPath(harmony);
            string file = Path.Combine(game, name.Name + ".dll");
            return File.Exists(file) ? ctx.LoadFromAssemblyPath(file) : null;
        };
        try {
            if (balance) Balance.Run(args[2]);
            else Run();
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("FAIL: " + name);
        Console.WriteLine("PASS: " + name);
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        NaturalTests.Run(Check);
        var pick = AccessTools.Method(typeof(GrowthAPI).Assembly.GetType("GrowthMass.InducedProfiles"), "Pick")
            .CreateDelegate<Func<List<GrowthProfileDef>, double, GrowthProfileDef>>();
        var pool = new List<GrowthProfileDef>();
        foreach (float weight in new[] { 0f, -1f, float.NaN, float.PositiveInfinity })
            pool.Add(new GrowthProfileDef { assignmentWeight = weight });
        Check(pick(pool, 0) == null, "no eligible weight requests global fallback");
        var firstChoice = new GrowthProfileDef { assignmentWeight = .5f };
        var secondChoice = new GrowthProfileDef { assignmentWeight = 1.5f };
        pool.Add(firstChoice);
        pool.Add(secondChoice);
        Check(pick(pool, 0) == firstChoice && pick(pool, .24999) == firstChoice
            && pick(pool, .25) == secondChoice && pick(pool, .99999) == secondChoice,
            "fractional 1 to 3 weights and exact boundary");
        firstChoice.assignmentWeight = 0;
        Check(pick(pool, 0) == secondChoice, "zero weight excludes a profile");
        var normal = new GrowthStageDef { defName = "Normal" };
        var broad = new GrowthStageDef { defName = "Broad" };
        var hulk = new GrowthStageDef { defName = "Hulk" };
        var profile = new GrowthProfileDef { defName = "TestProfile", maxMass = 1000 };
        profile.stages.Add(new GrowthCheckpoint { threshold = 0, stage = normal });
        profile.stages.Add(new GrowthCheckpoint { threshold = .35f, exitThreshold = .30f, stage = broad });
        profile.stages.Add(new GrowthCheckpoint { threshold = .70f, exitThreshold = .65f, stage = hulk });
        GrowthStageDef stage = null;
        foreach (var sample in new[] { (0f, normal), (350f, broad), (320f, broad), (300f, broad), (299f, normal), (700f, hulk), (650f, hulk), (649f, broad), (0f, normal) })
        {
            stage = profile.HystereticStage(sample.Item1 / 1000, stage);
            Check(stage == sample.Item2, "stage at " + sample.Item1 + " kg");
        }
        Check(profile.HystereticStage(1, normal) == hulk, "large jump reaches final stage");
        Check(profile.HystereticStage(.32f, null) == normal, "profile reset ignores previous hysteresis");
        Check(!profile.ConfigErrors().Any(), "valid profile accepted");
        profile.stages.Add(new GrowthCheckpoint { threshold = .7f, stage = hulk });
        Check(profile.ConfigErrors().Any(), "duplicate checkpoints rejected");
        var curve = new SimpleCurve(); curve.Add(new CurvePoint(0, 1)); curve.Add(new CurvePoint(1, 3));
        Check(Math.Abs(GrowthProfileDef.Eval(curve, .5f) - 2) < .0001, "actual game curve interpolation");
        Check(GrowthProfileDef.Eval(null, .5f) == 1, "neutral missing multiplier");
        Check(GrowthProfileDef.Eval(null, .5f, 0) == 0, "neutral missing offset");
        var fatBody = new BodyTypeDef { defName = "Fat" };
        var hulkBody = new BodyTypeDef { defName = "Hulk" };
        var thinBody = new BodyTypeDef { defName = "Thin" };
        broad.bodyType = fatBody; hulk.bodyType = hulkBody;
        var rule = new GrowthRaceRuleDef();
        rule.allowedBodyTypes.Add(fatBody);
        rule.bodyTypeSubstitutions.Add(new GrowthBodySubstitution { from = hulkBody, to = fatBody });
        Check(rule.ResolveBody(profile, hulk, Gender.Female) == fatBody, "race-specific Hulk substitution");
        Check(rule.AllowsConfiguredBody(fatBody) && !rule.AllowsConfiguredBody(hulkBody), "explicit body whitelist");
        rule.stageOverrides.Add(new GrowthRaceStageRule { stage = broad, preserveOriginalBody = true });
        Check(rule.ResolveBody(profile, broad, Gender.Male) == null, "stage may preserve baseline");
        rule.stageOverrides.Add(new GrowthRaceStageRule { profile = profile, stage = broad, femaleBodyType = thinBody });
        Check(rule.ResolveBody(profile, broad, Gender.Female) == thinBody, "profile-specific override wins; gender override selected");
        Check(rule.ResolveBody(profile, broad, Gender.Male) == fatBody, "missing gender override falls back to stage");
        Check(rule.ResolveBody(null, broad, Gender.Female) == null, "generic stage override for other profiles");
        Check(!rule.AllowsConfiguredBody(null), "null means no body swap");
        rule.bodyTypeSubstitutions.Add(new GrowthBodySubstitution { from = fatBody });
        Check(rule.ResolveBody(profile, broad, Gender.Male) == null, "substitution without target preserves baseline");
        Check(rule.ResolveBody(profile, hulk, Gender.Male) == fatBody, "substitutions are not chained");
        var rulesType = typeof(GrowthAPI).Assembly.GetType("GrowthMass.GrowthRaceRules");
        var staticFlags = BindingFlags.NonPublic | BindingFlags.Static;
        bool Allows(ThingDef race, GrowthRaceRuleDef restriction, BodyTypeDef body, bool protection) =>
            (bool)rulesType.GetMethod("AllowsBodyType", staticFlags).Invoke(null, new object[] { race, restriction, body, protection });
        bool Development(DevelopmentalStage age, bool adultOnly) =>
            (bool)rulesType.GetMethod("AllowsDevelopment", staticFlags).Invoke(null, new object[] { age, adultOnly });
        var custom = new BodyTypeDef { defName = "RegisteredCustomBody" };
        var alien = new ThingDef_AlienRace {
            defName = "TestAlien",
            alienRace = new ThingDef_AlienRace.AlienSettings {
                generalSettings = new GeneralSettings {
                    alienPartGenerator = new AlienPartGenerator { bodyTypes = new List<BodyTypeDef> { fatBody } }
                }
            }
        };
        Check((bool)rulesType.GetMethod("IsHarRace", staticFlags).Invoke(null, new object[] { alien }), "native HAR race detection");
        Check(Allows(alien, null, fatBody, true), "native HAR body-type discovery");
        var human = new ThingDef_AlienRace { defName = "Human", alienRace = alien.alienRace };
        Check(Allows(human, null, fatBody, true), "HAR-extended vanilla human uses native body list");
        alien.alienRace.generalSettings.alienPartGenerator.bodyTypes.Add(custom);
        Check(Allows(alien, null, custom, true), "newly registered custom body type is observed");
        Check(!Allows(alien, null, hulkBody, true), "unsupported HAR body type preserves baseline");
        var restricted = new GrowthRaceRuleDef(); restricted.allowedBodyTypes.Add(fatBody);
        Check(!Allows(alien, restricted, custom, true) && Allows(alien, restricted, fatBody, true), "explicit restrictions intersect HAR body types");
        Check(!Allows(alien, restricted, hulkBody, false) && Allows(alien, null, hulkBody, false), "disabled HAR protection retains explicit restrictions");
        alien.alienRace.generalSettings.alienPartGenerator.bodyTypes.Clear();
        Check(!Allows(alien, null, fatBody, true), "empty HAR body list preserves baseline");
        alien.alienRace.generalSettings.alienPartGenerator = null;
        Check(!Allows(alien, null, fatBody, true), "missing HAR body list preserves baseline");
        Check(Allows(new ThingDef(), null, custom, true), "non-HAR race keeps configured behavior");
        Check(!Development(DevelopmentalStage.Child, true) && !Development(DevelopmentalStage.Baby, true)
            && Development(DevelopmentalStage.Adult, true) && Development(DevelopmentalStage.Child, false), "juvenile body-change protection");
        var pawn = new Pawn(); pawn.story = new Pawn_StoryTracker(pawn); pawn.story.bodyType = fatBody;
        var condition = new Hediff_GrowthMass { pawn = pawn };
        typeof(Hediff_GrowthMass).GetField("originalBody", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(condition, fatBody);
        typeof(Hediff_GrowthMass).GetField("appliedBody", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(condition, hulkBody);
        pawn.story.bodyType = hulkBody;
        typeof(Hediff_GrowthMass).GetMethod("RestoreBody", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(condition, null);
        Check(pawn.story.bodyType == fatBody, "original body restored after rejected swap");
        Check(typeof(Hediff_GrowthMass).GetField("appliedBody", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(condition) == null,
            "restoration clears applied body state");
        var gizmos = typeof(GrowthAPI).Assembly.GetType("GrowthMass.Patches").GetMethod("Gizmos");
        Check(gizmos.GetParameters()[0].ParameterType == gizmos.ReturnType, "Harmony pass-through postfix result must be first parameter");
        GrowthGraphicChecks();
        ProviderTests.Run();
        var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        foreach (var type in new[] { typeof(PawnRenderNode), typeof(PawnRenderer), typeof(PawnDrawParms), typeof(HediffWithComps) })
        {
            foreach (var m in type.GetMethods(flags).Where(m => m.Name == "GetTransform" || m.Name == "ParallelGetPreRenderResults" || m.Name == "TickInterval"))
                Console.WriteLine("HOOK: " + type.Name + "." + m + " [" + string.Join(", ", m.GetParameters().Select(p => p.Name)) + "]");
            foreach (var f in type.GetFields(flags).Where(f => f.Name == "parent" || f.Name == "pawn")) Console.WriteLine("FIELD: " + type.Name + "." + f);
        }
    }

    static void GrowthGraphicChecks()
    {
        var normal = new GrowthStageDef { defName = "GM_Normal" };
        var broad = new GrowthStageDef { defName = "GM_Broad" };
        var hulk = new GrowthStageDef { defName = "GM_Hulk" };
        var bulk = new GrowthProfileDef { defName = "GM_Bulk", maxMass = 1000f };
        bulk.stages.Add(new GrowthCheckpoint { threshold = 0f, stage = normal });
        bulk.stages.Add(new GrowthCheckpoint { threshold = .35f, exitThreshold = .30f, stage = broad });
        bulk.stages.Add(new GrowthCheckpoint { threshold = .70f, exitThreshold = .65f, stage = hulk });
        var other = new GrowthProfileDef { defName = "Other", maxMass = 2000f };
        other.stages.AddRange(bulk.stages);
        ConditionGrowthState Parse(string content)
        {
            var xml = new XmlDocument(); xml.LoadXml("<li>" + content + "</li>");
            var result = new ConditionGrowthState(); result.LoadDataFromXmlCustom(xml.DocumentElement);
            return result;
        }
        var matches = typeof(ConditionGrowthState).GetMethod("Matches", BindingFlags.NonPublic | BindingFlags.Instance);
        bool Match(ConditionGrowthState c, GrowthProfileDef p, GrowthStageDef s, float kg) =>
            (bool)matches.Invoke(c, new object[] { p, s, kg, kg / p.Limit });
        var crossed = typeof(ConditionGrowthState).GetMethod("CrossedContinuousBoundary", BindingFlags.NonPublic | BindingFlags.Static);
        bool Cross(float before, float after) => (bool)crossed.Invoke(null,
            new object[] { bulk, broad, broad, before, after, bulk.Limit, bulk.Limit });
        var stageCondition = Parse("<profile>GM_Bulk</profile><minStage>GM_Broad</minStage>");
        Check(!Match(stageCondition, bulk, normal, 349f), "graphic absent before Broad");
        Check(Match(stageCondition, bulk, broad, 350f), "graphic appears on entering Broad");
        Check(Match(stageCondition, bulk, hulk, 700f), "graphic remains through Hulk");
        Check(Match(stageCondition, bulk, broad, 300f) && !Match(stageCondition, bulk, normal, 299f),
            "graphic follows stage hysteresis on exit");
        Check(!Match(stageCondition, other, broad, 700f), "profile selector excludes other profile");
        var kgCondition = Parse("<profile>GM_Bulk</profile><minKg>400</minKg>");
        Check(!Match(kgCondition, bulk, broad, 399f) && Match(kgCondition, bulk, broad, 400f),
            "realized kilograms independent of stage");
        Check(Cross(399f, 400f) && Cross(400f, 399f) && !Cross(401f, 402f),
            "graphic refresh only when continuous condition changes");
        var progressCondition = Parse("<minProgress>0.5</minProgress>");
        Check(Match(progressCondition, bulk, broad, 600f) && !Match(progressCondition, other, broad, 600f),
            "normalized progress uses each profile limit");
        Check(!Match(kgCondition, bulk, normal, 0f) && Match(kgCondition, bulk, hulk, 800f),
            "immediate growth and reset use realized mass");
        foreach (var bad in new[] { "", "<minKg>NaN</minKg>", "<minKg>-1</minKg>",
            "<minProgress>1.1</minProgress>", "<minKg>500</minKg><maxKg>400</maxKg>",
            "<stage>GM_Broad</stage><minStage>GM_Normal</minStage>", "<unknown>1</unknown>" })
        {
            bool rejected = false;
            try { Parse(bad); } catch (FormatException) { rejected = true; }
            Check(rejected, "invalid graphic condition rejected: " + bad);
        }
        var referenceCheck = typeof(ConditionGrowthState).GetMethod("ReferenceError", BindingFlags.NonPublic | BindingFlags.Instance);
        Func<string, GrowthProfileDef> profiles = name => name == "GM_Bulk" ? bulk : null;
        Func<string, GrowthStageDef> stages = name =>
            name == "GM_Normal" ? normal : name == "GM_Broad" ? broad : name == "GM_Hulk" ? hulk : null;
        string Error(string xml) => (string)referenceCheck.Invoke(Parse(xml), new object[] { profiles, stages });
        Check(Error("<profile>GM_Bulk</profile><minStage>GM_Broad</minStage>") == null,
            "valid graphic references accepted");
        Check(Error("<profile>MissingProfile</profile>")?.Contains("unknown profile") == true,
            "missing profile reference rejected");
        Check(Error("<stage>MissingStage</stage>")?.Contains("unknown stage") == true,
            "missing stage reference rejected");
        Check(Error("<profile>GM_Bulk</profile><minStage>GM_Hulk</minStage><maxStage>GM_Broad</maxStage>")?.Contains("reversed") == true,
            "reversed stage range rejected");
        bulk.stages.Reverse(); // XML order now Hulk, Broad, Normal.
        Check(bulk.HystereticStage(.35f, normal) == broad && bulk.HystereticStage(.70f, broad) == hulk &&
            bulk.HystereticStage(.30f, broad) == broad && bulk.HystereticStage(.299f, broad) == normal,
            "reordered checkpoints preserve progression and hysteresis");
        Check(Match(stageCondition, bulk, broad, 350f) && Match(stageCondition, bulk, hulk, 700f) &&
            !Match(stageCondition, bulk, normal, 0f), "reordered checkpoints preserve lower stage range");
        var upperRange = Parse("<profile>GM_Bulk</profile><maxStage>GM_Broad</maxStage>");
        Check(Match(upperRange, bulk, normal, 0f) && Match(upperRange, bulk, broad, 350f) &&
            !Match(upperRange, bulk, hulk, 700f), "reordered checkpoints preserve maximum stage selection");
        Check(Error("<profile>GM_Bulk</profile><minStage>GM_Hulk</minStage><maxStage>GM_Broad</maxStage>")?.Contains("reversed") == true &&
            Error("<profile>GM_Bulk</profile><minStage>GM_Normal</minStage><maxStage>GM_Broad</maxStage>") == null,
            "reordered checkpoints preserve reversed-range validation");
        var growthDef = new HediffDef { defName = GrowthAPI.DefName };
        DefDatabase<HediffDef>.Add(growthDef);
        Pawn MakePawn(string name, bool active)
        {
            var race = new ThingDef_AlienRace { defName = name,
                race = new RaceProperties { intelligence = Intelligence.Humanlike },
                alienRace = new ThingDef_AlienRace.AlienSettings {
                    generalSettings = new GeneralSettings { alienPartGenerator = new AlienPartGenerator() }
                } };
            var p = new Pawn { def = race };
            p.health = new Pawn_HealthTracker(p);
            if (active)
            {
                var h = new Hediff_GrowthMass { pawn = p, def = growthDef, profile = bulk, Severity = 600f };
                typeof(Hediff_GrowthMass).GetField("realizedMass", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(h, 300f);
                typeof(Hediff_GrowthMass).GetField("lastStage", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(h, normal);
                p.health.hediffSet.hediffs.Add(h);
            }
            return p;
        }
        var data = new ResolveData();
        Check(!stageCondition.Satisfied(new ExtendedGraphicsPawnWrapper(MakePawn("Human", false)), ref data),
            "pawn without GrowthMass never qualifies");
        Check(!kgCondition.Satisfied(new ExtendedGraphicsPawnWrapper(MakePawn("Human", true)), ref data),
            "target mass above threshold does not replace realized mass");
        foreach (var race in new[] { "Human", "CustomHarRace" })
        {
            var p = MakePawn(race, true);
            var h = (Hediff_GrowthMass)p.health.hediffSet.hediffs[0];
            typeof(Hediff_GrowthMass).GetField("realizedMass", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(h, 400f);
            typeof(Hediff_GrowthMass).GetField("lastStage", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(h, broad);
            Check(kgCondition.Satisfied(new ExtendedGraphicsPawnWrapper(p), ref data) &&
                stageCondition.Satisfied(new ExtendedGraphicsPawnWrapper(p), ref data),
                "growth conditions work for " + race);
        }
        DefDatabase<GrowthSettingsDef>.Add(new GrowthSettingsDef { defName = "GM_Settings", defaultProfile = bulk, maxMass = 1000f });
        var changing = MakePawn("Human", true);
        var growth = (Hediff_GrowthMass)GrowthAPI.GetCondition(changing);
        typeof(Hediff_GrowthMass).GetField("realizedMass", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(growth, 400f);
        typeof(Hediff_GrowthMass).GetField("lastStage", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(growth, broad);
        Check(stageCondition.Satisfied(new ExtendedGraphicsPawnWrapper(changing), ref data), "active profile qualifies before change");
        new Harmony("growthmass.smoketests.headless").Patch(
            AccessTools.Method(typeof(PawnRenderer), "SetAllGraphicsDirty"),
            prefix: new HarmonyMethod(typeof(Program), nameof(SkipDirty)));
        GrowthAPI.SetProfile(changing, other);
        Check(!stageCondition.Satisfied(new ExtendedGraphicsPawnWrapper(changing), ref data), "actual profile change removes eligibility");
        GrowthAPI.SetProfile(changing, bulk);
        Check(stageCondition.Satisfied(new ExtendedGraphicsPawnWrapper(changing), ref data), "actual profile restoration restores eligibility");
        var fatBody = new BodyTypeDef { defName = "Fat" };
        changing.story = new Pawn_StoryTracker(changing) { bodyType = fatBody };
        var art = new GrowthProfileDef { shapeMode = ShapeMode.PreserveShape, stages = bulk.stages };
        GrowthAPI.SetProfile(changing, art);
        float physical = GrowthAPI.GetAddedPhysicalMass(changing);
        float size = GrowthAPI.GetBodySizeFactor(changing);
        var width = new SimpleCurve { new CurvePoint(0,1), new CurvePoint(1,1.5f) };
        art.shapeCompensation.Add(new ShapeCompensation { bodyType = fatBody, width = width,
            headOffsetY = new SimpleCurve { new CurvePoint(0,0), new CurvePoint(1,-.5f) } });
        Check(changing.story.bodyType == fatBody && GrowthAPI.ResolveBodyType(changing,art,broad)==null &&
            Math.Abs(GrowthAPI.Compensation(changing).Width-1.2f)<.001f &&
            Math.Abs(GrowthAPI.Compensation(changing).Offset.y+.2f)<.001f &&
            GrowthAPI.GetAddedPhysicalMass(changing)==physical && GrowthAPI.GetBodySizeFactor(changing)==size,
            "preserve mode and interpolated compensation leave physical values intact");
        changing.health.hediffSet.hediffs.Remove(growth);
        growth.PostRemoved();
        Check(!stageCondition.Satisfied(new ExtendedGraphicsPawnWrapper(changing), ref data), "GrowthMass removal removes eligibility");
    }
}

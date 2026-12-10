using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using GrowthMass;
using AlienRace;
using RimWorld;
using Verse;

class Program
{
    static int Main(string[] args)
    {
        string game = Path.GetFullPath(args.Length > 0 ? args[0] : ".");
        string har = Path.GetFullPath(args.Length > 1 ? args[1] : Path.Combine(game, "../../workshop/content/294100/839005762/1.7/Assemblies/AlienRace.dll"));
        string harmony = Path.GetFullPath(args.Length > 2 ? args[2] : Path.Combine(game, "../../workshop/content/294100/2009463077/1.7/Assemblies/0Harmony.dll"));
        AssemblyLoadContext.Default.Resolving += (ctx, name) => {
            if (name.Name == "AlienRace") return ctx.LoadFromAssemblyPath(har);
            if (name.Name == "0Harmony") return ctx.LoadFromAssemblyPath(harmony);
            string file = Path.Combine(game, name.Name + ".dll");
            return File.Exists(file) ? ctx.LoadFromAssemblyPath(file) : null;
        };
        try { Run(); return 0; }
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
        var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        foreach (var type in new[] { typeof(PawnRenderNode), typeof(PawnRenderer), typeof(PawnDrawParms), typeof(HediffWithComps) })
        {
            foreach (var m in type.GetMethods(flags).Where(m => m.Name == "GetTransform" || m.Name == "ParallelGetPreRenderResults" || m.Name == "TickInterval"))
                Console.WriteLine("HOOK: " + type.Name + "." + m + " [" + string.Join(", ", m.GetParameters().Select(p => p.Name)) + "]");
            foreach (var f in type.GetFields(flags).Where(f => f.Name == "parent" || f.Name == "pawn")) Console.WriteLine("FIELD: " + type.Name + "." + f);
        }
    }
}

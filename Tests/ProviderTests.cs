using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml;
using AlienRace;
using AlienRace.ExtendedGraphics;
using GrowthMass;
using RimWorld;
using Verse;

static class ProviderTests
{
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("FAIL: " + name);
        Console.WriteLine("PASS: " + name);
    }
    static void Throws<T>(Action action, string name) where T : Exception
    {
        try { action(); }
        catch (T) { Check(true, name); return; }
        Check(false, name);
    }
    static Pawn Pawn(GrowthProfileDef profile, float severity = 0f)
    {
        var race = new ThingDef_AlienRace { defName = "ProviderTestHuman", race = new RaceProperties { intelligence = Intelligence.Humanlike },
            alienRace = new ThingDef_AlienRace.AlienSettings { generalSettings = new GeneralSettings { alienPartGenerator = new AlienPartGenerator() } } };
        var pawn = new Pawn { def = race };
        pawn.health = new Pawn_HealthTracker(pawn);
        var h = new Hediff_GrowthMass { pawn = pawn, def = DefDatabase<HediffDef>.GetNamed(GrowthAPI.DefName), profile = profile, Severity = severity };
        pawn.health.hediffSet.hediffs.Add(h);
        return pawn;
    }
    static Hediff_GrowthMass Hediff(Pawn pawn) => (Hediff_GrowthMass)GrowthAPI.GetCondition(pawn);
    static bool ConditionCrossed(GrowthProfileDef profile, GrowthStageDef stage, float before, float after, float oldLimit, float newLimit) =>
        (bool)typeof(ConditionGrowthState).GetMethod("CrossedContinuousBoundary", BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, new object[] { profile, stage, stage, before, after, oldLimit, newLimit });
    static bool ConditionMatches(ConditionGrowthState condition, GrowthProfileDef profile, GrowthStageDef stage, float mass, float progress) =>
        (bool)typeof(ConditionGrowthState).GetMethod("Matches", BindingFlags.NonPublic | BindingFlags.Instance)
            .Invoke(condition, new object[] { profile, stage, mass, progress });
    static void Advance(Pawn pawn, int ticks)
    {
        var h = Hediff(pawn);
        typeof(Hediff_GrowthMass).GetMethod("Advance", BindingFlags.NonPublic | BindingFlags.Instance)
            .Invoke(h, new object[] { ticks, false });
        typeof(Hediff_GrowthMass).GetMethod("Refresh", BindingFlags.NonPublic | BindingFlags.Instance)
            .Invoke(h, new object[] { true, false, false });
    }
    static Pawn RoundTrip(Pawn source, GrowthProfileDef profile, bool removeOwnershipFields = false)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "growth-provider-roundtrip.xml");
        try
        {
            var staticFlags = BindingFlags.Static | BindingFlags.NonPublic;
            var prefs = typeof(Prefs).GetField("data", staticFlags);
            if (prefs.GetValue(null) == null) prefs.SetValue(null, RuntimeHelpers.GetUninitializedObject(prefs.FieldType));
            foreach (var field in new[] { "saveDataPath", "modsFolderPath" })
                typeof(GenFilePaths).GetField(field, staticFlags).SetValue(null, AppContext.BaseDirectory);
            typeof(GenFilePaths).GetField("officialModsFolderPath", staticFlags).SetValue(null,
                Path.Combine(AppContext.BaseDirectory, "Data"));
            var types = new List<Type>(typeof(Pawn).Assembly.GetTypes());
            types.AddRange(typeof(GrowthAPI).Assembly.GetTypes());
            typeof(GenTypes).GetField("allTypesCached", staticFlags).SetValue(null, types);
            Scribe.saver.InitSaving(path, "growth_provider_test");
            Hediff(source).ExposeData();
            Scribe.saver.FinalizeSaving();
            if (removeOwnershipFields)
            {
                var xml = new XmlDocument(); xml.Load(path);
                foreach (var key in new[] { "growthContributionVersion", "independentGrowthMass", "growthProviderMasses" })
                {
                    var node = xml.DocumentElement.SelectSingleNode(key);
                    if (node != null) xml.DocumentElement.RemoveChild(node);
                }
                xml.Save(path);
            }
            var loaded = Pawn(profile);
            Scribe.loader.InitLoading(path);
            Hediff(loaded).ExposeData();
            Scribe.loader.FinalizeLoading();
            return loaded;
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
    public static void Run()
    {
        var normal = new GrowthStageDef { defName = "ProviderNormal" };
        var broad = new GrowthStageDef { defName = "ProviderBroad" };
        var profile = new GrowthProfileDef { defName = "ProviderProfile", maxMass = 1000f, growthSeconds = 20f, regressionSeconds = 20f };
        Check(profile.limitPolicy == GrowthLimitPolicy.ProfileOnly, "ProfileOnly is the default limit policy");
        profile.stages.Add(new GrowthCheckpoint { threshold = 0f, stage = normal });
        profile.stages.Add(new GrowthCheckpoint { threshold = .35f, stage = broad });
        var small = new GrowthProfileDef { defName = "ProviderSmall", maxMass = 600f, growthSeconds = 20f, regressionSeconds = 20f };
        small.stages.AddRange(profile.stages);
        const string alpha = "tests.growthmass:alpha", beta = "tests.growthmass:beta";
        GrowthAPI.RegisterProvider(alpha);
        GrowthAPI.RegisterProvider(alpha);
        GrowthAPI.RegisterProvider(beta);
        GrowthAPI.RegisterProvider("tests.growthmass:later");
        GrowthAPI.RegisterProvider("tests.growthmass:earlier");
        Check(GrowthAPI.GetIndependentMass(null) == 0f && GrowthAPI.GetProviderContributions(null).Count == 0 &&
            GrowthAPI.ReleaseProvider(null, alpha) == 0f, "read and release absent provider do not create a hediff");
        foreach (var bad in new[] { null, "", "provider", ":name", "mod:", "mod:name:other", "mod:bad name" })
            Throws<ArgumentException>(() => GrowthAPI.RegisterProvider(bad), "invalid provider ID rejected: " + (bad ?? "null"));
        var p = Pawn(profile);
        Check(GrowthAPI.SetMass(p, 500f) == 500f && GrowthAPI.GetIndependentMass(p) == 500f && GrowthAPI.GetMass(p) == 500f,
            "standalone independent growth controls the target");
        int massEvents = 0, realizedEvents = 0;
        Action<Pawn,float,float> mass = (pawn, old, now) => { if (pawn == p) massEvents++; };
        Action<Pawn,float,float> realized = (pawn, old, now) => { if (pawn == p) realizedEvents++; };
        GrowthAPI.MassChanged += mass; GrowthAPI.RealizedMassChanged += realized;
        try
        {
            Check(GrowthAPI.SetProviderMass(p, alpha, 800f) == 800f && GrowthAPI.GetMass(p) == 800f &&
                GrowthAPI.GetIndependentMass(p) == 500f && GrowthAPI.GetProviderMass(p, alpha) == 800f,
                "independent 500 and external 800 resolve to 800");
            var snapshot = GrowthAPI.GetProviderContributions(p);
            Check(snapshot.Count == 1 && snapshot[0].ProviderId == alpha && snapshot[0].RequestedMass == 800f &&
                snapshot[0].AcceptedMass == 800f, "provider snapshot records requested and accepted mass");
            Throws<NotSupportedException>(() => ((IList<GrowthProviderContribution>)snapshot)[0] = null,
                "provider snapshot cannot expose mutable collection state");
            GrowthAPI.SetProviderMass(p, alpha, 800f);
            GrowthAPI.SetProviderMass(p, beta, 700f);
            Check(massEvents == 1 && realizedEvents == 0, "identical and shadowed updates do not raise target or realized events");
            Check(snapshot.Count == 1 && snapshot[0].RequestedMass == 800f,
                "earlier provider snapshot remains unchanged after new updates");
            Check(GrowthAPI.AddMass(p, 100f) == 800f && GrowthAPI.GetIndependentMass(p) == 600f &&
                GrowthAPI.RemoveMass(p, 50f) == 800f && GrowthAPI.GetIndependentMass(p) == 550f,
                "independent additions and removals ignore larger provider target");
            Check(GrowthAPI.SetMass(p, 0f) == 800f && GrowthAPI.GetIndependentMass(p) == 0f,
                "independent reset retains external growth");
            Check(GrowthAPI.ReleaseProvider(p, beta) == 800f && GrowthAPI.ReleaseProvider(p, alpha) == 0f && massEvents == 2,
                "provider release restores independent target and fires only for resolved changes");
            GrowthAPI.SetMass(p, 500f);
            GrowthAPI.SetProviderMass(p, alpha, 800f);
            Advance(p, 1200);
            Check(GrowthAPI.GetRealizedMass(p) == 800f && realizedEvents > 0, "realized mass follows normal interpolation");
            int eventsBefore = realizedEvents;
            GrowthAPI.SetProviderMass(p, beta, 100f);
            Check(realizedEvents == eventsBefore, "shadowed provider update leaves physical state untouched");
            GrowthAPI.ReleaseProvider(p, alpha);
            Advance(p, 60);
            Check(GrowthAPI.GetMass(p) == 500f && GrowthAPI.GetRealizedMass(p) < 800f && GrowthAPI.GetRealizedMass(p) > 500f,
                "provider release regresses smoothly toward independent growth");
            GrowthAPI.ReleaseProvider(p, beta);
        }
        finally { GrowthAPI.MassChanged -= mass; GrowthAPI.RealizedMassChanged -= realized; }
        var restored = Pawn(profile);
        GrowthAPI.SetMass(restored, 500f); GrowthAPI.SetProviderMass(restored, alpha, 800f);
        Check(GrowthAPI.ReleaseProvider(restored, alpha) == 500f && GrowthAPI.GetIndependentMass(restored) == 500f,
            "releasing the sole 800 kg provider restores 500 kg independent target");
        var orderedA = Pawn(profile); var orderedB = Pawn(profile);
        GrowthAPI.SetProviderMass(orderedA, alpha, 200f); GrowthAPI.SetProviderMass(orderedA, beta, 700f);
        GrowthAPI.SetProviderMass(orderedB, beta, 700f); GrowthAPI.SetProviderMass(orderedB, alpha, 200f);
        Check(GrowthAPI.GetMass(orderedA) == 700f && GrowthAPI.GetMass(orderedB) == 700f &&
            GrowthAPI.GetProviderContributions(orderedA).Select(x => x.ProviderId).SequenceEqual(
                GrowthAPI.GetProviderContributions(orderedB).Select(x => x.ProviderId)), "provider update order does not change resolution or snapshot order");
        var registeredReverse = Pawn(profile);
        GrowthAPI.SetProviderMass(registeredReverse, "tests.growthmass:earlier", 700f);
        GrowthAPI.SetProviderMass(registeredReverse, "tests.growthmass:later", 200f);
        Check(GrowthAPI.GetMass(registeredReverse) == 700f,
            "provider registration order does not change largest-contribution resolution");
        var limited = Pawn(profile);
        GrowthAPI.SetProviderMass(limited, alpha, 1200f);
        Check(GrowthAPI.GetProviderMass(limited, alpha) == 1200f && GrowthAPI.GetMass(limited) == 1000f &&
            GrowthAPI.GetProviderContributions(limited)[0].AcceptedMass == 1000f, "request above profile limit is retained separately from accepted mass");
        GrowthAPI.SetMass(limited, 500f);
        int profileEvents = 0, limitTargetEvents = 0;
        Action<Pawn,GrowthProfileDef,GrowthProfileDef> profileChanged = (pawn, old, now) => { if (pawn == limited) profileEvents++; };
        Action<Pawn,float,float> limitTargetChanged = (pawn, old, now) => { if (pawn == limited) limitTargetEvents++; };
        GrowthAPI.ProfileChanged += profileChanged; GrowthAPI.MassChanged += limitTargetChanged;
        GrowthAPI.SetProfile(limited, small);
        Check(GrowthAPI.GetMass(limited) == 600f && GrowthAPI.GetProviderMass(limited, alpha) == 1200f &&
            GrowthAPI.GetIndependentMass(limited) == 500f, "profile reduction clamps target but preserves provider request");
        GrowthAPI.SetProfile(limited, profile);
        Check(GrowthAPI.GetMass(limited) == 1000f && GrowthAPI.GetProviderMass(limited, alpha) == 1200f,
            "profile expansion reaccepts existing provider request");
        Check(profileEvents == 2 && limitTargetEvents == 2, "profile changes fire one profile and target event per actual transition");
        GrowthAPI.ProfileChanged -= profileChanged; GrowthAPI.MassChanged -= limitTargetChanged;
        var instant = Pawn(profile);
        Check(GrowthAPI.SetMassImmediate(instant, 400f) == 400f && GrowthAPI.GetRealizedMass(instant) == 400f,
            "standalone immediate growth retains old behavior");
        Check(GrowthAPI.SetMassImmediate(instant, 0f) == 0f && GrowthAPI.GetRealizedMass(instant) == 0f,
            "standalone immediate reset restores zero realized mass");
        var providerInstant = Pawn(profile);
        GrowthAPI.SetProviderMass(providerInstant, alpha, 800f);
        GrowthAPI.SetMassImmediate(providerInstant, 300f);
        Check(GrowthAPI.GetMass(providerInstant) == 800f && GrowthAPI.GetRealizedMass(providerInstant) == 0f,
            "shadowed independent immediate request does not accelerate provider growth");
        Advance(providerInstant, 600);
        float providerProgress = GrowthAPI.GetRealizedMass(providerInstant);
        GrowthAPI.SetMassImmediate(providerInstant, 0f);
        Check(GrowthAPI.GetMass(providerInstant) == 800f && GrowthAPI.GetRealizedMass(providerInstant) == providerProgress,
            "independent immediate reset does not snap an active provider transformation");
        GrowthAPI.SetMassImmediate(providerInstant, 900f);
        Check(GrowthAPI.GetMass(providerInstant) == 900f && GrowthAPI.GetRealizedMass(providerInstant) == 900f,
            "winning independent immediate request applies immediately");
        Throws<ArgumentOutOfRangeException>(() => GrowthAPI.SetProviderMass(p, alpha, -1f), "negative provider mass rejected");
        Throws<ArgumentOutOfRangeException>(() => GrowthAPI.SetProviderMass(p, alpha, float.NaN), "NaN provider mass rejected");
        Throws<ArgumentOutOfRangeException>(() => GrowthAPI.SetProviderMass(p, alpha, float.PositiveInfinity), "infinite provider mass rejected");
        Throws<InvalidOperationException>(() => GrowthAPI.SetProviderMass(p, "tests.growthmass:unregistered", 1f),
            "provider update requires registration");
        Throws<ArgumentException>(() => GrowthAPI.SetProviderMass(p, "invalid", 1f), "malformed provider update rejected");
        var legacy = Pawn(profile, 450f);
        var version = typeof(Hediff_GrowthMass).GetField("contributionVersion", BindingFlags.NonPublic | BindingFlags.Instance);
        Check(GrowthAPI.GetIndependentMass(legacy) == 450f && (int)version.GetValue(Hediff(legacy)) == 0,
            "legacy severity is read without mutating ownership state");
        GrowthAPI.SetProviderMass(legacy, alpha, 700f);
        Check(GrowthAPI.GetIndependentMass(legacy) == 450f && GrowthAPI.GetMass(legacy) == 700f &&
            (int)version.GetValue(Hediff(legacy)) == 1, "legacy severity migrates exactly once on mutation");
        var saved = Pawn(profile);
        GrowthAPI.SetMass(saved, 500f);
        GrowthAPI.SetProviderMass(saved, alpha, 800f);
        GrowthAPI.SetProviderMass(saved, beta, 650f);
        var loaded = RoundTrip(saved, profile);
        Check(GrowthAPI.GetIndependentMass(loaded) == 500f && GrowthAPI.GetMass(loaded) == 800f &&
            GrowthAPI.GetProviderMass(loaded, alpha) == 800f && GrowthAPI.GetProviderMass(loaded, beta) == 650f,
            "native save/load retains independent growth and multiple providers");
        Check(GrowthAPI.GetProviderOfferedCapacity(loaded, alpha) == null,
            "Phase 6B provider records without offers load with no capacity offer");
        var externalOnly = Pawn(profile);
        GrowthAPI.SetProviderMass(externalOnly, alpha, 800f);
        var externalLoaded = RoundTrip(externalOnly, profile);
        Check(GrowthAPI.GetIndependentMass(externalLoaded) == 0f && GrowthAPI.GetMass(externalLoaded) == 800f &&
            GrowthAPI.GetProviderMass(externalLoaded, alpha) == 800f,
            "provider-aware save with zero independent growth does not repeat legacy migration");
        var legacySaved = RoundTrip(Pawn(profile, 450f), profile, true);
        Check(GrowthAPI.GetIndependentMass(legacySaved) == 450f && GrowthAPI.GetMass(legacySaved) == 450f,
            "native legacy save initializes independent growth from severity");
        var orphan = Pawn(profile);
        GrowthAPI.SetMass(orphan, 500f);
        var records = (List<GrowthProviderRecord>)typeof(Hediff_GrowthMass)
            .GetField("providerMasses", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(Hediff(orphan));
        records.Add(new GrowthProviderRecord { id = "removed.mod:orphan", requestedMass = 900f });
        Hediff(orphan).Severity = 900f;
        typeof(Hediff_GrowthMass).GetField("realizedMass", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(Hediff(orphan), 900f);
        orphan = RoundTrip(orphan, profile);
        Check(GrowthAPI.GetProviderMass(orphan, "removed.mod:orphan") == 900f && GrowthAPI.GetMass(orphan) == 900f,
            "saved contribution survives load before providers can register");
        typeof(GrowthAPI).GetMethod("CleanupPawnProviders", BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, new object[] { orphan });
        Check(GrowthAPI.GetMass(orphan) == 500f && GrowthAPI.GetIndependentMass(orphan) == 500f &&
            GrowthAPI.GetProviderContributions(orphan).Count == 0 && GrowthAPI.GetRealizedMass(orphan) == 900f,
            "missing-provider cleanup preserves realized mass and independent target");
        Advance(orphan, 60);
        Check(GrowthAPI.GetRealizedMass(orphan) < 900f && GrowthAPI.GetRealizedMass(orphan) > 500f,
            "missing-provider cleanup regresses smoothly");
        var xml = new System.Xml.XmlDocument(); xml.LoadXml("<li><minKg>400</minKg></li>");
        var condition = new ConditionGrowthState(); condition.LoadDataFromXmlCustom(xml.DocumentElement);
        var visual = Pawn(profile);
        GrowthAPI.SetProviderMass(visual, alpha, 800f);
        var data = new ResolveData();
        Check(!condition.Satisfied(new ExtendedGraphicsPawnWrapper(visual), ref data),
            "requested provider growth alone does not activate realized graphic condition");
        Advance(visual, 600);
        Check(condition.Satisfied(new ExtendedGraphicsPawnWrapper(visual), ref data),
            "realized provider growth activates graphic condition after threshold crossing");
        var expanding = new GrowthProfileDef { defName = "ProviderExpanding", maxMass = 1000f,
            limitPolicy = GrowthLimitPolicy.AllowProviderExpansion, growthSeconds = 20f, regressionSeconds = 20f };
        expanding.stages.AddRange(profile.stages);
        var policyPawn = Pawn(profile);
        Check(GrowthAPI.SetProviderGrowth(policyPawn, alpha, 1400f, 1600f) == 1000f &&
            GrowthAPI.GetBaseMaxMass(policyPawn) == 1000f && GrowthAPI.GetMaxMass(policyPawn) == 1000f &&
            GrowthAPI.GetProviderContributions(policyPawn)[0].OfferedCapacity == 1600f,
            "ProfileOnly stores an offer but does not activate expansion");
        GrowthAPI.SetProfile(policyPawn, expanding);
        Check(GrowthAPI.GetMaxMass(policyPawn) == 1600f && GrowthAPI.GetMass(policyPawn) == 1400f &&
            GrowthAPI.GetProviderContributions(policyPawn)[0].AcceptedMass == 1400f,
            "opting into provider expansion accepts the saved request");
        GrowthAPI.SetMass(policyPawn, 1500f);
        Check(GrowthAPI.GetIndependentMass(policyPawn) == 1000f && GrowthAPI.GetAcceptedIndependentMass(policyPawn) == 1000f,
            "independent growth remains capped at the base profile limit");
        var second = Pawn(expanding);
        GrowthAPI.SetProviderGrowth(second, alpha, 1200f, 1400f);
        GrowthAPI.SetProviderGrowth(second, beta, 1700f, 1800f);
        Check(GrowthAPI.GetMaxMass(second) == 1800f && GrowthAPI.GetMass(second) == 1700f,
            "largest valid offer sets effective limit across providers");
        var sharedCeiling = Pawn(expanding);
        GrowthAPI.SetProviderGrowth(sharedCeiling, alpha, 100f, 1600f);
        GrowthAPI.SetProviderMass(sharedCeiling, beta, 1500f);
        Check(GrowthAPI.GetMass(sharedCeiling) == 1500f && GrowthAPI.GetProviderContributions(sharedCeiling)[1].AcceptedMass == 1500f,
            "one provider's offer supplies a shared ceiling for another provider's request");
        GrowthAPI.SetProviderMass(sharedCeiling, alpha, 200f);
        Check(GrowthAPI.GetProviderOfferedCapacity(sharedCeiling, alpha) == 1600f &&
            GrowthAPI.GetMass(sharedCeiling) == 1500f,
            "Phase 6B request setter preserves an existing capacity offer");
        Check(GrowthAPI.GetMaxMass(Pawn(expanding)) == 1000f,
            "capacity offers remain isolated to their pawn");
        GrowthAPI.WithdrawProviderCapacity(second, beta);
        Check(GrowthAPI.GetMaxMass(second) == 1400f && GrowthAPI.GetMass(second) == 1400f &&
            GrowthAPI.GetProviderMass(second, beta) == 1700f,
            "withdrawing an offer retains the request and lowers target");
        GrowthAPI.ReleaseProvider(second, alpha);
        Check(GrowthAPI.GetMaxMass(second) == 1000f && GrowthAPI.GetMass(second) == 1000f,
            "provider release removes both its request and capacity offer");
        Throws<ArgumentOutOfRangeException>(() => GrowthAPI.SetProviderGrowth(second, alpha, 1f, 0f), "zero offer rejected");
        Throws<ArgumentOutOfRangeException>(() => GrowthAPI.SetProviderGrowth(second, alpha, 1f, -1f), "negative offer rejected");
        Throws<ArgumentOutOfRangeException>(() => GrowthAPI.SetProviderGrowth(second, alpha, 1f, float.NaN), "NaN offer rejected");
        Throws<ArgumentOutOfRangeException>(() => GrowthAPI.SetProviderGrowth(second, alpha, 1f, float.PositiveInfinity), "infinite offer rejected");
        Check(GrowthAPI.GetProviderMass(second, alpha) == 0f && GrowthAPI.GetMaxMass(second) == 1000f,
            "rejected atomic updates leave provider state unchanged");
        var changingLimit = Pawn(expanding);
        GrowthAPI.SetMassImmediate(changingLimit, 400f);
        Check(GrowthAPI.GetStage(changingLimit) == broad, "base limit establishes Broad stage at 400 kg");
        int effectiveEvents = 0, spuriousMass = 0, spuriousRealized = 0;
        Action<Pawn,float,float> onLimit = (pawn, old, now) => { if (pawn == changingLimit) effectiveEvents++; };
        Action<Pawn,float,float> onMass = (pawn, old, now) => { if (pawn == changingLimit) spuriousMass++; };
        Action<Pawn,float,float> onRealized = (pawn, old, now) => { if (pawn == changingLimit) spuriousRealized++; };
        GrowthAPI.EffectiveLimitChanged += onLimit;
        GrowthAPI.MassChanged += onMass;
        GrowthAPI.RealizedMassChanged += onRealized;
        try
        {
            GrowthAPI.SetProviderGrowth(changingLimit, alpha, 400f, 1600f);
            Check(GrowthAPI.GetMass(changingLimit) == 400f && GrowthAPI.GetRealizedMass(changingLimit) == 400f &&
                GrowthAPI.GetStage(changingLimit) == normal && effectiveEvents == 1 && spuriousMass == 0 && spuriousRealized == 0,
                "limit-only expansion refreshes stage without inventing mass events");
            GrowthAPI.SetProviderGrowth(changingLimit, alpha, 400f, 1600f);
            Check(effectiveEvents == 1, "identical capacity offer emits no limit event");
            GrowthAPI.WithdrawProviderCapacity(changingLimit, alpha);
            Check(GrowthAPI.GetStage(changingLimit) == broad && effectiveEvents == 2 && spuriousRealized == 0,
                "withdrawal restores stage using realized normalized progress");
        }
        finally
        {
            GrowthAPI.EffectiveLimitChanged -= onLimit;
            GrowthAPI.MassChanged -= onMass;
            GrowthAPI.RealizedMassChanged -= onRealized;
        }
        var overgrown = Pawn(expanding);
        GrowthAPI.SetProviderGrowth(overgrown, alpha, 1400f, 1600f);
        Advance(overgrown, 1200);
        Check(GrowthAPI.GetRealizedMass(overgrown) == 1400f && GrowthAPI.GetRealizedNormalized(overgrown) < 1f,
            "expanded provider growth realizes mass above the base limit");
        GrowthAPI.WithdrawProviderCapacity(overgrown, alpha);
        Check(GrowthAPI.GetMass(overgrown) == 1000f && GrowthAPI.GetRealizedMass(overgrown) == 1400f &&
            GrowthAPI.GetRealizedNormalized(overgrown) == 1f,
            "lowering limit preserves realized kilograms and bounds normalized progress");
        Advance(overgrown, 60);
        Check(GrowthAPI.GetRealizedMass(overgrown) < 1400f && GrowthAPI.GetRealizedMass(overgrown) > 1000f,
            "over-limit realized mass regresses through normal interpolation");
        var shrinkingProfile = Pawn(profile);
        GrowthAPI.SetMassImmediate(shrinkingProfile, 900f);
        GrowthAPI.SetProfile(shrinkingProfile, small);
        Check(GrowthAPI.GetMass(shrinkingProfile) == 600f && GrowthAPI.GetRealizedMass(shrinkingProfile) == 900f &&
            GrowthAPI.GetRealizedNormalized(shrinkingProfile) == 1f,
            "profile limit reduction preserves actual kilograms and bounds normalized progress");
        Advance(shrinkingProfile, 60);
        Check(GrowthAPI.GetRealizedMass(shrinkingProfile) < 900f && GrowthAPI.GetRealizedMass(shrinkingProfile) > 600f,
            "profile limit reduction regresses smoothly");
        var progressXml = new XmlDocument(); progressXml.LoadXml("<li><minProgress>0.8</minProgress></li>");
        var progressCondition = new ConditionGrowthState(); progressCondition.LoadDataFromXmlCustom(progressXml.DocumentElement);
        Check(ConditionCrossed(expanding, broad, 900f, 900f, 1000f, 1600f),
            "normalized graphic boundary detects effective limit changes without mass change");
        Check(ConditionMatches(progressCondition, expanding, broad, 900f, .9f) &&
            !ConditionMatches(progressCondition, expanding, broad, 900f, .5625f),
            "normalized condition changes only because its effective denominator changes");
        Check(ConditionMatches(condition, expanding, broad, 900f, .9f) ==
            ConditionMatches(condition, expanding, broad, 900f, .5625f),
            "absolute kilogram graphic condition ignores denominator changes");
        var savedOffer = Pawn(profile);
        GrowthAPI.SetProviderGrowth(savedOffer, alpha, 700f, 1600f);
        var loadedOffer = RoundTrip(savedOffer, profile);
        Check(GrowthAPI.GetProviderOfferedCapacity(loadedOffer, alpha) == 1600f,
            "native save/load retains capacity offer");
        GrowthAPI.SetProfile(loadedOffer, expanding);
        Check(GrowthAPI.GetMaxMass(loadedOffer) == 1600f,
            "saved offer activates after switching to an expanding profile");
        var smallerExpanding = new GrowthProfileDef { defName = "ProviderSmallerExpanding", maxMass = 600f,
            limitPolicy = GrowthLimitPolicy.AllowProviderExpansion, growthSeconds = 20f, regressionSeconds = 20f };
        smallerExpanding.stages.AddRange(profile.stages);
        GrowthAPI.SetMass(loadedOffer, 900f);
        GrowthAPI.SetProfile(loadedOffer, smallerExpanding);
        Check(GrowthAPI.GetBaseMaxMass(loadedOffer) == 600f && GrowthAPI.GetMaxMass(loadedOffer) == 1600f &&
            GrowthAPI.GetIndependentMass(loadedOffer) == 600f && GrowthAPI.GetMass(loadedOffer) == 700f,
            "profile change adjusts independent base cap while retaining external offer");
        foreach (float cap in new[] { 250f, 500f, 1000f, 2000f })
        {
            var ranged = new GrowthProfileDef { defName = "Ranged", maxMass = 1000, rangeProvider = alpha,
                growthSeconds = 20, regressionSeconds = 30 };
            ranged.stages.AddRange(profile.stages);
            ranged.bodyWidthCurve = new SimpleCurve { new CurvePoint(0f,1f), new CurvePoint(1f,2f) };
            ranged.bodyHeightCurve = new SimpleCurve { new CurvePoint(0f,1f), new CurvePoint(1f,3f) };
            ranged.headOffsetXCurve = new SimpleCurve { new CurvePoint(0f,0f), new CurvePoint(1f,.5f) };
            ranged.headOffsetYCurve = new SimpleCurve { new CurvePoint(0f,0f), new CurvePoint(1f,-.5f) };
            var subject = Pawn(ranged);
            GrowthAPI.SetProviderGrowth(subject, alpha, cap, cap);
            Advance(subject, 60);
            Check(GrowthAPI.GetRealizedMass(subject) == 50, $"50 units per second at {cap}");
            Advance(subject, (int)(cap * .6f) - 60);
            Check(GrowthAPI.GetRealizedNormalized(subject) == .5f, $"halfway at {cap}");
            var axes = GrowthAPI.GetBodyScale(subject);
            var offsets = GrowthAPI.GetHeadOffset(subject);
            Check(axes.x == 1.5f && axes.y == 2f && offsets.x == .25f && offsets.y == -.25f &&
                GrowthAPI.GetStage(subject) == broad, $"axis, offsets and stage at half of {cap}");
            GrowthAPI.SetProviderGrowth(subject, alpha, cap, cap * 2);
            Check(GrowthAPI.GetStage(subject) == normal && GrowthAPI.GetRealizedNormalized(subject) == .25f,
                $"offer-only change refreshes stages at {cap}");
            GrowthAPI.SetProviderGrowth(subject, alpha, cap, cap);
            Advance(subject, (int)(cap * .6f));
            Check(GrowthAPI.GetRealizedNormalized(subject) == 1 && GrowthAPI.GetRealizedMass(subject) == cap, $"full at {cap}");
            GrowthAPI.SetProviderGrowth(subject, alpha, 1, cap);
            Advance(subject, 90);
            Check(GrowthAPI.GetRealizedMass(subject) == cap - 50, $"regression 50 in 90 ticks at {cap}");
            ranged.growthSeconds = 20000;
            GrowthAPI.SetProviderGrowth(subject, alpha, cap, cap);
            Advance(subject, 30000);
            Check(GrowthAPI.GetRealizedMass(subject) == cap - 25, $"pending rate 25 in half day at {cap}");
            GrowthAPI.SetProviderGrowth(subject, beta, 1800, 2000);
            Check(GrowthAPI.GetMass(subject) == Math.Max(1000, cap), $"second provider retains ordinary acceptance at {cap}");
        }
        var orphanOffer = Pawn(expanding);
        GrowthAPI.SetMassImmediate(orphanOffer, 500f);
        var orphanRecords = (List<GrowthProviderRecord>)typeof(Hediff_GrowthMass)
            .GetField("providerMasses", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(Hediff(orphanOffer));
        orphanRecords.Add(new GrowthProviderRecord { id = "removed.mod:capacity", requestedMass = 1400f, offeredCapacity = 1600f });
        Hediff(orphanOffer).Severity = 1400f;
        typeof(GrowthAPI).GetMethod("CleanupPawnProviders", BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, new object[] { orphanOffer });
        Check(GrowthAPI.GetProviderContributions(orphanOffer).Count == 0 &&
            GrowthAPI.GetMaxMass(orphanOffer) == 1000f && GrowthAPI.GetMass(orphanOffer) == 500f,
            "orphan cleanup removes request and capacity offer together");
    }
}

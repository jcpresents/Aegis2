using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace GrowthMass
{
    public sealed class Hediff_GrowthMass : HediffWithComps
    {
        public GrowthProfileDef profile;
        private BodyTypeDef originalBody, appliedBody;
        internal BodyTypeDef UnderlyingBody => originalBody;
        internal bool OverridesBody { get; private set; }
        internal GrowthStageDef visualStage;
        internal NaturalProfileDef visualChain;
        private GrowthStageDef lastStage;
        private float lastMass = -1f;
        private float lastLimit = -1f;
        private float realizedMass = -1f;
        // Severity remains the resolved target; these fields retain ownership of its inputs.
        private int contributionVersion;
        private float independentMass;
        private List<GrowthProviderRecord> providerMasses = new List<GrowthProviderRecord>();
        internal float IndependentMass => contributionVersion == 0 ? Mathf.Clamp(Severity, 0f, GrowthAPI.GetBaseMaxMass(pawn)) : independentMass;
        internal IEnumerable<GrowthProviderRecord> ProviderMasses => providerMasses ?? Enumerable.Empty<GrowthProviderRecord>();
        internal void InitializeOwnership()
        {
            if (contributionVersion == 0)
            {
                // Legacy saves have only severity. Do this once, including when it is zero.
                independentMass = Mathf.Clamp(Severity, 0f, GrowthAPI.GetBaseMaxMass(pawn));
                contributionVersion = 1;
            }
            providerMasses ??= new List<GrowthProviderRecord>();
        }
        internal void SetIndependent(float kilograms) { InitializeOwnership(); independentMass = kilograms; }
        internal void SetProvider(string id, float kilograms, float? capacity = null, bool updateCapacity = false)
        {
            InitializeOwnership();
            var entry = providerMasses.FirstOrDefault(x => x.id == id);
            if (entry == null) providerMasses.Add(new GrowthProviderRecord { id = id, requestedMass = kilograms, offeredCapacity = capacity ?? 0f });
            else { entry.requestedMass = kilograms; if (updateCapacity) entry.offeredCapacity = capacity ?? 0f; }
        }
        internal float RangeOffer(string id, bool requireWinner)
        {
            if (providerMasses == null) return 0;
            foreach (var record in providerMasses)
                if (record?.id == id && record.offeredCapacity > 0 && float.IsFinite(record.offeredCapacity) &&
                    (!requireWinner || (record.requestedMass > 0 && record.requestedMass >= Severity)))
                    return record.offeredCapacity;
            return 0;
        }
        internal bool RemoveProvider(string id) { InitializeOwnership(); return providerMasses.RemoveAll(x => x.id == id) != 0; }
        internal bool RemoveUnregisteredProviders(Func<string,bool> registered)
        {
            InitializeOwnership();
            return providerMasses.RemoveAll(x => !registered(x.id)) != 0;
        }
        internal float ResolveTarget(float limit)
        {
            float target = Mathf.Clamp(independentMass, 0f, GrowthAPI.GetBaseMaxMass(pawn));
            foreach (var entry in ProviderMasses) target = Mathf.Max(target, Mathf.Min(entry.requestedMass, GrowthAPI.ProviderLimit(pawn, entry.id, limit)));
            return target;
        }
        internal void ClampIndependent(float limit) { InitializeOwnership(); independentMass = Mathf.Clamp(independentMass, 0f, limit); }
        internal float RealizedMass => Mathf.Max(0f, realizedMass < 0f ? GrowthAPI.GetMass(pawn) : realizedMass);
        internal GrowthStageDef CurrentStage => lastStage;
        internal void InitializeRealized() { if (realizedMass < 0f) realizedMass = GrowthAPI.GetMass(pawn); }

        internal void Advance(int delta, bool instant = false)
        {
            InitializeRealized();
            float target = GrowthAPI.GetMass(pawn);
            float old = RealizedMass;
            var p = GrowthAPI.GetProfile(pawn);
            var settings = GrowthSettingsDef.Current;
            float seconds = target >= old ? p?.growthSeconds ?? -1f : p?.regressionSeconds ?? -1f;
            if (seconds < 0f) seconds = target >= old ? settings.growthSeconds : settings.regressionSeconds;
            realizedMass = instant || seconds <= 0f || float.IsNaN(seconds) || float.IsInfinity(seconds) ? target : Mathf.MoveTowards(old, target, GrowthAPI.TimingReference(pawn) * Math.Max(0, delta) / (60f * seconds));
        }
        private int refreshTicks;
        public override bool ShouldRemove => false;
        public override string SeverityLabel => string.Format(GrowthSettingsDef.Current.massFormat, GrowthAPI.GetMass(pawn));
        public override void ExposeData()
        {
            base.ExposeData();
            if (Scribe.mode == LoadSaveMode.Saving) InitializeOwnership();
            Scribe_Values.Look(ref contributionVersion, "growthContributionVersion", 0);
            Scribe_Values.Look(ref independentMass, "independentGrowthMass", 0f);
            Scribe_Collections.Look(ref providerMasses, "growthProviderMasses", LookMode.Deep);
            Scribe_Defs.Look(ref profile, "growthProfile");
            Scribe_Defs.Look(ref originalBody, "originalBody");
            Scribe_Defs.Look(ref appliedBody, "appliedBody");
            bool overrides = OverridesBody;
            Scribe_Values.Look(ref overrides, "gmOverridesBody", false);
            if (Scribe.mode == LoadSaveMode.LoadingVars) OverridesBody = overrides;
            Scribe_Defs.Look(ref visualStage, "gmVisualStage");
            Scribe_Defs.Look(ref visualChain, "gmVisualChain");
            Scribe_Defs.Look(ref lastStage, "lastStage");
            Scribe_Values.Look(ref lastMass, "lastMass", -1f);
            Scribe_Values.Look(ref lastLimit, "lastLimit", -1f);
            Scribe_Values.Look(ref realizedMass, "realizedMass", -1f);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                InitializeOwnership();
                OverridesBody |= appliedBody != null;
                // An unavailable provider is retained until the loaded game has finished
                // giving installed mods an opportunity to register their identifiers.
                providerMasses = providerMasses.Where(x => x != null && GrowthAPI.ValidProviderId(x.id) &&
                    !float.IsNaN(x.requestedMass) && !float.IsInfinity(x.requestedMass) && x.requestedMass >= 0f &&
                    !float.IsNaN(x.offeredCapacity) && !float.IsInfinity(x.offeredCapacity) && x.offeredCapacity >= 0f)
                    .GroupBy(x => x.id, StringComparer.Ordinal).Select(g => g.Last()).ToList();
                Severity = ResolveTarget(GrowthAPI.GetMaxMass(pawn));
            }
        }
        public override void TickInterval(int delta)
        {
            base.TickInterval(delta);
            refreshTicks += Math.Max(0, delta);
            if (pawn != null && !pawn.Dead && refreshTicks >= Math.Max(1, GrowthSettingsDef.Current.refreshInterval))
            { int elapsed = refreshTicks; refreshTicks = 0; Advance(elapsed); Refresh(true); }
        }
        public override void PostRemoved()
        {
            base.PostRemoved();
            RestoreBody();
            NaturalState.Get(pawn)?.ApplyBody(pawn);
            pawn?.Drawer?.renderer?.SetAllGraphicsDirty();
        }
        private void RestoreBody()
        {
            if (pawn?.story != null && appliedBody != null && pawn.story.bodyType == appliedBody && originalBody != null)
                pawn.story.bodyType = originalBody;
            appliedBody = null;
            originalBody = null;
        }
        internal void Refresh(bool notify, bool force = false, bool resetStage = false)
        {
            if (pawn == null) return;
            InitializeRealized();
            float mass = RealizedMass;
            float limit = GrowthAPI.GetTransformationRange(pawn);
            float previousLimit = lastLimit < 0f ? limit : lastLimit;
            var stage = GrowthAPI.GetProfile(pawn)?.HystereticStage(Mathf.Clamp01(mass / limit), resetStage ? null : lastStage);
            if (appliedBody != null && pawn.story?.bodyType != appliedBody)
            {
                originalBody = appliedBody = null;
                visualStage = null;
            }
            var current = GrowthAPI.GetProfile(pawn);
            if (resetStage || mass <= 0 || current?.shapeMode != ShapeMode.NaturalProgression)
            {
                visualStage = null;
                visualChain = null;
            }
            BodyTypeDef target = null;
            if (mass > 0 && current?.shapeMode == ShapeMode.NaturalProgression)
            {
                var shape = VisualShape.Resolve(pawn, current, this);
                visualStage = shape.Stage;
                visualChain = shape.Chain;
                target = shape.Override;
            }
            else if (mass > 0) target = GrowthAPI.ResolveBodyType(pawn, current, stage);
            bool bodyChanged = false;
            if (pawn.story != null)
            {
                if (target != null && !OverridesBody)
                {
                    var before = pawn.story.bodyType;
                    NaturalState.Get(pawn)?.ReleaseBody(pawn);
                    bodyChanged = before != pawn.story.bodyType;
                }
                if (target == null) { if (appliedBody != null) { RestoreBody(); bodyChanged = true; } else originalBody = null; }
                else if (pawn.story.bodyType != target)
                {
                    if (originalBody == null) originalBody = pawn.story.bodyType;
                    pawn.story.bodyType = target; appliedBody = target; bodyChanged = true;
                }
            }
            bool released = OverridesBody || bodyChanged;
            OverridesBody = target != null;
            if (target == null && released) NaturalState.Get(pawn)?.ApplyBody(pawn);
            var previous = lastStage;
            float previousMass = lastMass;
            bool visualBoundaryCrossed = !force && previous == stage &&
                ConditionGrowthState.CrossedContinuousBoundary(GrowthAPI.GetProfile(pawn), previous, stage, previousMass, mass, previousLimit, limit);
            lastStage = stage; lastMass = mass; lastLimit = limit;
            // Scale is evaluated at render time; rebuilding the tree every interpolation step is expensive.
            if (force || previous != stage || previousLimit != limit || bodyChanged || visualBoundaryCrossed ||
                (previousMass <= 0f) != (mass <= 0f)) pawn.Drawer?.renderer?.SetAllGraphicsDirty();
            if (previousMass >= 0f && previousMass != mass) GrowthAPI.RaiseRealized(pawn, previousMass, mass);
            if (previous != stage && previousMass >= 0f)
            {
                GrowthAPI.RaiseStage(pawn, previous, stage);
                var n = stage?.notification;
                if (notify && previous?.exitNotification != null) Notify(previous.exitNotification, previous, mass, previousMass);
                if (notify) Notify(n, stage, mass, previousMass);

            }
        }
        private void Notify(GrowthNotification n, GrowthStageDef stage, float mass, float previousMass)
        {
            if (n == null || stage == null || !n.enabled || (n.playerOnly && pawn.Faction != Faction.OfPlayer)) return;
            if (!((mass > previousMass && n.notifyOnGrowth) || (mass < previousMass && n.notifyOnRegression))) return;
            Func<string,string> format = t => (t ?? "").Replace("{PAWN}", pawn.LabelShort.ToString()).Replace("{STAGE}", stage.LabelCap.ToString()).Replace("{MASS}", mass.ToString("0.##")).Replace("{PROFILE}", GrowthAPI.GetProfile(pawn).LabelCap.ToString());
            Find.LetterStack.ReceiveLetter(format(n.label), format(n.text), n.letterDef ?? LetterDefOf.NeutralEvent, pawn);
        }

    }

    public static partial class GrowthAPI
    {
        public const string DefName = "GM_GrowthMass";
        public static float MaxMass => GrowthSettingsDef.Current.maxMass;
        public static bool IsEligible(Pawn pawn) => pawn != null && pawn.RaceProps.Humanlike && pawn.health != null;
        public static Hediff GetCondition(Pawn pawn)
        {
            if (!IsEligible(pawn)) return null;
            var def = DefDatabase<HediffDef>.GetNamedSilentFail(DefName);
            return def == null ? null : pawn.health.hediffSet.GetFirstHediffOfDef(def);
        }
        private static Hediff_GrowthMass Condition(Pawn pawn) => GetCondition(pawn) as Hediff_GrowthMass;
        public static GrowthProfileDef GetProfile(Pawn pawn) => Condition(pawn)?.profile ?? GrowthRaceRules.DefaultProfile(pawn);
        public static GrowthRaceRuleDef GetRaceRule(Pawn pawn) => GrowthRaceRules.Get(pawn);
        // Null means preserve/restore the baseline body, not an invalid body type.
        public static BodyTypeDef ResolveBodyType(Pawn pawn, GrowthProfileDef profile, GrowthStageDef stage) => profile?.shapeMode switch
        {
            ShapeMode.PreserveShape => null,
            ShapeMode.NaturalProgression => VisualShape.Resolve(pawn, profile, Condition(pawn)).Override,
            _ => GrowthRaceRules.Resolve(pawn, profile, stage)
        };
        public static float GetBaseMaxMass(Pawn pawn) => GetProfile(pawn)?.Limit ?? Mathf.Max(.001f, MaxMass);
        public static float GetMaxMass(Pawn pawn)
        {
            float limit = GetBaseMaxMass(pawn);
            var h = Condition(pawn);
            var profile = GetProfile(pawn);
            if (h == null) return limit;
            if (profile?.rangeProvider is string id)
                return Mathf.Max(limit, h.RangeOffer(id, false));
            if (profile?.limitPolicy != GrowthLimitPolicy.AllowProviderExpansion) return limit;
            foreach (var record in h.ProviderMasses)
                if (record.offeredCapacity > limit && !float.IsNaN(record.offeredCapacity) && !float.IsInfinity(record.offeredCapacity)) limit = record.offeredCapacity;
            return limit;
        }
        // An exclusive offer expands only its owner. Other requests keep the ordinary limit.
        internal static float ProviderLimit(Pawn p, string id, float maximum) =>
            GetProfile(p)?.rangeProvider is string owner && owner != id ? GetBaseMaxMass(p) : maximum;
        internal static float TimingReference(Pawn p) =>
            GetProfile(p)?.rangeProvider == null ? GetMaxMass(p) : GetBaseMaxMass(p);
        public static float GetTransformationRange(Pawn p)
        {
            if (GetProfile(p)?.rangeProvider is string id)
            {
                float offer = Condition(p)?.RangeOffer(id, true) ?? 0f;
                return offer > 0f ? offer : GetBaseMaxMass(p);
            }
            return GetMaxMass(p);
        }
        public static float GetMass(Pawn pawn) { var h = Condition(pawn); return h == null ? 0f : Mathf.Clamp(h.Severity, 0f, GetMaxMass(pawn)); }
        public static float GetNormalized(Pawn pawn) => Mathf.Clamp01(GetMass(pawn) / GetTransformationRange(pawn));
        public static float GetRealizedMass(Pawn pawn) => Condition(pawn)?.RealizedMass ?? 0f;
        public static float GetRealizedNormalized(Pawn pawn) => Mathf.Clamp01(GetRealizedMass(pawn) / GetTransformationRange(pawn));
        public static GrowthStageDef GetStage(Pawn pawn) { var h = Condition(pawn); return h == null ? GetProfile(pawn)?.Stage(0f) : h.CurrentStage; }
        public static float GetAddedPhysicalMass(Pawn p)
        {
            if (GetRealizedMass(p) <= 0f) return 0f;
            return Mathf.Max(0f, GetRealizedMass(p) * GrowthProfileDef.Eval(GetProfile(p)?.physicalMassCurve, GetRealizedNormalized(p)) * (GetStage(p)?.physicalMassFactor ?? 1f));
        }
        public static Vector2 GetHeadOffset(Pawn p) => Compensation(p).Offset + (GetStage(p)?.headOffset ?? Vector2.zero) + new Vector2(GrowthProfileDef.Eval(GetProfile(p)?.headOffsetXCurve, GetRealizedNormalized(p), 0f), GrowthProfileDef.Eval(GetProfile(p)?.headOffsetYCurve, GetRealizedNormalized(p), 0f));
        private static float Curve(Pawn p, SimpleCurve c) => GrowthProfileDef.Eval(c, GetRealizedNormalized(p));
        public static float GetVisualScale(Pawn p) => GetRealizedMass(p) <= 0f ? 1f : Mathf.Max(.01f, Curve(p, GetProfile(p)?.bodyScaleCurve) * (GetStage(p)?.bodyScale ?? 1f) * (GrowthRaceRules.Stage(p)?.bodyScaleFactor ?? 1f));
        public static Vector2 GetBodyScale(Pawn p)
        {
            if (GetRealizedMass(p) <= 0f) return Vector2.one;
            var adjust = Compensation(p);
            float scale = GetVisualScale(p);
            return new Vector2(scale * Mathf.Max(.01f, Curve(p, GetProfile(p)?.bodyWidthCurve)) * adjust.Width,
                scale * Mathf.Max(.01f, Curve(p, GetProfile(p)?.bodyHeightCurve)) * adjust.Height);
        }
        public static float GetHeadScale(Pawn p) => GetRealizedMass(p) <= 0f ? 1f : Mathf.Max(.01f, Curve(p, GetProfile(p)?.headScaleCurve ?? GetProfile(p)?.bodyScaleCurve) * (GetStage(p)?.headScale ?? 1f) * (GrowthRaceRules.Stage(p)?.headScaleFactor ?? 1f));
        public static float GetBodySizeFactor(Pawn p) => GetRealizedMass(p) <= 0f ? 1f : Mathf.Max(.01f, Curve(p, GetProfile(p)?.bodySizeCurve) * (GetStage(p)?.bodySizeMultiplier ?? 1f));
        public static event Action<Pawn, float, float> MassChanged;
        public static event Action<Pawn, float, float> RealizedMassChanged;
        public static event Action<Pawn, float, float> EffectiveLimitChanged;
        internal static void RaiseRealized(Pawn p, float old, float value) => Raise(RealizedMassChanged,p,old,value);
        public static event Action<Pawn, GrowthStageDef, GrowthStageDef> StageChanged;
        public static event Action<Pawn, GrowthProfileDef, GrowthProfileDef> ProfileChanged;
        private static void Raise<T>(Action<Pawn,T,T> evt, Pawn p, T old, T value)
        {
            if (evt != null) foreach (Action<Pawn,T,T> listener in evt.GetInvocationList())
                try { listener(p,old,value); } catch (Exception e) { Log.Error("[Growth Mass] API listener: " + e); }
        }
        internal static void RaiseStage(Pawn p, GrowthStageDef old, GrowthStageDef value) => Raise(StageChanged,p,old,value);
        private static Hediff_GrowthMass Ensure(Pawn pawn)
        {
            if (!IsEligible(pawn) || pawn.Dead) throw new ArgumentException("Expected a living humanlike pawn with health.");
            var h = Condition(pawn);
            if (h != null) { h.InitializeOwnership(); return h; }
            h = (Hediff_GrowthMass)HediffMaker.MakeHediff(DefDatabase<HediffDef>.GetNamed(DefName), pawn);
            pawn.health.AddHediff(h); h.InitializeOwnership(); h.Refresh(false); return h;
        }
        internal static float ApplyTarget(Pawn pawn, Hediff_GrowthMass h, float old, float oldLimit = -1f)
        {
            float limit = GetMaxMass(pawn);
            float target = h.ResolveTarget(limit);
            if (old == target && (oldLimit < 0f || oldLimit == limit))
            {
                if (GetProfile(pawn)?.rangeProvider != null) h.Refresh(false);
                return old;
            }
            h.InitializeRealized(); h.Severity = target; h.Advance(0); h.Refresh(true);
            float actual = GetMass(pawn);
            if (old != actual) Raise(MassChanged,pawn,old,actual);
            if (oldLimit >= 0f && oldLimit != limit) Raise(EffectiveLimitChanged,pawn,oldLimit,limit);
            return actual;
        }
        public static float SetMass(Pawn pawn, float kilograms)
        {
            if (float.IsNaN(kilograms) || float.IsInfinity(kilograms)) throw new ArgumentOutOfRangeException(nameof(kilograms));
            var h = Ensure(pawn); h.InitializeRealized(); float old = GetMass(pawn);
            h.SetIndependent(Mathf.Clamp(kilograms, 0f, GetBaseMaxMass(pawn)));
            return ApplyTarget(pawn,h,old);
        }
        public static float SetMassImmediate(Pawn p, float kg)
        {
            float result = SetMass(p, kg);
            var h = Condition(p);
            float highestProvider = h.ProviderMasses.Select(x => Mathf.Min(x.requestedMass, ProviderLimit(p, x.id, GetMaxMass(p)))).DefaultIfEmpty(-1f).Max();
            // A shadowed independent request must not instantly finish a provider's growth.
            if (highestProvider <= 0f || h.IndependentMass > highestProvider) { h.Advance(0, true); h.Refresh(true, true); }
            return result;
        }
        public static float AddMass(Pawn p, float kg) => SetMass(p, GetIndependentMass(p) + kg);
        public static float RemoveMass(Pawn p, float kg) { if (kg < 0) throw new ArgumentOutOfRangeException(nameof(kg)); return AddMass(p,-kg); }
        public static void SetProfile(Pawn p, GrowthProfileDef profile)
        {
            var h = Ensure(p); var old = GetProfile(p); float oldMass = GetMass(p);
            float oldLimit = GetMaxMass(p);
            h.InitializeRealized(); h.profile = profile; h.ClampIndependent(GetBaseMaxMass(p));
            h.Severity = h.ResolveTarget(GetMaxMass(p)); h.Advance(0); h.Refresh(false,true,true);
            if (old != GetProfile(p)) Raise(ProfileChanged,p,old,GetProfile(p));
            if (oldMass != GetMass(p)) Raise(MassChanged,p,oldMass,GetMass(p));
            if (oldLimit != GetMaxMass(p)) Raise(EffectiveLimitChanged,p,oldLimit,GetMaxMass(p));
        }
        public static void SetProfile(Pawn p, string defName) => SetProfile(p, DefDatabase<GrowthProfileDef>.GetNamed(defName));
    }

    [StaticConstructorOnStartup]
    internal static class Bootstrap
    {
        static Bootstrap()
        {
            GrowthRaceRules.Initialize();
            ConditionGrowthState.ValidateLoadedReferences();
            var harmony = new Harmony("growthmass.core");
            Install(harmony, "natural growth", () => NaturalHooks.Install(harmony));
            Install(harmony, "physical size", () => harmony.Patch(AccessTools.PropertyGetter(typeof(Pawn), "BodySize"), postfix: HM(nameof(Patches.BodySize))));
            Install(harmony, "render root", () => {
                Patches.ParentField = AccessTools.Field(typeof(PawnRenderNode), "parent");
                Patches.ParentProperty = AccessTools.Property(typeof(PawnRenderNode), "Parent");
                Patches.PawnField = AccessTools.Field(typeof(PawnDrawParms), "pawn");
                if ((Patches.ParentField == null && Patches.ParentProperty == null) || Patches.PawnField == null)
                    throw new MissingMemberException("Render node parent or draw parameters pawn");
                var method = AccessTools.Method(typeof(PawnRenderNode), "GetTransform", new[] {typeof(PawnDrawParms), typeof(Vector3).MakeByRefType(), typeof(Vector3).MakeByRefType(), typeof(Quaternion).MakeByRefType(), typeof(Vector3).MakeByRefType()});
                if (method == null) throw new MissingMethodException("PawnRenderNode.GetTransform");
                Patches.FirstVectorIsOffset = method.GetParameters()[1].Name.IndexOf("offset", StringComparison.OrdinalIgnoreCase) >= 0;
                harmony.Patch(method, postfix: HM(nameof(Patches.RootTransform)));
            });
            Install(harmony, "render cache bypass", () => {
                var candidates = typeof(PawnRenderer).GetMethods(AccessTools.all).Where(m => m.Name == "ParallelGetPreRenderResults").ToArray();
                Patches.RendererPawn = AccessTools.Field(typeof(PawnRenderer), "pawn");
                if (Patches.RendererPawn == null) throw new MissingFieldException("PawnRenderer.pawn");
                int count = 0;
                foreach (var m in candidates)
                {
                    var args = m.GetParameters();
                    int index = Array.FindIndex(args, p => p.ParameterType == typeof(bool) && (p.Name == "neverCache" || p.Name == "disableCache"));
                    bool invert = false;
                    if (index < 0) { index = Array.FindIndex(args, p => p.ParameterType == typeof(bool) && (p.Name == "allowCache" || p.Name == "useCache")); invert = true; }
                    if (index < 0) continue;
                    Patches.CacheArguments[m] = new KeyValuePair<int, bool>(index, !invert);
                    harmony.Patch(m, prefix: HM(nameof(Patches.BypassCache))); count++;
                }
                if (count == 0) throw new MissingMethodException("No recognized cache flag; zoomed-out rendering may not scale correctly.");
            });
            Install(harmony, "stat modifiers", () => {
                var method = typeof(StatExtension).GetMethods(AccessTools.all).First(m => m.Name == "GetStatValue" && m.ReturnType == typeof(float) && m.GetParameters().Length >= 2 && m.GetParameters()[0].ParameterType == typeof(Thing) && m.GetParameters()[1].ParameterType == typeof(StatDef));
                harmony.Patch(method, postfix: HM(nameof(Patches.StatValue)));
            });
            Install(harmony, "test controls", () => harmony.Patch(AccessTools.Method(typeof(Pawn), "GetGizmos"), postfix: HM(nameof(Patches.Gizmos))));
        }
        private static HarmonyMethod HM(string name) => new HarmonyMethod(typeof(Patches), name);
        private static void Install(Harmony h, string name, Action action)
        {
            try { action(); Log.Message("[Growth Mass] Installed " + name); }
            catch (Exception e) { Log.Warning("[Growth Mass] Could not install " + name + ": " + e); }
        }
    }

    internal static class Patches
    {
        internal static FieldInfo ParentField, PawnField, RendererPawn;
        internal static PropertyInfo ParentProperty;
        internal static bool FirstVectorIsOffset;
        internal static readonly Dictionary<MethodBase, KeyValuePair<int, bool>> CacheArguments = new Dictionary<MethodBase, KeyValuePair<int, bool>>();
        public static void BodySize(Pawn __instance, ref float __result)
        {
            __result *= GrowthAPI.GetBodySizeFactor(__instance);
        }
        private static bool IsHeadNode(PawnRenderNode node)
        {
            for (var t = node.GetType(); t != null; t = t.BaseType)
                if (t.Name == "PawnRenderNode_Head") return true;
            return false;
        }
        // Root-only scaling avoids multiplying descendants repeatedly. Preserve vertical layer depth.
        internal static Vector2 CombinedBodyScale(Pawn pawn, NaturalState natural)
        {
            var scale = GrowthAPI.GetBodyScale(pawn);
            if (natural == null) return scale;
            var basis = natural.BodyScale;
            return new Vector2(scale.x * basis.x, scale.y * basis.y);
        }
        public static void RootTransform(PawnRenderNode __instance, PawnDrawParms __0, ref Vector3 __4, ref Vector3 __1, ref Vector3 __2)
        {
            var parent = ParentField != null ? ParentField.GetValue(__instance) : ParentProperty.GetValue(__instance, null);
            var pawn = PawnField.GetValue(__0) as Pawn;
            bool induced = GrowthAPI.GetRealizedMass(pawn) > 0f;
            var natural = NaturalState.Visible(pawn);
            if (!induced && natural == null) return;
            if (parent != null && !IsHeadNode(__instance)) return;
            var scale = induced ? CombinedBodyScale(pawn, natural) : natural.BodyScale;
            if (parent == null) { __4.x *= scale.x; __4.z *= scale.y; }
            else if (GrowthRaceRules.Get(pawn)?.inheritBodyScaleForHead != true)
            {
                var offset = natural?.stage?.headOffset ?? Vector2.zero;
                if (induced) offset += GrowthAPI.GetHeadOffset(pawn);
                if (FirstVectorIsOffset) { __1.x += offset.x; __1.z += offset.y; }
                else { __2.x += offset.x; __2.z += offset.y; }
                float head = natural?.HeadScale ?? 1f;
                if (induced) head *= GrowthAPI.GetHeadScale(pawn);
                __4.x *= head / scale.x; __4.z *= head / scale.y;
            }
        }
        public static void BypassCache(PawnRenderer __instance, MethodBase __originalMethod, object[] __args)
        {
            var pawn = RendererPawn.GetValue(__instance) as Pawn;
            if (GrowthAPI.GetRealizedMass(pawn) <= 0f && NaturalState.Visible(pawn) == null) return;
            var argument = CacheArguments[__originalMethod];
            __args[argument.Key] = argument.Value;
        }
        public static void StatValue(Thing __0, StatDef __1, ref float __result)
        {
            var p = __0 as Pawn;
            if (__1 == StatDefOf.Mass && NaturalState.Active(p) is { } natural)
                __result = Mathf.Max(0f, __result + natural.kg - natural.baseline);
            if (GrowthAPI.GetRealizedMass(p) <= 0f) return;
            float progress = GrowthAPI.GetRealizedNormalized(p);
            var stage = GrowthAPI.GetStage(p);
            foreach (var rule in GrowthAPI.GetProfile(p).stats)
                if (rule.stat == __1) __result = __result * GrowthProfileDef.Eval(rule.factor,progress) + GrowthProfileDef.Eval(rule.offset,progress,0f);
            if (stage != null)
            {
                foreach (var f in stage.statFactors) if (f.stat == __1) __result *= f.value;
                foreach (var o in stage.statOffsets) if (o.stat == __1) __result += o.value;
            }
            if (__1 == StatDefOf.Mass && GrowthSettingsDef.Current.addGrowthToMassStat) __result += GrowthAPI.GetAddedPhysicalMass(p);
        }
        public static IEnumerable<Gizmo> Gizmos(IEnumerable<Gizmo> __result, Pawn __instance)
        {
            foreach (var gizmo in __result) yield return gizmo;
            if (!Prefs.DevMode || !GrowthAPI.IsEligible(__instance) || __instance.Dead) yield break;
            var s = GrowthSettingsDef.Current;
            yield return new Command_Action
            {
                defaultLabel = s.toolsLabel,
                defaultDesc = s.toolsDescription,
                icon = TexButton.OpenStatsReport,
                groupable = false,
                action = () => Find.WindowStack.Add(new FloatMenu(
                    GrowthTools(__instance, s).Select(tool => new FloatMenuOption(tool.defaultLabel, tool.action)
                        { tooltip = tool.defaultDesc }).ToList()))
            };
        }

        private static IEnumerable<Command_Action> GrowthTools(Pawn __instance, GrowthSettingsDef s)
        {
            yield return new Command_Action { defaultLabel = "Natural Growth…", defaultDesc = "Inspect and edit natural growth only.",
                action = () => NaturalTools.Open(__instance) };
            yield return new Command_Action { defaultLabel = s.inspectorLabel, defaultDesc = s.inspectorDescription, action = () => {
                var p = __instance; var natural = NaturalState.Visible(p);
                var b = CombinedBodyScale(p, natural);
                string report = string.Format(s.inspectorFormat, GrowthAPI.GetProfile(p)?.LabelCap.ToString() ?? s.noneLabel, GrowthAPI.GetStage(p)?.LabelCap.ToString() ?? s.noneLabel, GrowthAPI.GetMass(p), GrowthAPI.GetRealizedMass(p), GrowthAPI.GetMaxMass(p), b.x, b.y, GrowthAPI.GetHeadScale(p) * (natural?.HeadScale ?? 1f), GrowthAPI.GetAddedPhysicalMass(p), GrowthAPI.GetBodySizeFactor(p));
                var stage = GrowthAPI.GetStage(p);
                var rule = GrowthAPI.GetRaceRule(p);
                var requested = stage?.naturalStageSteps > 0
                    ? natural?.profile.DisplayStage(p, natural.stage, stage.naturalStageSteps)?.ResolveBody(p)
                    : stage?.ResolveBody(p);
                var resolved = GrowthAPI.GetRealizedMass(p) > 0f ? GrowthAPI.ResolveBodyType(p, GrowthAPI.GetProfile(p), stage) : null;
                report += " | " + string.Format(s.raceInspectorFormat, p.def.defName, rule?.defName ?? s.noneLabel,
                    p.story?.bodyType?.defName ?? s.noneLabel, requested?.defName ?? s.preserveBodyLabel, resolved?.defName ?? s.preserveBodyLabel,
                    rule?.inheritBodyScaleForHead == true ? s.headInheritLabel : s.headIndependentLabel);
                report += " | " + string.Format(s.limitInspectorFormat, GrowthAPI.GetProfile(p)?.limitPolicy.ToString() ?? s.noneLabel,
                    GrowthAPI.GetBaseMaxMass(p), GrowthAPI.GetMaxMass(p), GrowthAPI.GetRealizedNormalized(p),
                    GrowthAPI.GetIndependentMass(p), GrowthAPI.GetAcceptedIndependentMass(p));
                foreach (var contribution in GrowthAPI.GetProviderContributions(p))
                    report += " | " + string.Format(s.providerInspectorFormat, contribution.ProviderId,
                        contribution.RequestedMass, contribution.AcceptedMass,
                        contribution.OfferedCapacity.HasValue ? string.Format(s.massFormat, contribution.OfferedCapacity.Value) : s.noCapacityLabel);
                var rows = report.Split('|').Select(line => new FloatMenuOption(line.Trim(), null)).ToList();
                rows.Add(new FloatMenuOption(s.instantResetLabel, () => GrowthAPI.SetMassImmediate(p, 0f)));
                Find.WindowStack.Add(new FloatMenu(rows));
            }};
            yield return new Command_Action { defaultLabel = string.Format(s.addLabel,s.devStep), defaultDesc = s.addDescription, action = () => GrowthAPI.AddMass(__instance,s.devStep) };
            yield return new Command_Action { defaultLabel = string.Format(s.removeLabel,s.devStep), defaultDesc = s.removeDescription, action = () => GrowthAPI.RemoveMass(__instance,s.devStep) };
            yield return new Command_Action { defaultLabel = s.resetLabel, defaultDesc = s.resetDescription, action = () => GrowthAPI.SetMass(__instance,0f) };
            yield return new Command_Action { defaultLabel = string.Format(s.profileLabel,GrowthAPI.GetProfile(__instance).LabelCap), defaultDesc = s.profileDescription, action = () => {
                var choices = DefDatabase<GrowthProfileDef>.AllDefsListForReading.Select(profile => new FloatMenuOption(profile.LabelCap.ToString(), () => GrowthAPI.SetProfile(__instance,profile))).ToList();
                Find.WindowStack.Add(new FloatMenu(choices));
            }};
        }
    }
}

using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace GrowthMass;

public sealed class NaturalOptions : ModSettings
{
    public bool enabled, metabolism = true, appearance = true, exercise = true, readout = true;
    public override void ExposeData()
    {
        Scribe_Values.Look(ref enabled, "naturalGrowth");
        Scribe_Values.Look(ref metabolism, "metabolism", true);
        Scribe_Values.Look(ref appearance, "appearance", true);
        Scribe_Values.Look(ref exercise, "exercise", true);
        Scribe_Values.Look(ref readout, "readout", true);
    }
}

public sealed class NaturalMod : Mod
{
    internal static NaturalOptions Options;
    public NaturalMod(ModContentPack content) : base(content) => Options = GetSettings<NaturalOptions>();
    public override string SettingsCategory() => "Growth Mass";
    public override void DoSettingsWindowContents(Rect rect)
    {
        var c = NaturalSettingsDef.Current;
        var old = (Options.enabled, Options.appearance);
        var list = new Listing_Standard();
        list.Begin(rect);
        list.CheckboxLabeled(c.masterLabel, ref Options.enabled);
        list.Label(c.description);
        if (Options.enabled)
        {
            list.CheckboxLabeled(c.appearanceLabel, ref Options.appearance);
            list.CheckboxLabeled(c.metabolismLabel, ref Options.metabolism);
            if (Options.metabolism) list.CheckboxLabeled(c.exerciseLabel, ref Options.exercise);
            list.CheckboxLabeled(c.readoutLabel, ref Options.readout);
        }
        list.End();
        if (Current.ProgramState == ProgramState.Playing && old != (Options.enabled, Options.appearance))
            NaturalHooks.ReconcileAll();
    }
}

internal static class NaturalHooks
{
    internal static void Install(Harmony h)
    {
        void After(System.Type type, string name, string hook) =>
            h.Patch(AccessTools.Method(type, name), postfix: new HarmonyMethod(typeof(NaturalHooks), hook));
        After(typeof(Pawn), "ExposeData", nameof(Save));
        After(typeof(Pawn), "TickInterval", nameof(Tick));
        After(typeof(Pawn), "SpawnSetup", nameof(Returned));
        After(typeof(PawnGenerator), "GenerateNewPawnInternal", nameof(Generated));
        // Allow generation postfixes to offer a preference before the ordinary draw.
        h.Patch(AccessTools.Method(typeof(PawnGenerator), nameof(PawnGenerator.GeneratePawn), new[] { typeof(PawnGenerationRequest) }),
            postfix: new HarmonyMethod(typeof(NaturalHooks), nameof(FinalizeChoice)) { priority = Priority.Last });
        After(typeof(Thing), "Ingested", nameof(Eat));
        After(typeof(Pawn), "GetInspectString", nameof(Inspect));
        After(typeof(JoyGiver), "GetChance", nameof(Walk));
    }

    private static void Save(Pawn __instance)
    {
        InducedProfiles.Expose(__instance);
        var state = NaturalState.Get(__instance);
        if (state == null && Scribe.mode == LoadSaveMode.Saving) return;
        Scribe_Deep.Look(ref state, "gmNaturalGrowth");
        if (Scribe.mode == LoadSaveMode.LoadingVars && state != null)
            NaturalState.States.AddOrUpdate(__instance, state);
    }

    private static void Returned(Pawn __instance)
    {
        // Native load also runs a one-shot reconciliation after provider registration.
        if (Scribe.mode == LoadSaveMode.Inactive) Reconcile(__instance);
    }

    internal static void ReconcileAll()
    {
        foreach (var p in PawnsFinder.AllMapsWorldAndTemporary_AliveOrDead)
            Reconcile(p);
    }

    internal static void Reconcile(Pawn p)
    {
        var state = NaturalState.Get(p);
        if (state != null && NaturalState.Ensure(p) != null)
        {
            state.Refresh(p, true);
            return;
        }
        // Older saves can contain an induced sprite even without natural data.
        if (GrowthAPI.GetCondition(p) is Hediff_GrowthMass growth && (growth.CurrentStage?.naturalStageSteps > 0 || GrowthAPI.GetProfile(p)?.shapeMode == ShapeMode.NaturalProgression))
            growth.Refresh(false);
        if (state != null) p.Drawer?.renderer?.SetAllGraphicsDirty();
    }

    private static void Generated(Pawn __result)
    {
        if (GrowthAPI.NaturalGrowthEnabled) NaturalState.Ensure(__result, true);
    }

    private static void FinalizeChoice(Pawn __result)
    {
        InducedProfiles.For(__result);
    }

    private static void Tick(Pawn __instance, int __0)
    {
        if (!GrowthAPI.NaturalGrowthEnabled || !__instance.Spawned || (!__instance.RaceProps.Humanlike && NaturalState.Get(__instance) == null)) return;
        int interval = System.Math.Max(1, NaturalSettingsDef.Current.interval);
        if (__instance.IsHashIntervalTick(interval, __0))
            NaturalState.Ensure(__instance)?.Update(__instance, interval / 60000f);
    }

    private static void Eat(Pawn __0, float __result)
    {
        if (GrowthAPI.NaturalGrowthEnabled && NaturalMod.Options.metabolism && __0?.Spawned == true
            && __result > 0 && float.IsFinite(__result) && NaturalState.Ensure(__0) is { } state)
            state.Ingest(__result);
    }

    private static void Walk(JoyGiver __instance, Pawn __0, ref float __result)
    {
        if (GrowthAPI.NaturalGrowthEnabled && NaturalMod.Options.metabolism && NaturalMod.Options.exercise
            && __instance is JoyGiver_GoForWalk && NaturalState.Active(__0) != null)
            __result *= NaturalSettingsDef.Current.walkChanceFactor;
    }

    private static void Inspect(Pawn __instance, ref string __result)
    {
        if (!GrowthAPI.NaturalGrowthEnabled || !NaturalMod.Options.readout || NaturalState.Active(__instance) is not { } state) return;
        __result += "\n" + string.Format(NaturalSettingsDef.Current.readoutFormat, state.kg,
            state.profile.LabelCap, NaturalMod.Options.metabolism ? state.trend : 0);
    }
}

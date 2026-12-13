using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace GrowthMass;

// Only reachable from the existing developer gizmo. Never write hediff severity or provider inputs.
internal static class NaturalTools
{
    internal static void Open(Pawn p)
    {
        if (!Prefs.DevMode) return;
        void Report(string text) => Find.WindowStack.Add(new Dialog_MessageBox(text));
        var options = new List<FloatMenuOption>();
        void Add(string label, Action action) => options.Add(new FloatMenuOption(label, action));
        void Slider(string label, int min, int max, int start, Action<int> confirm, float unit = 1)
            => Add(label, () => Find.WindowStack.Add(new Dialog_Slider(
                n => $"{label}  {n*unit:0.##}", min, max, confirm, Math.Clamp(start,min,max))));
        Add("Inspect natural growth", () => Report(Inspect(p)));
        if (p.Map != null) Add("Map population", () => Report(Population(p.Map)));
        var s = NaturalState.Get(p);
        if (!GrowthAPI.NaturalGrowthEnabled || !NaturalState.Eligible(p))
            Add("Requires enabled Natural Growth and an eligible adult", null);
        else if (s == null)
            Add("Initialize", () => NaturalState.Ensure(p));
        else if (NaturalState.Active(p) == null)
            Add("Reconcile", () => NaturalHooks.Reconcile(p));
        else
        {
            int min = (int)Math.Floor(s.Clamp(0)*10), max = (int)Math.Ceiling(s.Clamp(float.MaxValue)*10);
            Slider("Set weight (kg)", min, max, (int)(s.kg*10), n => GrowthAPI.SetNaturalWeight(p,n/10f), .1f);
            Slider("Change weight (kg)", min-max, max-min, 0, n => GrowthAPI.SetNaturalWeight(p,s.kg+n/10f), .1f);
            Slider("Metabolic multiplier", 1, 300, (int)(s.rate*100), n => GrowthAPI.SetMetabolism(p,n/100f), .01f);
            Slider("Equilibrium (kg)", min, max, (int)(s.anchor*10), n => s.anchor=s.Clamp(n/10f), .1f);
            Slider("Change nutrition reserve", -(int)Math.Ceiling(s.intake*100), 1000, 0,
                n => AdjustReserve(p,n/100f), .01f);
            Add("Select profile", () => Find.WindowStack.Add(new FloatMenu(
                DefDatabase<NaturalProfileDef>.AllDefsListForReading.Where(x=>x.SupportsPawn(p))
                .Select(x=>new FloatMenuOption(x.LabelCap.ToString(),()=>GrowthAPI.SetNaturalProfile(p,x))).ToList())));
            Add("Reconcile appearance", () => NaturalHooks.Reconcile(p));
            Add("Randomize natural characteristics", () => Reset(p,true));
            Add("Reset to initial distribution", () => Reset(p,false));
            if (NaturalMod.Options.metabolism && p.Spawned && p.needs?.food != null)
                Slider("Simulate days at current activity (no new food)", 1, 60, 1, n => Simulate(p,n));
        }
        Find.WindowStack.Add(new FloatMenu(options));
    }

    internal static void AdjustReserve(Pawn p, float delta)
    {
        var s = NaturalState.Require(p);
        s.intake = Math.Max(0, s.intake + delta);
    }

    internal static void Reset(Pawn p, bool randomize)
    {
        var old = NaturalState.Require(p);
        old.ReleaseBody(p);
        NaturalState.States.Remove(p);
        if (NaturalState.Ensure(p, true, randomize ? Rand.Int : null) == null)
        {
            NaturalState.States.Add(p,old);
            NaturalHooks.Reconcile(p);
        }
    }

    internal static void Simulate(Pawn p, int days)
    {
        if (!p.Spawned || !NaturalMod.Options.metabolism || p.needs?.food == null) return;
        var s = NaturalState.Require(p);
        var c = NaturalSettingsDef.Current;
        float daily = p.needs.food.FoodFallPerTickAssumingCategory(HungerCategory.Fed,true)*60000;
        if (daily <= 0 || !float.IsFinite(daily)) return;
        float activity = c.Activity(p);
        int step = Math.Max(1,c.interval);
        for (int left = Math.Clamp(days,1,60)*60000; left>0; left-=step)
        {
            s.Advance(c,Math.Min(step,left)/60000f,daily,activity);
            if (s.profile.Resolve(p,s.ReferenceWeight,s.stage) != s.stage) s.Refresh(p,true);
        }
        s.Refresh(p,true);
    }

    internal static string Inspect(Pawn p)
    {
        var s = NaturalState.Get(p);
        if (s == null) return "No stored natural growth.";
        var stages = s.profile?.StagesFor(p).OrderBy(x=>x.threshold).ToList();
        int i = stages?.FindIndex(x=>x.stage==s.stage) ?? -1;
        string Kg(float threshold) => $"{threshold*s.baseline/NaturalSettingsDef.Current.referenceKg:0.##} kg";
        string down = i>0 ? Kg(stages[i].ExitThreshold) : "—";
        string up = i>=0 && i+1<stages.Count ? Kg(stages[i+1].threshold) : "—";
        var providers = GrowthAPI.GetProviderContributions(p)
            .Select(x=>$"{x.ProviderId} {x.RequestedMass:0.##}/{x.AcceptedMass:0.##} kg");
        return string.Join("\n", new[] {
            $"{p.LabelShort} · {(NaturalState.Active(p)==null ? "suspended" : "active")}",
            $"Underlying {s.Underlying(p)?.defName} · current {p.story?.bodyType?.defName}",
            $"Natural {s.kg:0.00} · baseline {s.baseline:0.00} · effective {GrowthAPI.GetEffectiveBodyMass(p):0.00} kg",
            $"Independent {GrowthAPI.GetIndependentMass(p):0.##} · realized growth {GrowthAPI.GetRealizedMass(p):0.##} kg",
            "Providers (requested/accepted) " + string.Join(", ",providers.DefaultIfEmpty("none")),
            $"{s.profile?.LabelCap} · {s.stage?.LabelCap} · regress below {down} · advance at {up}",
            $"Metabolism ×{s.rate:0.00} · equilibrium {s.anchor:0.00} kg · reserve {s.intake:0.000}",
            $"Recent nutrition/day +{s.recentIntake:0.00} −{s.recentCost:0.00} · trend {s.trend:+0.000;-0.000;0} kg/day"
        });
    }

    internal static string Population(Map map)
    {
        var pawns = map.mapPawns.AllPawnsSpawned.Where(p=>NaturalState.Get(p)!=null).ToList();
        if (pawns.Count==0) return "No initialized pawns on this map.";
        var states = pawns.Select(NaturalState.Get).ToList();
        string Counts(IEnumerable<string> labels) => string.Join(", ", labels.GroupBy(x=>x).Select(g=>$"{g.Key} ×{g.Count()}"));
        return $"{states.Count} initialized · {states.Count(s=>s.trend>0)} gaining · {states.Count(s=>s.trend<0)} losing\n" +
            $"Weight {states.Min(s=>s.kg):0.0}–{states.Max(s=>s.kg):0.0} kg · mean {states.Average(s=>s.kg):0.0} kg\n" +
            $"Mean stored trend {states.Average(s=>s.trend):+0.000;-0.000;0} kg/day\n" +
            Counts(pawns.Select(p=>p.story?.bodyType?.defName))+"\n"+Counts(states.Select(s=>s.profile?.defName));
    }
}

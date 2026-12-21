using System;
using System.Reflection;
using GrowthMass;

static class NaturalTests
{
    internal static void Run(Action<bool, string> check)
    {
        check(!new NaturalOptions().enabled && !GrowthAPI.NaturalGrowthEnabled, "natural growth defaults off");
        var slim = new GrowthStageDef();
        var regular = new GrowthStageDef();
        var heavy = new GrowthStageDef();
        var profile = new NaturalProfileDef
        {
            stages = {
                new GrowthCheckpoint { stage = heavy, threshold = 95, exitThreshold = 92 },
                new GrowthCheckpoint { stage = slim, threshold = 0 },
                new GrowthCheckpoint { stage = regular, threshold = 65, exitThreshold = 62 }
            }
        };
        check(profile.Resolve(95, slim) == heavy && profile.Resolve(92, heavy) == heavy
            && profile.Resolve(91, heavy) == regular && profile.Resolve(61, heavy) == slim,
            "natural checkpoints use kg and retain hysteresis across multi-stage jumps");

        check(profile.DisplayStage(slim,1)==regular && profile.DisplayStage(slim,2)==heavy &&
            profile.DisplayStage(regular,1)==heavy && profile.DisplayStage(heavy,2)==heavy &&
            profile.DisplayStage(slim,0)==slim, "display steps use natural threshold order and cap at the last stage");

        // Exercise the production integrator without a map, renderer or simulated game ticks.
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(GrowthAPI).Assembly.GetType("GrowthMass.NaturalState", true);
        var advance = type.GetMethod("Advance", flags);
        var config = new NaturalSettingsDef();
        var debit = type.GetMethod("SpendNutrition", flags);
        var sample = Activator.CreateInstance(type);
        void Set(string name, float value) => type.GetField(name, flags).SetValue(sample, value);
        float Read(string name) => (float)type.GetField(name, flags).GetValue(sample);
        Set("intake", .5f);
        check((float)debit.Invoke(sample, new object[]{ .75f, false }) == .5f &&
            Read("intake") == 0 && Read("extraCost") == 0, "suspended expenditure cannot create a future food debt");
        Set("intake", .5f);
        debit.Invoke(sample, new object[]{ .75f, true });
        check(Read("intake") == 0 && Read("extraCost") == .25f, "extra expenditure uses available intake first");
        Set("kg", 70); Set("baseline", 60); Set("anchor", 70);
        advance.Invoke(sample, new object[]{ config, .01f, 1.6f, 1f });
        float charged = Read("kg");
        advance.Invoke(sample, new object[]{ config, .01f, 1.6f, 1f });
        check(Read("extraCost")==0 && Math.Abs((70-charged)-(charged-Read("kg"))-.25f*config.kgPerNutrition)<.0001f,
            "residual expenditure applies exactly once");
        float Integrate(float nutrition, float activity, float start = 70, int days = 10)
        {
            var state = Activator.CreateInstance(type);
            void Put(string name, float value) => type.GetField(name, flags).SetValue(state, value);
            float Get(string name) => (float)type.GetField(name, flags).GetValue(state);
            Put("kg", start);
            Put("baseline", 60);
            Put("anchor", start);
            for (int n = 0; n < days * 100; n++)
            {
                if (n % 50 == 0) Put("intake", Get("intake") + nutrition / 2);
                advance.Invoke(state, new object[] { config, .01f, 1.6f, activity });
                float kg = Get("kg");
                if (!(kg >= config.minKg && kg <= config.maxKg)) throw new Exception("Step outside natural bounds");
            }
            return Get("kg");
        }
        check(Integrate(1.8f, 1, 70, 180) > 70 && Integrate(1.8f, 2.5f, 70, 180) < 70,
            "long-term activity separates outcomes");
        check(Math.Abs(Integrate(1.8f, 1, 70, 180) - Integrate(1.8f, 1, 70, 120)) < .5f,
            "ordinary surplus stabilizes");
        check(Integrate(2.6f, 1) > 70 && Integrate(1, 1) < 70, "surplus and deficit move in opposite directions");
        check(Integrate(2, 1) > Integrate(2, 3), "activity increases expenditure");
        check(Integrate(0, 1, 39) == config.minKg && Integrate(10, 1, 159) == config.maxKg,
            "weight stays inside configured bounds");
        check(Math.Abs(Integrate(1.6f * config.basalFactor, 1, 70, 60) - 70) < 1, "balanced intake remains near equilibrium");
    }
}

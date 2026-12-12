using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using GrowthMass;

static class Balance
{
    // Run from the mod root. Use production Advance even when comparing older compiled releases.
    public static void Run(string output)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var xml = XDocument.Load("Defs/GrowthDefs/Natural.xml").Root.Element("GrowthMass.NaturalSettingsDef");
        var config = new NaturalSettingsDef();
        foreach (var field in typeof(NaturalSettingsDef).GetFields())
            if (xml.Element(field.Name) is XElement value && (field.FieldType == typeof(float) || field.FieldType == typeof(int)))
                field.SetValue(config, Convert.ChangeType(value.Value, field.FieldType));
        if (config.interval < 1 || config.interval > 60000)
            throw new InvalidDataException("Simulation interval must be between one tick and one day.");
        var type = typeof(GrowthAPI).Assembly.GetType("GrowthMass.NaturalState", true);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var reserve = type.GetField("intake", flags);
        using var csv = new StreamWriter(output);
        csv.WriteLine("start,rate,job,diet,day,meanNutritionPerDay,kg,reserve");
        foreach (float start in new[]{50f,70f,105f})
        foreach (float rate in new[]{1-config.variation,1f,1+config.variation})
        foreach (string job in new[]{"Research","Sow","Mine"})
        foreach (string diet in new[]{"scarce","reference","meals","abundant"})
        {
            var state = Activator.CreateInstance(type);
            void Set(string name, float n) => type.GetField(name,flags).SetValue(state,n);
            Set("kg",start); Set("anchor",start); Set("rate",rate); Set("baseline",config.referenceKg);
            var advance = type.GetMethod("Advance",flags).CreateDelegate<Action<NaturalSettingsDef,float,float,float>>(state);
            float work = (float)xml.Element("activities").Elements().First(e => (string)e.Element("job")==job).Element("multiplier");
            double food = 1, total = 0;
            int due = -1, next = config.interval;
            // Approximate vanilla food need every 150 ticks. Sleep 8h, work 12h, idle 4h.
            for (int tick=150; tick<=180*60000; tick+=150)
            {
                int time = (tick-1)%60000;
                float activity = time<20000 ? config.sleep : time<50000 ? work : config.idle;
                food = Math.Max(0, food - 1.6 * 150 / 60000);
                if (food <= .30 && due < 0) due = tick + 2100;
                float eaten = 0;
                if (diet=="meals")
                {
                    if (due>=0 && tick>=due && time>=20000) { eaten=.9f; due=-1; food=Math.Min(1,food+eaten); }
                }
                else if (tick%30000==0) eaten = diet=="scarce" ? .55f : diet=="reference" ? .8f : 1.1f;
                if (eaten>0) { total+=eaten; reserve.SetValue(state,(float)reserve.GetValue(state)+eaten); }
                while (tick>=next)
                {
                    advance(config,config.interval/60000f,1.6f,activity);
                    next+=config.interval;
                }
                if (tick==15*60000 || tick==60*60000 || tick==180*60000)
                {
                    int day=tick/60000;
                    float kg=(float)type.GetField("kg",flags).GetValue(state);
                    if (!float.IsFinite(kg) || kg<config.minKg || kg>config.maxKg) throw new Exception("Invalid weight");
                    string row=$"{start},{rate},{job},{diet},{day},{total/day:F4},{kg:F3},{reserve.GetValue(state):F3}";
                    csv.WriteLine(row);
                    if (start==70 && rate==1 && (diet=="reference" || diet=="meals")) Console.WriteLine(row);
                }
            }
        }
    }
}

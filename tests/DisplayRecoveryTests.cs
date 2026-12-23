using System;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
class DisplayRecoveryTests
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    static object Field(object obj, string name) { return obj.GetType().GetField(name, Flags).GetValue(obj); }
    static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    [STAThread] static void Main(string[] args)
    {
        WatchChecks();
        var asm = Assembly.LoadFrom(Path.GetFullPath(args[0]));
        var type = asm.GetType("SC6000DualMonitor.SolutionPane");
        int reloads = 0, changes = 0;
        using (var pane = (Control)Activator.CreateInstance(type, new object[] { null, new Action(delegate { reloads++; }), null }))
        {
            type.GetEvent("SolutionChanging").AddEventHandler(pane, new Action(delegate { changes++; }));
            type.GetEvent("SolutionChanged").AddEventHandler(pane, new Action(delegate { changes++; }));
            var reload = type.GetMethod("ReloadDisplay", Flags);
            reload.Invoke(pane, null);
            Check(reloads == 0, "Disconnected reload must be ignored");
            type.GetField("_connected", Flags).SetValue(pane, true);
            var inspection = type.GetProperty("Inspection").GetValue(pane, null);
            var counter = Field(inspection, "_counter");
            var outcome = asm.GetType("SC6000DualMonitor.InspectionOutcome");
            var eventType = asm.GetType("SC6000DualMonitor.InspectionResultEventArgs");
            var error = Activator.CreateInstance(eventType, new object[] { Enum.Parse(outcome, "Error"), "Module ID 18 / 0xE0000001" });
            inspection.GetType().GetMethod("OnResult", Flags).Invoke(inspection, new object[] { null, error });
            reload.Invoke(pane, null);
            var snapshot = counter.GetType().GetMethod("Read").Invoke(counter, null);
            Check((long)snapshot.GetType().GetProperty("Total").GetValue(snapshot, null) == 1, "Reload reset counts");
            Check(reloads == 1 && changes == 0, "Reload must not switch or rebind solution");
            Check(Field(inspection, "_lastError").ToString().Contains("ID 18"), "Lost error details");
            var ok = Activator.CreateInstance(eventType, new object[] { Enum.Parse(outcome, "Ok"), "OK" });
            inspection.GetType().GetMethod("OnResult", Flags).Invoke(inspection, new object[] { null, ok });
            Check(Field(inspection, "_lastError").ToString().Contains("ID 18"), "Success erased last error");
            type.GetField("_busy", Flags).SetValue(pane, true);
            reload.Invoke(pane, null);
            Check(reloads == 1, "Busy reload must be ignored");
        }
        Console.WriteLine("PASS: frontend-only recovery preserves counts and error details; disconnected/busy guards");
    }
    static void WatchChecks()
    {
        var w = new SC6000DualMonitor.DisplayWatch();
        Func<long,uint,uint,bool,string> step = (time, count, shown, blocked) => w.Observe(time, count, shown, blocked).ToString();
        Check(step(0,0,0,false)=="None" && step(120000,0,0,false)=="None","idle line reload");
        for(uint n=1;n<=100;n++)
            Check(step(120000+n*100,n,n-1,false)=="None","normal rendering lag at 10fps");
        Check(step(130050,100,100,false)=="None","latest rendered");
        Check(step(140000,101,100,false)=="None" && step(142999,130,100,false)=="None","stall grace period");
        Check(step(143000,131,100,false)=="Reload","counter advances but image stuck");
        Check(step(144000,132,0,false)=="None" && step(157999,134,0,false)=="None","retry throttled");
        Check(step(158000,135,0,false)=="Reload","retry after continued inspections");
        Check(step(158100,136,136,false)=="Confirmed","recovery confirmed only on new render");
        w.Reset();
        Check(step(0,1,0,false)=="None" && step(3000,1,0,false)=="Reload","one missing trigger");
        Check(step(500000,1,0,false)=="None","no repeated reload while idle");
        Check(step(500001,2,2,false)=="Confirmed","next camera frame restores");
        w.Reset();
        Check(step(0,1,0,true)=="None" && step(7000,50,0,true)=="None","protected view or settings");
        Check(step(8000,50,0,false)=="None" && step(9000,50,50,false)=="None","render after unblocking");
        w.ReloadStarted(10000,50);
        Check(step(10100,50,50,false)=="None" && step(10200,51,51,false)=="Confirmed","manual reload waits for a fresh inspection");
        w.Reset();
        Check(step(0,uint.MaxValue,uint.MaxValue,false)=="None" && step(10,1,uint.MaxValue,false)=="None" &&
            step(3010,1,uint.MaxValue,false)=="Reload","frame number wrap");
        Console.WriteLine("PASS: automatic display recovery, rate limit, same-frame, idle, hold and wraparound checks");
    }
}

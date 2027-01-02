using System;
using System.Collections.Generic;
using System.Reflection;
using System.IO;
using System.Linq;
using System.Runtime.Loader;

// Standalone metadata smoke test. Never invoke a Unity method or install a patch.
static class UnityCheck
{
    const string ExpectedVersion = "2.1.0";
    const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    static void Require(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }
    static void CheckReport(Assembly mod)
    {
        var plugin = mod.GetType("RaidReplay.Plugin", true);
        var attr = plugin.CustomAttributes.Single(a => a.AttributeType.Name == "BepInPlugin");
        Require((string)attr.ConstructorArguments[0].Value == "local.spt.raidreplay" &&
            (string)attr.ConstructorArguments[2].Value == ExpectedVersion &&
            mod.GetName().Version == new Version(ExpectedVersion + ".0") &&
            mod.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion == ExpectedVersion &&
            mod.GetCustomAttribute<AssemblyFileVersionAttribute>().Version == ExpectedVersion + ".0", "Plugin ID or version mismatch");
        var t = mod.GetType("RaidReplay.ReplayLog", true);
        string Map(string key) => (string)t.GetMethod("Map", Static).Invoke(null, new object[]{key});
        Require(Map("Interchange") == "Interchange" && Map("p_sensitive") == "unknown", "Map privacy");
        var root = Path.Combine(AppContext.BaseDirectory, "report-"+Guid.NewGuid().ToString("N"));
        string current = Path.Combine(root,"RaidReplay-report.txt"), previous = Path.Combine(root,"RaidReplay-previous.txt");
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var ctor = t.GetConstructors(flags).Single(c=>c.GetParameters().Length==3);
        var sourceType = ctor.GetParameters()[0].ParameterType;
        var createSource = sourceType.Assembly.GetType("BepInEx.Logging.Logger").GetMethod("CreateLogSource", Static);
        var source = createSource.Invoke(null,new object[]{"Offline"});
        object Start(string dir) => ctor.Invoke(new object[]{source, dir, "offline"});
        var log = Start(root);
        var note = t.GetMethod("Note", flags);
        void Write(string s) => note.Invoke(log,new object[]{s});
        var unity = createSource.Invoke(null,new object[]{"Unity"});
        var warning = sourceType.GetMethod("LogWarning",new[]{typeof(object)});
        t.GetMethod("BeginReplay",flags).Invoke(log,null);
        warning.Invoke(unity,new object[]{"Invalid Layer Index '11' private_name"});
        warning.Invoke(unity,new object[]{"Invalid Layer Index '11' private_name"});
        warning.Invoke(unity,new object[]{"Attempting to force a LOD on a disabled LODGroup"});
        warning.Invoke(source,new object[]{"Invalid Layer Index '11'"});
        t.GetMethod("EndReplay",flags).Invoke(log,null);
        warning.Invoke(unity,new object[]{"Invalid Layer Index '11'"});
        t.GetMethod("Dispose").Invoke(log,null);
        var counters = File.ReadAllText(current);
        Require(counters.Contains("disabledLOD=1") && counters.Contains("invalidLayer=2") &&
            !counters.Contains("invalidLayer=1") && !counters.Contains("private_name"),"Unity counters or listener lifecycle");
        var count = mod.GetType("RaidReplay.Codec", true).GetMethod("Count",Static);
        try { count.Invoke(null, new object[]{-1,4}); throw new Exception("Invalid count accepted"); }
        catch (TargetInvocationException e) when (e.InnerException is InvalidDataException)
        {
            var failure = new IOException(@"C:\Users\private_name\p_sensitive\raid.json?token=test",e.InnerException);
            t.GetMethod("LogError", flags).Invoke(log,new object[]{"Archive action",failure,@"C:\Users\private_name\ArchiveUI.cs",88});
        }
        string report = File.ReadAllText(current);
        Require(report.StartsWith("Raid Replay " + ExpectedVersion + " |") && report.Contains("ERROR ArchiveUI.cs:88") &&
            report.Contains("IOException") && report.Contains("InvalidDataException") && report.Contains("RaidReplay.Codec.Count") &&
            report.Contains("Tape.cs:") && !report.Contains("private_name") && !report.Contains("sensitive") &&
            !report.Contains("token=") && !report.Contains(@":\"), "Trace, inner cause or privacy failed");
        log = Start(root);
        Require(File.ReadAllText(previous)==report && !File.ReadAllText(current).Contains("ERROR"),"Rotation");
        for(int i=0;i<5000;i++)Write("same");
        Require(File.ReadAllLines(current).Length < 25,"Duplicate log flood");
        for(int i=0;i<90;i++)Write(i+new string('Я',2200));
        System.Threading.Tasks.Parallel.For(0,40,i=>Write("thread="+i+";"));
        Write("end");
        report=File.ReadAllText(current);
        Require(report.StartsWith("Raid Replay " + ExpectedVersion + " |") && report.EndsWith("end\n") && new FileInfo(current).Length <= 256*1024 &&
            Enumerable.Range(0,40).All(i=>report.Contains("thread="+i+";")), "Bounded concurrent report");
        log = Start(current); // a file in place of a directory
        Write("unwritable");
        Require((string)t.GetProperty("Location",flags).GetValue(log)==@"BepInEx\LogOutput.log" &&
            File.ReadAllText(current)==report,"Unavailable folder fallback");
        using (var locked = File.Open(current,FileMode.Open,FileAccess.Read,FileShare.None))
        {
            log=Start(root);
            Write("locked");
        }
        Require(File.ReadAllText(current)==report && Directory.GetFiles(root).Length==2,"Locked report overwritten");
        File.Delete(current);
        File.Delete(previous);
        Directory.Delete(root);
        Console.WriteLine($"PASS • {ExpectedVersion}, DLL report, exception chain and line numbers, privacy, restart, size limit, parallel writes and I/O errors");
    }
    static void Main(string[] args)
    {
        var bin = Path.Combine(args[0],"BepInEx");
        AssemblyLoadContext.Default.Resolving += (ctx, name) =>
        {
            foreach (var dir in new[]{"core","interop"})
            {
                string dll = Path.Combine(bin,dir,name.Name+".dll");
                if (File.Exists(dll)) return ctx.LoadFromAssemblyPath(dll);
            }
            return null;
        };
        var mod = AssemblyLoadContext.Default.LoadFromAssemblyPath(args[1]);
        CheckReport(mod);
        FilmLightingChecks.Run(mod);
        var types=mod.GetTypes();
        foreach (var t in types)
            foreach (var m in t.GetMethods(Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                _=m.GetParameters();

        var isolation = mod.GetType("RaidReplay.SceneIsolation", true);
        var scenes = (Dictionary<int,byte[]>)isolation.GetField("SceneScripts",Static).GetValue(null);
        var collect=isolation.GetMethod("Collect",Static);
        var methods=(HashSet<MethodBase>)collect.Invoke(null,new object[]{scenes.Keys});
        // EFT 48982, Interchange. Reproduce the exact set from the crash at scene isolation.
        var mall = (HashSet<MethodBase>)collect.Invoke(null,new object[]{Enumerable.Range(54,12)});
        bool Shared(MethodBase m) => m.CustomAttributes.Any(a =>
            a.AttributeType.FullName=="Il2CppInterop.Common.Attributes.SharedBodyAttribute");
        string NameOf(MethodBase m) => m.DeclaringType.FullName+"."+m.Name;
        var callbacks=(List<MethodInfo>)mod.GetType("RaidReplay.GameLocomotion",true)
            .GetMethod("Callbacks",Static).Invoke(null,null);
        Require(callbacks.Count==14 && !callbacks.Any(Shared) && callbacks.All(m=>!m.IsStatic &&
            m.ReturnType==typeof(void) && m.GetParameters()[0].ParameterType.FullName=="UnityEngine.Animator"),
            "Unsafe animator callback");
        Console.WriteLine($"PASS • {callbacks.Count} isolated EFT state callbacks, no shared method bodies");
        Console.WriteLine($"Interchange • {mall.Count} callbacks, shared: {mall.Count(Shared)}");
        Require(mall.Any(m=>NameOf(m)=="LocationScene.Awake"),"Missing LocationScene gate");
        Require(!mall.Any(m=>NameOf(m)=="EFT.Visual.Flicker.OnDestroy" || NameOf(m)=="CullingObject.Awake"),
            "Unsafe Interchange callback");
        Require(!methods.Any(Shared),"Shared callbacks: "+string.Join(", ",methods.Where(Shared).Select(NameOf)));
        Require(methods.Count>20,"Empty callback list");
        foreach (var method in methods)
            Require(!method.IsStatic && !method.ContainsGenericParameters && method.GetMethodBody()!=null,method.ToString());
        try
        {
            collect.Invoke(null,new object[]{new[]{-1}});
            throw new Exception("Unknown scene not rejected");
        }
        catch(TargetInvocationException ex) when(ex.InnerException is InvalidOperationException) {}
        var visual=mod.GetType("RaidReplay.ReplayMap",true).GetMethod("IsVisual",Static);
        var env=isolation.GetMethod("FilmEnvironment",Static);
        bool Profile(int id)=>(bool)env.Invoke(null,new object[]{id});
        Require(Profile(525) && Profile(540) && Profile(15) && !Profile(524) && !Profile(115),
            "FilmMaker environment scenes");
        // The global stack can be claimed before sceneLoaded, even on a second replay.
        // Check each plan separately so another scene cannot supply the missing gate.
        var environments = scenes.Keys.Where(Profile).ToArray();
        foreach (int id in environments)
        {
            var plan = (HashSet<MethodBase>)collect.Invoke(null,new object[]{new[]{id}});
            var gates = plan.Where(m=>m.DeclaringType.FullName=="RenderStackController").ToArray();
            foreach (string name in new[]{"Initialize","Deinitialize","OnDestroy"})
                Require(gates.Count(m=>m.Name==name && !Shared(m) && m.GetParameters().Length==0)==1,
                    $"Scene {id} missing RenderStackController.{name} gate");
            Require(!gates.Any(m=>m.Name=="Awake"),"Shared RenderStackController.Awake patched");
            var init=plan.Where(m=>m.Name=="Init").Select(NameOf).ToHashSet();
            Require(init.SetEquals(new[]{"EnvironmentManagerBase.Init","EFT.EnvironmentEffect.EnvironmentManager.Init"}),
                $"Scene {id} missing environment isolation or unrelated Init blocked");
            Require(!plan.Any(m=>NameOf(m)=="EnvironmentManagerBase.Awake" || m.Name=="CheckTriggersTick"),
                "Unsafe environment hook");
        }
        Require(!methods.Any(m=>(m.Name=="Initialize" || m.Name=="Deinitialize") &&
            m.DeclaringType.FullName!="RenderStackController"), "Unrelated initialization blocked");
        Require(!mall.Any(m=>m.DeclaringType.FullName=="RenderStackController"),"Unexpected render gate on geometry-only plan");
        var pending=isolation.GetField("pending",Static);
        var owned=(HashSet<int>)isolation.GetField("owned",Static).GetValue(null);
        var replayScene=isolation.GetMethod("IsReplayScene",Static);
        bool Blocked(int handle,int index)=>(bool)replayScene.Invoke(null,new object[]{handle,index});
        foreach (int index in new[]{67,525,525})
        {
            Require(!Blocked(42,index) && !Blocked(43,-1),"Live scene blocked before replay");
            pending.SetValue(null,index);
            Require(Blocked(42,index) && !Blocked(43,1),"Wrong scope during Awake");
            owned.Add(42);
            pending.SetValue(null,-1);
            Require(Blocked(42,index) && !Blocked(43,index),"Wrong scene handle during teardown");
            isolation.GetMethod("End",Static).Invoke(null,null);
            Require(!Blocked(42,index),"Gate leaked into next raid");
        }
        Console.WriteLine($"PASS • RenderStack and EnvironmentManager isolation for {environments.Length} environment scenes, including Lab and both Factory variants");
        Require(mod.GetType("RaidReplay.FilmExposure")==null && mod.GetType("RaidReplay.FilmPost")==null,
            "Manual FilmMaker grading included");
        Require(scenes.ContainsKey(115) && scenes.ContainsKey(758) &&
            (bool)visual.Invoke(null,new object[]{"Assets/Content/Locations/Laboratory/Laboratory_DesignStuff.unity"}) &&
            (bool)visual.Invoke(null,new object[]{"Assets/Content/Locations/Laboratory_Event/Laboratory_Event_DesignStuff.unity"}),
            "Lab cylinders missing");
        bool Included(string name) => (bool)visual.Invoke(null,new object[]{"Assets/Content/Locations/Test/"+name+".unity"});
        Require(Included("Factory_Rework_Basement") && !Included("Factory_Rework_AI") &&
            !Included("Terminal_Scripts") && !Included("Icebreaker_cutscene_01") && !Included("Test_Loot") &&
            !Included("Laboratory_DesignStuff") && !Included("Test_DesignStuff"), "Scene filter");
        Console.WriteLine($"PASS • DLL loaded offline, {types.Length} types, {scenes.Count} scene records, {methods.Count} lifecycle methods. Unknown scene rejected.");
    }
}

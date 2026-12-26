using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Lab.Tests;

internal static class Program
{
    private const string Run = "0123456789abcdef0123456789abcdef";
    private static readonly Version Expected = typeof(GameSession).Assembly.GetName().Version;
    private static int count;

    private static void Verify(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException(label);
        ++count;
    }

    private static void Metadata()
    {
        using var file = File.OpenRead(typeof(Observer).Assembly.Location);
        using var pe = new PEReader(file);
        var md = pe.GetMetadataReader();
        var assembly = md.GetAssemblyDefinition();
        Verify(md.GetString(assembly.Name) == "HillCrew.LiveProbe", "separate assembly");
        Verify(pe.PEHeaders.CoffHeader.Machine == Machine.Amd64, "x64");
        var refs = md.AssemblyReferences.Select(h => md.GetAssemblyReference(h))
            .ToDictionary(a => md.GetString(a.Name), a => a.Version);
        Verify(refs["MelonLoader"] == new Version(0,7,3,0), "real loader reference");
        Verify(refs["HillCrew"] == Expected, "plugin assembly reference");
        Verify(refs.Keys.All(n => n is "HillCrew" or "MelonLoader" || n.StartsWith("System.")), "no game dependencies");
        var names = md.TypeDefinitions.Select(h => md.GetTypeDefinition(h))
            .Select(t => md.GetString(t.Namespace) + "." + md.GetString(t.Name)).ToArray();
        Verify(names.Contains("HillCrew.Lab.ProbeMod") && names.Contains("HillCrew.Lab.ILiveCheck"), "entry and contract");
        Verify(!names.Any(n => n.Contains(".Tests.") || n.StartsWith("HillCrew.Host.")), "no tests or production sources");
        var blobs = assembly.GetCustomAttributes().Select(h => md.GetCustomAttribute(h))
            .Select(a => Encoding.UTF8.GetString(md.GetBlobBytes(a.Value))).ToArray();
        Verify(blobs.Any(s => s.Contains("HillCrew.Lab.ProbeMod") && s.Contains("Hill Crew Live Probe")), "mod identity");
        Verify(blobs.Any(s => s.Contains("Funselektor") && s.Contains("over the hill")), "game binding");
        Verify(blobs.Any(s => s.Contains("ExpectedHillCrewVersion") && s.Contains(Expected.ToString())), "version stamp");
    }

    private static void Journal(string root)
    {
        string sentinel = Path.Combine(root, "armed.txt");
        string output = Path.Combine(root, "events.jsonl");
        void Denied(string id, string path, string label)
        {
            using var log = Milestones.Open(id, path);
            Verify(log == null && !File.Exists(output), label);
        }
        Denied(Run, root, "missing directory");
        Verify(!Directory.Exists(root), "no automatic directory creation");
        Directory.CreateDirectory(root);
        Denied(Run, root, "missing sentinel");
        File.WriteAllText(sentinel, Run);
        foreach (var bad in new[] { null, "", Run.ToUpperInvariant(), Run[..31], Run + "0", Run[..31] + "g" })
            Denied(bad, root, "invalid id");
        Denied(Run, null, "no path");
        Denied(Run, Path.GetRelativePath(Environment.CurrentDirectory, root), "relative path");
        Denied(new string('0', 32), root, "mismatched sentinel");
        File.WriteAllText(sentinel, Run + "\n");
        Denied(Run, root, "trailing newline");
        File.WriteAllText(sentinel, Run, new UTF8Encoding(true));
        Denied(Run, root, "BOM");
        File.WriteAllText(sentinel, Run);
        using (var log = Milestones.Open(Run, root))
        {
            Verify(log != null, "armed");
            log.Report("probe-loaded", true, "melon-init");
            log.Report("unity-frame", true, "melon-onupdate");
            for (int i = 0; i < 500; i++) log.Report("unity-frame", true, "duplicate");
            Verify(File.ReadAllLines(output).Length == 2, "fresh evidence readable while open");
            log.Report("turn-2", false, "attempts=3");
            log.Report("a" + new string('x', 47), true, new string('x', 160));
            log.Report("bad--event", true, "discard");
            log.Report("bad\nname", true, "discard");
            log.Report("invalid", true, new string('x', 161));
            log.Report("forbidden", true, "discard\nmore");
            log.Dispose();
            log.Report("closed", true, "");
        }
        string raw = File.ReadAllText(output);
        Verify(raw.EndsWith("\n") && !raw.Contains("duplicate") && !raw.Contains("discard"), "compact sanitized rows");
        string[] lines = File.ReadAllLines(output);
        Verify(lines.Length == 5, "one row per milestone");
        long previous = -1;
        foreach (string line in lines)
        {
            using var document = JsonDocument.Parse(line);
            var obj = document.RootElement;
            Verify(obj.EnumerateObject().Select(p => p.Name).SequenceEqual(new[] {"run","ms","check","pass","detail"}), "exact fields");
            Verify(obj.GetProperty("run").GetString() == Run && obj.GetProperty("ms").GetInt64() >= previous, "identity and time");
            previous = obj.GetProperty("ms").GetInt64();
            Verify(obj.GetProperty("check").GetString().Length <= 48 &&
                obj.GetProperty("detail").GetString().Length <= 160 &&
                obj.GetProperty("pass").ValueKind is JsonValueKind.True or JsonValueKind.False, "field types and bounds");
        }
        Verify(lines[^1].Contains("invalid-report") && lines[^1].Contains("\"pass\":false"), "bad reports fail safely");
        using var blocked = Milestones.Open(Run, root);
        Verify(blocked == null && File.ReadAllText(output) == raw, "stale file untouched");
    }

    private static void Lifecycle(string root)
    {
        string output = Path.Combine(root, "events.jsonl");
        string sentinel = Path.Combine(root, "armed.txt");
        Directory.CreateDirectory(root);
        File.WriteAllText(sentinel, Run);
        using var log = Milestones.Open(Run, root);
        Verify(log.Active, "active run");
        log.Report("test-a", true, "before");
        log.Report("test-a", true, "repeat");
        log.Report("test-b", false, "failed-first");
        for (int i = 0; i < 500; ++i)
        {
            log.Report("test-a", false, "regression");
            log.Report("test-a", true, "recovered");
            log.Report("test-b", true, "recovered");
            log.Report("test-b", false, "repeat");
        }
        string[] lines = File.ReadAllLines(output);
        Verify(lines.Length == 3 && lines[0].Contains("before") && lines[1].Contains("failed-first") &&
            lines[2].Contains("regression") && lines[2].Contains("\"pass\":false"), "later failure wins exactly once");
        for (int i = 0; i < 500; ++i)
            log.Report("test-check-" + i, true, "new");
        lines = File.ReadAllLines(output);
        Verify(lines.Length == 129 && lines[^1].Contains("check-limit"), "bounded distinct milestone count");
        log.Report("test-check-0", false, "late-failure");
        Verify(File.ReadAllLines(output)[^1].Contains("late-failure"), "regression after reaching capacity");
        File.WriteAllText(sentinel, new string('0',32));
        log.Report("test-check-1", false, "revoked");
        Verify(!log.Active && !File.ReadAllText(output).Contains("revoked"), "revocation stops the writer");
        File.WriteAllText(sentinel, Run);
        Verify(!log.Active, "no implicit rearm");
    }

    private sealed class Counting : ILiveCheck
    {
        internal static int Bound, Ticks, Events, Disposed;
        internal static Action<string, bool, string> Send;
        public void Bind(GameSession session, ICrew bus, Action<string, bool, string> report)
        {
            ++Bound;
            Send = report;
            bus.On<Hand>(_ => ++Events); // Intentionally leave subscription cleanup to the wrapper.
        }
        public void Tick(long now) { ++Ticks; }
        public void Dispose() { ++Disposed; }
    }

    private sealed class Thrower : ILiveCheck
    {
        internal static string At;
        private static void Fail(string stage)
        {
            if (At == stage) throw new Exception("unsafe text");
        }
        public void Bind(GameSession session, ICrew bus, Action<string, bool, string> report)
        {
            Fail("bind");
            bus.On<Hand>(_ => Fail("event"));
        }
        public void Tick(long now) => Fail("tick");
        public void Dispose() => Fail("dispose");
    }

    private static void Native(string local)
    {
        var clock = new DateTime(2026, 11, 1, 1, 0, 0, DateTimeKind.Utc);
        var root = Path.Combine(local, "HillCrew", "Lab", "native");
        var folder = Path.Combine(root, Run);
        var active = Path.Combine(root, "active.txt");
        var armed = Path.Combine(folder, "armed.txt");
        var events = Path.Combine(folder, "events.jsonl");
        Milestones Start(string id = null, string directory = null) =>
            Milestones.ForLaunch(id, directory, local, () => clock);
        void Write(string name, string contents, int minutes = 0)
        {
            File.WriteAllText(name, contents);
            File.SetLastWriteTimeUtc(name, clock.AddMinutes(minutes));
        }
        Verify(Start() == null && !Directory.Exists(local), "no native directories created");
        Verify(Milestones.ForLaunch(null, null, null) == null &&
            Milestones.ForLaunch(null, null, "relative") == null, "missing or relative local root");
        Directory.CreateDirectory(folder);
        Write(armed, Run);
        Verify(Start() == null, "missing active marker");
        foreach (var bad in new[]{Run.ToUpperInvariant(), Run[..31], Run+"\n", Run[..31]+"g", new string('1',32)})
        {
            Write(active, bad);
            Verify(Start() == null, "invalid active marker");
        }
        Write(active, Run);
        Write(armed, new string('2',32));
        Verify(Start() == null, "marker mismatch");
        Write(armed, Run+"\r\n");
        Verify(Start() == null, "armed marker newline");
        Write(armed, Run, -120);
        Verify(Start() == null, "stale armed marker");
        Write(armed, Run);
        Write(active, Run, -120);
        Verify(Start() == null, "stale active marker");
        Write(active, Run, 1);
        Verify(Start() == null, "future active marker");
        Write(active, Run);
        Verify(Start(Run) == null && Start(null, folder) == null && Start("") == null &&
            Start(null,"") == null && Start("", "") == null && !File.Exists(events), "no partial environment fallback");
        string env = Path.Combine(local, "explicit");
        Directory.CreateDirectory(env);
        Write(Path.Combine(env, "armed.txt"), Run, -300);
        using (var explicitRun = Start(Run,env))
            Verify(explicitRun != null && File.Exists(Path.Combine(env,"events.jsonl")) && !File.Exists(events),
                "explicit environment keeps its original behavior");
        using var log = Start();
        Verify(log != null && log.Active && File.Exists(events), "native admission");
        log.Report("probe-loaded", true, "melon-init");
        Verify(File.ReadAllText(events).Contains(Run) && Start() == null, "native output identity and stale output refusal");
        Write(active, new string('3',32));
        log.Report("unity-frame", true, "revoked");
        Verify(!log.Active && !File.ReadAllText(events).Contains("revoked"), "active marker revoked");
        foreach (string id in new[]{new string('4',32),new string('5',32)})
        {
            var sub = Path.Combine(root,id);
            Directory.CreateDirectory(sub);
            string arm = Path.Combine(sub,"armed.txt");
            Write(active,id);
            Write(arm,id,-119);
            using var run = Start();
            Verify(run != null && run.Active, "valid minute remaining");
            if (id[0] == '4') Write(arm,Run);
            else
            {
                Write(arm,id);
                clock = clock.AddMinutes(1);
            }
            run.Report("unity-frame",true,"late");
            Verify(!run.Active && new FileInfo(Path.Combine(sub,"events.jsonl")).Length == 0,
                "armed marker revoked or original deadline reached");
        }
        if (OperatingSystem.IsWindows())
        {
            foreach (string kind in new[]{"junction","hardlink"})
            {
                var linked = local + "-" + kind;
                var bad = Milestones.ForLaunch(null,null,linked);
                Verify(bad == null && !File.Exists(Path.Combine(linked,"HillCrew","Lab","native",Run,"events.jsonl")),
                    "refuse " + kind);
            }
        }
    }

    private static void Sessions()
    {
        var rows = new List<(string Id, bool Pass, string Detail)>();
        void Report(string id, bool pass, string detail) => rows.Add((id, pass, detail));
        using var session = new GameSession(new CrewSettings(), new GameWorld(null,null,null,null), _ => false, _ => false, _ => {});
        using var a = new CrewBus(new Frame(1,1,true,0,.01f));
        using var b = new CrewBus(new Frame(1,2,false,0,.01f));
        Type[] found = Observer.Discover(new[] {typeof(object), typeof(ILiveCheck), typeof(Counting)});
        Verify(found.SequenceEqual(new[] {typeof(Counting)}), "discovery");
        using var probe = new Observer(Report, Expected, found);
        probe.Update(session, a, 20, true, 0);
        Verify(rows.Count == 0 && Counting.Bound == 0, "no session before registration and match");
        Verify(!probe.Matches(new Version(1,2,3,4), Expected.ToString(3)), "wrong assembly");
        Verify(!probe.Matches(Expected, "garbage") && rows[^1].Detail == "version-mismatch", "wrong loader identity");
        rows.Clear();
        Verify(probe.Matches(Expected, Expected.ToString(3)) && rows.Single().Id == "plugin-loaded", "matching versions");
        probe.Update(null, null, 80, true, 10);
        Verify(rows.Count == 1, "waiting for host");
        probe.Update(session, a, 80, true, 20);
        probe.Update(session, a, 80, true, 30);
        Verify(Counting.Bound == 1 && Counting.Ticks == 2 && rows[^1].Id == "session-ready", "once per session");
        a.Emit(new Hand(1,default));
        Verify(Counting.Events == 1, "observes existing events");
        probe.Update(session, a, 81, false, 40);
        probe.Update(session, a, 81, true, 50);
        Verify(!rows.Any(r => r.Id == "input-callback"), "unbound sample and stale count excluded");
        Counting.Send("input-callback", true, "spoof");
        Verify(rows[^1].Detail == "reserved-id", "checker cannot spoof critical evidence");
        a.Restart(a.Current with { Epoch = 2 }, "reset");
        a.Emit(new Hand(1,default));
        Verify(Counting.Disposed == 1 && Counting.Events == 1, "disposes before host shutdown");
        Counting.Send("old-result", true, "old");
        Verify(rows[^1].Detail == "reserved-id", "ignores stale report");
        probe.Update(session, b, 90, true, 60);
        Verify(Counting.Bound == 2 && !rows.Any(r => r.Id == "input-callback"), "new baseline after reset");
        probe.Update(session, b, 93, true, 70);
        probe.Update(session, b, 98, true, 80);
        Verify(rows.Single(r => r.Id == "input-callback") == ("input-callback",true,"new-samples=3"), "actual fresh delta");
        probe.Update(session, a, 100, true, 90);
        Verify(Counting.Disposed == 2 && Counting.Bound == 3, "host replacement");
        probe.Update(null,null,0,false,100);
        probe.Dispose();
        Verify(Counting.Disposed == 3, "host lost, idempotent shutdown");

        int commands = 0, tail = 0;
        using var cmd = a.On<Intent>(_ => ++commands);
        using var guard = new PassiveCheck(new Counting(), a, Report);
        try { guard.Emit(new Intent(ActionKind.Exit, default)); }
        catch (InvalidOperationException) { }
        Verify(commands == 0, "passive view cannot emit commands");
        foreach (string stage in new[] {"bind","event","tick","dispose"})
        {
            Thrower.At = stage;
            using var wrapper = new PassiveCheck(new Thrower(), a, Report);
            wrapper.Bind(session);
            using var after = a.On<Hand>(_ => ++tail);
            a.Emit(new Hand(1,default));
            wrapper.Tick(1);
            wrapper.Dispose();
            Verify(rows[^1] == ("probe-error",false,stage), "safe exception " + stage);
        }
        Verify(tail == 4 && rows.All(r => !r.Detail.Contains("unsafe")), "game dispatch insulated");
    }

    public static void Main(string[] args)
    {
        Metadata();
        Journal(Path.Combine(args.Single(), "journal"));
        Lifecycle(Path.Combine(args.Single(), "lifecycle"));
        Native(Path.Combine(args.Single(), "native-synthetic"));
        Sessions();
        Console.WriteLine($"PASS {count} offline LiveProbe assertions");
    }
}

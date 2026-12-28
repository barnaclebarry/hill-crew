using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Tests;

internal static partial class Program
{
    private static int _passed;
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Failed: " + name);
        _passed++;
        Console.WriteLine("PASS " + name);
    }

    private static TError Expect<TError>(Action action) where TError : Exception
    {
        try { action(); } catch (TError e) { return e; }
        throw new Exception("Expected " + typeof(TError).Name);
    }

    private static int Main()
    {
        try
        {
            TestBus();
            TestHost();
            MoreTests();
            ContextChecks();
            WaterControlsTests();
            OverlayChecks();
            ChallengeTests();
            MarkerChecks();
            Console.WriteLine($"PASS {_passed} offline checks. Modules present: " +
                string.Join(", ", CrewHost.Discover().Select(x => x.Name)));
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }

    static partial void MoreTests();

    private static void TestBus()
    {
        var start = new Frame(1, 1, true, 1000, 0.02f);
        using var bus = new CrewBus(start);
        var trace = new List<string>();
        using var first = bus.On<int>(i => { trace.Add("first" + i); bus.Emit("nested"); });
        var second = bus.On<int>(i => trace.Add("second" + i));
        using var nested = bus.On<string>(trace.Add);
        bus.Emit(5);
        Check(string.Join("/", trace) == "first5/second5/nested", "nested events use FIFO ordering");
        trace.Clear();
        second.Dispose();
        second.Dispose();
        bus.Emit(6);
        Check(string.Join("/", trace) == "first6/nested", "unsubscribe is idempotent");
        trace.Clear();
        Task.Run(() =>
        {
            Expect<InvalidOperationException>(() => bus.Emit(3));
            bus.Post(1, 7);
            bus.Post(44, 8);
        }).GetAwaiter().GetResult();
        Check(trace.Count == 0, "no cross-thread delivery");
        using var frames = bus.On<Frame>(f => trace.Add(bus.Current == f ? "current" : "wrong"));
        bus.Advance(start with { NowMs = 1020 });
        Check(string.Join("/", trace) == "first7/nested/current", "only current epoch delivered before frame");
        Expect<InvalidOperationException>(() => bus.Advance(start));
        var t1 = new Truck(101, 1);
        var t2 = new Truck(101, 2);
        var body = new object();
        bus.Track(t1, body);
        Check(bus.FindTruck(t1) == body && bus.FindTruck(t2) == null, "different generations do not alias");
        bus.Register<IList<string>>(trace);
        Check(bus.GetService(typeof(IList<string>)) == trace, "typed local services");
        bool reset = false;
        using var resets = bus.On<Reset>(r => reset = r.Epoch == 2 && bus.FindTruck(t1) != null);
        trace.Clear();
        bus.Post(1, "late");
        bus.Restart(start with { Epoch = 2 }, "map");
        bus.Advance(start with { Epoch = 2 });
        Check(reset && bus.FindTruck(t1) == null && trace.SequenceEqual(new[]{"current"}), "reset allows restoration then drops stale objects and callbacks");
        using var fail = bus.On<bool>(_ => { bus.Emit("stale"); throw new InvalidOperationException(); });
        Expect<InvalidOperationException>(() => bus.Emit(true));
        trace.Clear();
        bus.Emit("fresh");
        Check(trace.SequenceEqual(new[]{"fresh"}), "failed dispatch cannot leak pending actions");
        bus.Dispose();
        Check(!bus.Post(2, "discard"), "shutdown ignores late callbacks");
    }

    private sealed class Sample : IModule
    {
        public int Binds, Disposes;
        public void Bind(ICrew bus) => Binds++;
        public void Dispose() => Disposes++;
    }

    private static void TestHost()
    {
        var sample = new Sample();
        using var runtime = new CrewHost(new Frame(1, 1, true, 0, 0));
        runtime.Start(new[] { sample });
        Expect<InvalidOperationException>(() => runtime.Start());
        Check(!runtime.Complete && runtime.Module<Sample>() == sample && sample.Binds == 1, "isolated module binds once");
        runtime.Dispose();
        runtime.Dispose();
        Check(sample.Disposes == 1, "module disposed once");
        foreach (var t in CrewHost.Discover())
            Check(typeof(IModule).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) != null, "module contract " + t.FullName);
    }
}

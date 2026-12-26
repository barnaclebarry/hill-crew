using System;
using System.Collections.Generic;
using System.Linq;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Lab;

internal sealed class Observer : IDisposable
{
    private readonly Action<string, bool, string> report;
    private readonly Version expected;
    private readonly Type[] types;
    private readonly List<PassiveCheck> active = new();
    private ICrew bus;
    private GameSession session;
    private IDisposable reset;
    private int samples;
    private bool matched, inputSeen;

    internal Observer(Action<string, bool, string> report, Version expected, Type[] types = null)
    {
        this.report = report;
        this.expected = expected;
        this.types = types ?? Discover(typeof(Observer).Assembly.GetTypes());
    }

    internal static Type[] Discover(IEnumerable<Type> candidates) => candidates
        .Where(t => t.IsClass && !t.IsAbstract && !t.ContainsGenericParameters && typeof(ILiveCheck).IsAssignableFrom(t))
        .OrderBy(t => t.FullName, StringComparer.Ordinal).ToArray();

    internal bool Matches(Version assembly, string melon)
    {
        bool ok = assembly == expected && Version.TryParse(melon, out var info) &&
            info.Major == expected.Major && info.Minor == expected.Minor && info.Build == expected.Build &&
            Math.Max(info.Revision, 0) == expected.Revision;
        if (!ok)
        {
            Reset();
            report("plugin-loaded", false, "version-mismatch");
        }
        else if (!matched) report("plugin-loaded", true, "version=" + expected.ToString(3));
        return matched = ok;
    }

    internal void Update(GameSession next, ICrew current, int counter, bool bound, long now)
    {
        if (!matched || next == null || current == null)
        {
            Reset();
            return;
        }
        if (session != next || bus != current)
        {
            Reset();
            bus = current;
            session = next;
            samples = counter;
            report("session-ready", true, "host-complete");
            foreach (var type in types)
            {
                try
                {
                    var check = (ILiveCheck)Activator.CreateInstance(type, nonPublic: true);
                    var binding = new PassiveCheck(check, bus, report);
                    active.Add(binding);
                    binding.Bind(session);
                }
                catch (Exception) { report("probe-error", false, "construct"); }
            }
            reset = current.On<Reset>(_ => Reset());
        }
        // Samples is cumulative over GameSession's lifetime, including replaced hosts.
        // Only a fresh positive delta while the production callback is bound counts.
        if (!inputSeen && bound && counter > samples && samples >= 0)
        {
            inputSeen = true;
            report("input-callback", true, "new-samples=" + (counter - samples));
        }
        samples = counter;
        foreach (var check in active) check.Tick(now);
    }

    internal void Reset()
    {
        reset?.Dispose();
        reset = null;
        foreach (var binding in active) binding.Dispose();
        active.Clear();
        bus = null;
        session = null;
    }

    public void Dispose() => Reset();
}

// Give each check a subscription-only view. A throwing callback must never unwind
// CrewBus.Flush(), which would discard unrelated pending gameplay messages.
internal sealed class PassiveCheck : ICrew, IDisposable
{
    private readonly ILiveCheck check;
    private readonly ICrew source;
    private readonly Action<string, bool, string> report;
    private readonly List<IDisposable> listeners = new();
    private bool disposed;

    internal PassiveCheck(ILiveCheck check, ICrew source, Action<string, bool, string> report)
    {
        this.check = check;
        this.source = source;
        this.report = report;
    }

    internal void Bind(GameSession session)
    {
        try { check.Bind(session, this, Result); }
        catch (Exception) { Fault("bind"); }
    }

    internal void Tick(long now)
    {
        if (disposed) return;
        try { check.Tick(now); }
        catch (Exception) { Fault("tick"); }
    }

    private void Result(string id, bool pass, string detail)
    {
        if (disposed) return;
        if (id is "probe-loaded" or "plugin-loaded" or "session-ready" or "unity-frame" or "input-callback" or "probe-error")
            report("probe-error", false, "reserved-id");
        else report(id, pass, detail);
    }

    public Frame Current => source.Current;
    public object FindTruck(Truck key) => source.FindTruck(key);
    public void Emit<T>(T message) => throw new InvalidOperationException("passive-only");
    public void Report(string component, string message) => throw new InvalidOperationException("passive-only");

    public IDisposable On<T>(Action<T> callback)
    {
        if (disposed) throw new ObjectDisposedException(nameof(PassiveCheck));
        var subscription = source.On<T>(message =>
        {
            if (disposed) return;
            try { callback(message); }
            catch (Exception) { Fault("event"); }
        });
        listeners.Add(subscription);
        return subscription;
    }

    private void Fault(string code)
    {
        report("probe-error", false, code);
        Dispose();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var listener in listeners)
        {
            try { listener.Dispose(); }
            catch (Exception) { report("probe-error", false, "unsubscribe"); }
        }
        listeners.Clear();
        try { check.Dispose(); }
        catch (Exception) { report("probe-error", false, "dispose"); }
    }
}

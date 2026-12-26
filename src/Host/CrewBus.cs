using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using HillCrew.V1;

namespace HillCrew.Host;

/// <summary>One bus per local session. Only Post is callable off the game thread.</summary>
public sealed class CrewBus : ICrew, IServiceProvider, IDisposable
{
    private const int InboxLimit = 512;
    private const int MaxEventsPerFlush = 8192;
    private readonly int _owner = Environment.CurrentManagedThreadId;
    private readonly Action<string, string> _report;
    private readonly Dictionary<Type, object> _services = new();
    private readonly Dictionary<Type, List<Subscription>> _handlers = new();
    private readonly Dictionary<Truck, object> _vehicles = new();
    private readonly Queue<object> _events = new();
    private readonly Queue<(uint Epoch, object Message)> _inbox = new();
    private bool _dispatching;
    private volatile bool _disposed;
    public Frame Current { get; private set; }

    public CrewBus(Frame initial, Action<string, string> report = null)
    {
        ValidateFrame(initial);
        Current = initial;
        _report = report ?? ((_, _) => { });
    }

    private static void ValidateFrame(Frame value)
    {
        if (value.Epoch == 0 || value.NowMs < 0 || !float.IsFinite(value.DeltaSeconds) || value.DeltaSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(value));
    }

    private void CheckAccess()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(CrewBus));
        if (_owner != Environment.CurrentManagedThreadId)
            throw new InvalidOperationException("Call Post to transfer work to the game thread.");
    }

    public void Register<T>(T service) where T : class
    {
        CheckAccess();
        _services.Add(typeof(T), service ?? throw new ArgumentNullException(nameof(service)));
    }

    public object GetService(Type type)
    {
        CheckAccess();
        return _services.TryGetValue(type, out var value) ? value : null;
    }

    public void Track(Truck truck, object vehicle)
    {
        CheckAccess();
        if (truck.Generation == 0) throw new ArgumentOutOfRangeException(nameof(truck));
        _vehicles[truck] = vehicle ?? throw new ArgumentNullException(nameof(vehicle));
    }

    public void Forget(Truck truck)
    {
        CheckAccess();
        if (_vehicles.Remove(truck)) Emit(new TruckLost(truck));
    }

    public object FindTruck(Truck truck)
    {
        CheckAccess();
        return _vehicles.TryGetValue(truck, out var value) ? value : null;
    }

    public void Report(string component, string message)
    {
        CheckAccess();
        _report(component, message);
    }

    private sealed class Subscription : IDisposable
    {
        private readonly List<Subscription> _list;
        public Action<object> Callback { get; private set; }
        public Subscription(List<Subscription> list, Action<object> callback)
        {
            _list = list;
            Callback = callback;
        }

        public void Dispose()
        {
            if (Callback == null) return;
            Callback = null;
            _list.Remove(this);
        }
    }

    public IDisposable On<T>(Action<T> callback)
    {
        CheckAccess();
        if (callback == null) throw new ArgumentNullException(nameof(callback));
        if (!_handlers.TryGetValue(typeof(T), out var list))
            _handlers[typeof(T)] = list = new();
        var entry = new Subscription(list, value => callback((T)value));
        list.Add(entry);
        return entry;
    }

    public bool Post<T>(uint epoch, T message)
    {
        if (message is null or Frame or Reset) return false;
        lock (_inbox)
        {
            if (_disposed || _inbox.Count >= InboxLimit) return false;
            _inbox.Enqueue((epoch, message));
            return true;
        }
    }

    public void Advance(Frame next, Action<CrewBus> beforeFrame = null)
    {
        CheckAccess();
        ValidateFrame(next);
        if (_dispatching) throw new InvalidOperationException("Frames cannot be nested.");
        if (next.Epoch != Current.Epoch || next.Me != Current.Me || next.IsHost != Current.IsHost ||
            next.NowMs < Current.NowMs)
            throw new InvalidOperationException("Clock, role or session changed. Restart the session first.");
        Current = next;
        beforeFrame?.Invoke(this);
        lock (_inbox)
        {
            while (_inbox.TryDequeue(out var row))
                if (row.Epoch == next.Epoch) _events.Enqueue(row.Message);
        }
        Flush();
        Emit(next);
    }

    public void Restart(Frame next, string reason)
    {
        CheckAccess();
        ValidateFrame(next);
        if (_dispatching || next.Epoch == Current.Epoch)
            throw new InvalidOperationException("Restart requires a new epoch between dispatches.");
        lock (_inbox) _inbox.Clear();
        _events.Clear();
        Current = next;
        try { Emit(new Reset(next.Epoch, reason)); }
        finally { _vehicles.Clear(); }
    }

    public void Emit<T>(T message)
    {
        CheckAccess();
        if (message == null) throw new ArgumentNullException(nameof(message));
        _events.Enqueue(message);
        Flush();
    }

    private void Flush()
    {
        if (_dispatching) return;
        _dispatching = true;
        try
        {
            int delivered = 0;
            while (_events.TryDequeue(out var message))
            {
                if (++delivered > MaxEventsPerFlush)
                    throw new InvalidOperationException("Recursive event storm. Stopping this dispatch.");
                if (!_handlers.TryGetValue(message.GetType(), out var list) || list.Count == 0) continue;
                // Changes made during a callback take effect on the next message.
                foreach (var listener in list.ToArray()) listener.Callback?.Invoke(message);
            }
        }
        catch
        {
            _events.Clear();
            throw;
        }
        finally { _dispatching = false; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        CheckAccess();
        lock (_inbox) { _disposed = true; _inbox.Clear(); }
        foreach (var list in _handlers.Values)
            foreach (var entry in list.ToArray()) entry.Dispose();
        _handlers.Clear();
        _events.Clear();
        _vehicles.Clear();
        _services.Clear();
    }
}

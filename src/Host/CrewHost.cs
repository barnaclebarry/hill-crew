using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HillCrew.V1;

namespace HillCrew.Host;

/// <summary>Instantiates only known modules from this assembly. Each local peer has its own host.</summary>
public sealed class CrewHost : IDisposable
{
    private static readonly string[] Names =
    {
        "HillCrew.Net.NetworkModule", "HillCrew.Foot.WalkerModule", "HillCrew.Winch.WinchModule",
        "HillCrew.Seats.SeatModule", "HillCrew.Hooks.HookModule", "HillCrew.VehicleActions.VehicleActionsModule"
    };
    internal static int ModuleCount => Names.Length;

    public static IReadOnlyList<Type> Discover()
    {
        var assembly = typeof(CrewHost).Assembly;
        return Names.Select(n => assembly.GetType(n, false, false)).Where(t => t != null).ToArray();
    }

    private readonly List<IModule> _modules = new();
    private bool _started;
    private bool _disposed;
    public CrewBus Bus { get; }
    public IReadOnlyList<IModule> Modules => _modules;
    public bool Complete => _started && !_disposed && _modules.Count == Names.Length &&
        _modules.Select(m => m.GetType().FullName).OrderBy(x => x).SequenceEqual(Names.OrderBy(x => x));

    public CrewHost(Frame initial, Action<string, string> logger = null) => Bus = new CrewBus(initial, logger);

    public void Start(IEnumerable<IModule> modules = null)
    {
        if (_started || _disposed) throw new InvalidOperationException("Already started or disposed.");
        _started = true;
        var registered = new HashSet<Type>();
        try
        {
            foreach (IModule module in modules ?? Discover().Select(t => (IModule)Activator.CreateInstance(t)))
            {
                if (module == null || !registered.Add(module.GetType()))
                    throw new ArgumentException("Expected one instance per module type.", nameof(modules));
                _modules.Add(module);
                module.Bind(Bus);
            }
        }
        catch { Dispose(); throw; }
    }

    public T Module<T>() where T : class => _modules.OfType<T>().SingleOrDefault();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        for (int i = _modules.Count - 1; i >= 0; --i)
        {
            try { _modules[i].Dispose(); }
            catch (Exception error) { Bus.Report("Shutdown", error.Message); }
        }
        _modules.Clear();
        Bus.Dispose();
    }
}

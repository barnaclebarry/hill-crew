// Local development transport based on the OTH-LAN Fusion integration by
// OTH-LAN contributors (MIT, see ../OTH-LAN-LICENSE.txt).
// This mod runs inside the two private game copies. Both complete normal Steam
// startup. Only private, app-local Fusion slots are assigned here. No Steam
// identity, authentication result or game-issued connection token is changed.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Il2CppFusion;
using Il2CppFusion.Sockets;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MelonLoader.NativeUtils;

namespace HillCrew.Local;

internal sealed class FieldLink
{
    private const int ServerIndex = 1, ClientIndex = 2, Capacity = 3;
    private readonly ushort port;
    private readonly bool host;
    private readonly Action<string> log;
    private readonly byte[] guestId;
    private readonly List<object> keep = new();
    private IntPtr runner, starting;
    private bool choosingSocket, socketInstalled, used;
    private Il2CppStructArray<byte> gameToken;
    private NetSocketNative socket;
    public bool Ready { get; private set; }
    public bool Failed { get; private set; }
    private IntPtr launchClass, initClass;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr StartCall(IntPtr instance, IntPtr options, IntPtr method);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte SocketChoice(IntPtr options, IntPtr method);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void BindCall(IntPtr simulation, IntPtr transport, IntPtr address, IntPtr method);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SlotCall(IntPtr instance, IntPtr method);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void RouteCall(IntPtr instance, int attempt, int total, out byte change, out NetAddress address, IntPtr method);
    private StartCall launchOriginal, initOriginal;
    private SocketChoice localOriginal;
    private BindCall bindOriginal;
    private SlotCall slotOriginal;
    private RouteCall routeOriginal;

    public FieldLink(bool isHost, ushort localPort, Guid trip, Action<string> log)
    {
        if (localPort < 1024 || trip == Guid.Empty) throw new ArgumentException("Invalid local trip.");
        this.log = log;
        host = isHost;
        port = localPort;
        guestId = trip.ToByteArray()[..8];
    }

    // Match the exact generated signatures from this build. No executable scanning
    // or fixed code locations. Use the loader's supported in-process hook API.
    private static IntPtr Entry(Type t, string name)
    {
        var f = t.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            .SingleOrDefault(x => x.Name == "NativeMethodInfoPtr_" + name && x.FieldType == typeof(IntPtr));
        if (f == null || f.GetValue(null) is not IntPtr info || info == IntPtr.Zero)
            throw new MissingMethodException(t.Name, name);
        var entry = Marshal.ReadIntPtr(info);
        if (entry == IntPtr.Zero) throw new InvalidOperationException("Method unavailable: " + name);
        return entry;
    }

    private T Link<T>(IntPtr entry, T action) where T : Delegate
    {
        var hook = new NativeHook<T>(entry, Marshal.GetFunctionPointerForDelegate(action));
        keep.Add(action);
        keep.Add(hook);
        hook.Attach();
        if (!hook.IsHooked || hook.Trampoline == null) throw new InvalidOperationException("Local transport not attached");
        return hook.Trampoline;
    }

    public void Install()
    {
        if (keep.Count != 0 || typeof(NetworkRunner).Assembly.GetName().Version != new Version(2,1,3,0))
            throw new InvalidOperationException("Unexpected Fusion build.");
        launchClass = IL2CPP.GetIl2CppClass("Fusion.Runtime.dll", "Fusion", "StartGameArgs");
        initClass = IL2CPP.GetIl2CppClass("Fusion.Runtime.dll", "Fusion", "NetworkRunnerInitializeArgs");
        if (launchClass == IntPtr.Zero || initClass == IntPtr.Zero ||
            !IL2CPP.il2cpp_class_is_valuetype(launchClass) || !IL2CPP.il2cpp_class_is_valuetype(initClass))
            throw new InvalidOperationException("Missing Fusion argument projections.");
        var t = typeof(NetworkRunner);
        var start = Entry(t, "StartGame_Public_Task_1_StartGameResult_StartGameArgs_0");
        var init = Entry(t, "Initialize_Internal_Task_1_Boolean_NetworkRunnerInitializeArgs_0");
        var local = Entry(typeof(NetworkRunnerInitializeArgs), "get_IsSinglePlayer_Public_get_Boolean_0");
        var bind = Entry(typeof(Simulation), "NetworkInit_Private_Void_INetSocket_NetAddress_0");
        var slot = Entry(t, "Fusion_Simulation_ICallbacks_get_LocalPlayerRef_Private_Virtual_Final_New_get_PlayerRef_0");
        var route = Entry(t, "Fusion_Simulation_ICallbacks_OnInternalConnectionAttempt_Private_Virtual_Final_New_Void_Int32_Int32_byref_Boolean_byref_NetAddress_0");
        if (new[] { start, init, local, bind, slot, route }.Distinct().Count() != 6)
            throw new InvalidOperationException("Ambiguous local transport entry points.");
        slotOriginal = Link<SlotCall>(slot, Slot);
        routeOriginal = Link<RouteCall>(route, Route);
        bindOriginal = Link<BindCall>(bind, Bind);
        localOriginal = Link<SocketChoice>(local, UseLocalSocket);
        initOriginal = Link<StartCall>(init, Initialize);
        launchOriginal = Link<StartCall>(start, Launch);
        log("Local Fusion transport prepared.");
    }

    private void Problem(string step, Exception error)
    {
        Failed = true;
        log("Local transport stopped during " + step + " (" + error.GetBaseException().GetType().Name + ").");
    }

    // Fusion passes value types by reference. Box a copy so the generated IL2CPP
    // accessors handle the layout, then lend that copy to the native call.
    private IntPtr Launch(IntPtr instance, IntPtr args, IntPtr method)
    {
        try
        {
            var options = new StartGameArgs(IL2CPP.il2cpp_value_box(launchClass, args));
            var expected = host ? GameMode.Host : GameMode.Client;
            if (used || options.GameMode != expected)
                throw new InvalidOperationException("Unexpected start request.");
            used = true;
            runner = starting = instance;
            gameToken = options.ConnectionToken;
            options.GameMode = GameMode.Single;
            log("Starting local " + expected);
            var result = launchOriginal(instance, IL2CPP.il2cpp_object_unbox(options.Pointer), method);
            GC.KeepAlive(options);
            new NetworkRunner(instance)._GameMode_k__BackingField = expected;
            if (!socketInstalled) throw new InvalidOperationException("Local socket missing.");
            Ready = !Failed;
            return result;
        }
        catch (Exception e) { Problem("session creation", e); return IntPtr.Zero; }
        finally { starting = IntPtr.Zero; }
    }

    private IntPtr Initialize(IntPtr instance, IntPtr args, IntPtr method)
    {
        if (instance == IntPtr.Zero || starting != instance) return initOriginal(instance, args, method);
        try
        {
            var options = new NetworkRunnerInitializeArgs(IL2CPP.il2cpp_value_box(initClass, args));
            var address = NetAddress.LocalhostIPv4(host ? port : (ushort)0);
            var mode = host ? SimulationModes.Host : SimulationModes.Client;
            options.PlayerCount = new Il2CppSystem.Nullable<int>(Capacity);
            options.SimulationMode = new Il2CppSystem.Nullable<SimulationModes>(mode);
            options.Address = new Il2CppSystem.Nullable<NetAddress>(address);
            if (options.Config != null)
            {
                options.Config.Simulation.Topology = Topologies.ClientServer;
                options.Config.Simulation.PlayerCount = Capacity;
            }
            if (!options.Address.HasValue || !options.Address.Value.Equals(address) ||
                options.PlayerCount.Value != Capacity || options.SimulationMode.Value != mode)
                throw new InvalidOperationException("Fusion option mismatch.");
            log("Initializing " + mode + " on loopback.");
            IntPtr result;
            choosingSocket = true;
            try { result = initOriginal(instance, IL2CPP.il2cpp_object_unbox(options.Pointer), method); }
            finally { choosingSocket = false; GC.KeepAlive(options); }
            if (!socketInstalled) throw new InvalidOperationException("Missing native local socket.");
            var game = new NetworkRunner(instance);
            var participant = new Il2CppStructArray<byte>(guestId);
            if (host)
            {
                // Register just this run's guest before the second window starts.
                // Fusion's stock admission path and the game's approval callback still run.
                var sim = game._simulation ?? throw new InvalidOperationException("No host simulation");
                sim.RegisterUniqueIdPlayerMapping(ClientIndex + 1, participant, PlayerRef.FromIndex(ClientIndex));
                log("Reserved the second local input slot.");
            }
            else
            {
                game.Connect(NetAddress.LocalhostIPv4(port), gameToken, participant);
                log("Guest connecting on loopback.");
            }
            return result;
        }
        catch (Exception e) { Problem("initializing " + e.GetBaseException().Message.Split('\n')[0], e); return IntPtr.Zero; }
    }

    private byte UseLocalSocket(IntPtr options, IntPtr method) =>
        choosingSocket ? (byte)1 : localOriginal(options, method);

    private unsafe void Bind(IntPtr sim, IntPtr transport, IntPtr address, IntPtr method)
    {
        if (!choosingSocket || socketInstalled) { bindOriginal(sim, transport, address, method); return; }
        try
        {
            socket = new NetSocketNative(NetSocketFlags.None);
            NetAddress local = NetAddress.LocalhostIPv4(host ? port : (ushort)0);
            bindOriginal(sim, socket.Pointer, (IntPtr)(&local), method);
            socketInstalled = true;
            log("Bound game socket on loopback.");
        }
        catch (Exception e) { Problem("binding game socket", e); }
    }

    private int Slot(IntPtr instance, IntPtr method) => runner != IntPtr.Zero && instance == runner
        ? (host ? ServerIndex : ClientIndex) + 1 : slotOriginal(instance, method);

    private void Route(IntPtr instance, int attempt, int total, out byte change, out NetAddress address, IntPtr method)
    {
        if (runner == IntPtr.Zero || instance != runner)
        {
            routeOriginal(instance, attempt, total, out change, out address, method);
            return;
        }
        // Loopback has just one possible destination. No relay negotiation.
        change = 0;
        address = default;
    }
}

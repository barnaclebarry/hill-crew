using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace HillCrew.Host;

/// <summary>Attach once to the completed local Fusion input, before it is transmitted. The original runs first.</summary>
public sealed class InputCapture
{
    public enum Shape { Outgoing, Return, Output, ConditionalOutput, Stored, ConditionalStored }
    private const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    public MethodInfo Target { get; }
    public Type SampleType { get; }
    public Shape Path { get; }
    public Type PacketType { get; private set; }
    private MethodInfo read, write;
    private object previousPlayer, previousStamp;

    private InputCapture(MethodInfo target, Type sampleType, Shape path)
    {
        Target = target;
        SampleType = sampleType;
        Path = path;
    }

    public static InputCapture Outgoing(Type vehicle, Type sample, Type runner, Type packet)
    {
        if (vehicle == null || sample?.IsValueType != true || runner == null || packet?.IsValueType != true) return null;
        var target = vehicle.GetMethod("Fusion_INetworkRunnerCallbacks_OnInput", Instance, null, new[] { runner, packet }, null);
        if (target?.ReturnType != typeof(void) || target.IsAbstract || target.IsGenericMethod) return null;
        MethodInfo Typed(string name, bool byRef)
        {
            var methods = packet.GetMethods(Instance).Where(m => m.Name == name && m.IsGenericMethodDefinition &&
                m.GetGenericArguments().Length == 1 && m.ReturnType == typeof(bool) && m.GetParameters().Length == 1 &&
                m.GetParameters()[0].ParameterType.IsByRef == byRef).ToArray();
            if (methods.Length != 1) return null;
            var closed = methods[0].MakeGenericMethod(sample);
            return closed.GetParameters()[0].ParameterType == (byRef ? sample.MakeByRefType() : sample) ? closed : null;
        }
        var get = Typed("TryGet", true);
        var set = Typed("Set", false);
        if (get == null || set == null) return null;
        return new InputCapture(target, sample, Shape.Outgoing) { PacketType = packet, read = get, write = set };
    }

    public static InputCapture ByReference(Type vehicle, Type sample, string name)
    {
        if (vehicle == null || sample?.IsValueType != true ||
            name is not ("InjectCameraInfo" or "UpdateHandbrakeInput")) return null;
        var method = vehicle.GetMethod(name, Instance, null, new[] { sample.MakeByRefType() }, null);
        return method?.ReturnType == typeof(void) && !method.IsAbstract && !method.IsGenericMethod ?
            new InputCapture(method, sample, Shape.Output) : null;
    }

    // Fusion's NetworkInput is a value-type view of a single outgoing sample. Use its
    // typed operations only, and never retain the view beyond this synchronous callback.
    public bool ApplyOutgoing(object owner, object packet, Func<object, object, bool> filter)
    {
        if (Path != Shape.Outgoing || packet?.GetType() != PacketType || Live.Get(packet, "IsValid") is false) return false;
        var args = new[] { Activator.CreateInstance(SampleType) };
        if (read.Invoke(packet, args) is not true || args[0]?.GetType() != SampleType) return false;
        var sample = RuntimeHelpers.GetObjectValue(args[0]);
        if (!filter(owner, sample)) return false;
        if (!Equals(sample, args[0]))
        {
            write.Invoke(packet, new[] { sample });
            // A populated Fusion packet can report false on replacement even
            // though the updated struct is already in this outgoing tick.
            // Never write twice. Keep this callback only on an exact readback.
            args[0] = Activator.CreateInstance(SampleType);
            if (read.Invoke(packet, args) is not true || !Equals(sample, args[0]))
                throw new InvalidOperationException("Fusion did not retain the local input sample.");
        }
        return true;
    }

    public static InputCapture Resolve(Type player, Type sample)
    {
        if (player == null || sample == null || !sample.IsValueType || sample.IsEnum) return null;
        var methods = player.GetMethods(Instance).Where(m => m.Name == "GetFrameInput" &&
            !m.IsGenericMethod && !m.IsAbstract).ToArray();
        // Several matching overloads can call one another. Refuse to patch both.
        var choices = methods.Where(m => m.ReturnType == sample).ToArray();
        if (choices.Length == 1) return new(choices[0], sample, Shape.Return);
        if (choices.Length > 1) return null;
        methods = methods.Where(m => m.ReturnType == typeof(void) || m.ReturnType == typeof(bool)).ToArray();
        choices = methods.Where(m => m.GetParameters().Length > 0 &&
            m.GetParameters()[0].ParameterType == sample.MakeByRefType()).ToArray();
        if (choices.Length == 1) return new(choices[0], sample, choices[0].ReturnType == typeof(bool) ?
            Shape.ConditionalOutput : Shape.Output);
        var prop = player.GetProperty("CurrentFrameInput", Instance);
        var field = player.GetField("CurrentFrameInput", Instance);
        bool stored = (prop?.PropertyType == sample && prop.CanRead && prop.CanWrite) ||
            (field?.FieldType == sample && !field.IsInitOnly);
        bool stamped = player.GetProperty("FrameInputTick", Instance)?.CanRead == true ||
            player.GetField("FrameInputTick", Instance) != null;
        if (!stored || !stamped || methods.Length != 1 || methods[0].GetParameters().Any(p =>
            p.ParameterType == sample || p.ParameterType.IsByRef)) return null;
        return new(methods[0], sample, methods[0].ReturnType == typeof(bool) ? Shape.ConditionalStored : Shape.Stored);
    }

    public void Reset() { previousPlayer = previousStamp = null; }

    public void ApplyStored(object player, Func<object, object, bool> filter)
    {
        if (Path is not (Shape.Stored or Shape.ConditionalStored)) return;
        object tick = Live.Get(player, "FrameInputTick");
        tick = Live.Get(tick, "Raw") ?? tick;
        if (tick == null || (Live.Same(previousPlayer, player) && Equals(tick, previousStamp))) return;
        var sample = Live.Get(player, "CurrentFrameInput");
        if (sample == null || sample.GetType() != SampleType || !filter(player, sample)) return;
        if (!Live.Set(player, "CurrentFrameInput", sample))
            throw new InvalidOperationException("Local frame input is read-only");
        previousPlayer = player;
        previousStamp = tick;
    }

    private static readonly string[] DriveAxes =
    {
        "Steer", "Steering", "SteerInput", "SteeringInput", "Throttle", "ThrottleInput",
        "Accelerator", "Acceleration", "Gas", "steer", "steering", "throttle", "accelerator"
    };

    // Additional protection for a controller or wheel that bypasses the game's orbit input map.
    // Never replace the whole sample, the brake, camera data or any other button bits.
    public static void SuppressAxes(object sample)
    {
        foreach (string name in DriveAxes)
            if (Live.Get(sample, name) is float axis && axis != 0f) Live.Set(sample, name, 0f);
    }
}

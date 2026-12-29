#nullable enable
using System;
using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HillCrew.Foot;
using HillCrew.Host;
using HillCrew.V1;
using static HillCrew.Foot.Skeleton;

namespace HillCrew.Effects;

// A stock particle source is shared across contacts. Keep a bounded window
// of existing particles and require a recent birth by this wheel. Reading
// the last EmitParams alone would replay a plume after the wheel stopped.
internal sealed class ParticleReadback
{
    private const int Capacity=96;
    private readonly record struct Drop(Vec At,Vec Speed,float Life,float Duration,uint Seed);
    private Array? buffer;
    private Func<object,int,Drop>? read;
    private MethodInfo? copy;
    internal float Age { get; private set; }

    // In the supported IL2CPP projection every GetParticles overload marks a
    // by-value container [Out] and writes a reference through it. Never call
    // those stubs. Unity's generated array-copy entry point accepts only the
    // destination, its capacity, the requested count and the source offset.
    private static Array? Allocate<T>() where T:struct
    {
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>()) return null;
        var items=new T[Capacity];
        return MemoryMarshal.AsBytes(items.AsSpan()).Length==Capacity*132 ? items : null;
    }

    internal static bool Matches(Type particle,MethodInfo? method)
    {
        if (method?.Name!="GetParticlesWithNativeArray" || !method.IsPublic || method.IsStatic ||
            method.ContainsGenericParameters || method.ReturnType!=typeof(int) ||
            !particle.IsValueType || !particle.IsExplicitLayout || Marshal.SizeOf(particle)!=132) return false;
        var args=method.GetParameters();
        string[] names={"particles","particlesLength","size","offset"};
        if (args.Length!=names.Length) return false;
        for (int i=0;i<args.Length;++i)
            if (args[i].IsOut || args[i].Name!=names[i] || args[i].ParameterType!=(i==0 ? typeof(IntPtr) : typeof(int)))
                return false;
        bool Field(string name,int offset,Type type) =>
            particle.GetField(name,BindingFlags.Instance|BindingFlags.Public)?.FieldType==type &&
            Marshal.OffsetOf(particle,name).ToInt64()==offset;
        var vec=Live.TypeOf("UnityEngine.Vector3");
        return vec!=null && Marshal.SizeOf(vec)==12 && Field("m_Position",0,vec) && Field("m_Velocity",12,vec) &&
            Field("m_RandomSeed",100,typeof(uint)) && Field("m_Lifetime",108,typeof(float)) &&
            Field("m_StartLifetime",112,typeof(float));
    }

    private void Bind(Type system)
    {
        var type=system.GetNestedType("Particle");
        var method=system.GetMethod("GetParticlesWithNativeArray",BindingFlags.Public|BindingFlags.Instance,null,
            new[]{typeof(IntPtr),typeof(int),typeof(int),typeof(int)},null);
        if (type==null || !Matches(type,method) ||
            typeof(ParticleReadback).GetMethod(nameof(Allocate),BindingFlags.NonPublic|BindingFlags.Static)!
                .MakeGenericMethod(type).Invoke(null,null) is not Array items)
            throw new NotSupportedException("Particle window layout or copy signature");
        var source=Expression.Parameter(typeof(object));
        var index=Expression.Parameter(typeof(int));
        var item=Expression.ArrayIndex(Expression.Convert(source,items.GetType()),index);
        var particle=Expression.Variable(item.Type);
        Expression Field(string name) => Expression.Field(particle,name);
        Expression Vector(string name)
        {
            var v=Field(name);
            return Expression.New(typeof(Vec).GetConstructor(new[]{typeof(float),typeof(float),typeof(float)})!,
                Expression.PropertyOrField(v,"x"),Expression.PropertyOrField(v,"y"),Expression.PropertyOrField(v,"z"));
        }
        var sample=Expression.New(typeof(Drop).GetConstructor(new[]{typeof(Vec),typeof(Vec),typeof(float),
            typeof(float),typeof(uint)})!,Vector("m_Position"),Vector("m_Velocity"),Field("m_Lifetime"),
            Field("m_StartLifetime"),Field("m_RandomSeed"));
        var body=Expression.Block(new[]{particle},Expression.Assign(particle,item),sample);
        read=Expression.Lambda<Func<object,int,Drop>>(body,source,index).Compile();
        buffer=items;
        copy=method;
    }

    private int Fetch(object system,int count)
    {
        if (buffer==null || copy==null || copy.DeclaringType!=system.GetType()) return 0;
        int size=Math.Min(count,Capacity);
        // The destination is our own verified Particle[96]. Pin for just
        // this synchronous call, including when an emitter is destroyed.
        var pin=GCHandle.Alloc(buffer,GCHandleType.Pinned);
        try
        {
            var args=new object[]{pin.AddrOfPinnedObject(),Capacity,size,count-size};
            return copy.Invoke(system,args) is int n && n>0 && n<=size ? n : 0;
        }
        finally { pin.Free(); }
    }

    internal bool Fresh(object system,Vec contact,uint prior,out Vec source,out Vec velocity,out uint seed)
    {
        source=velocity=default;
        seed=0;
        Age=0;
        if (Live.Get(system,"particleCount") is not int count || count<=0) return false;
        var mode=Live.Get(system,"simulationSpace")?.ToString();
        if (mode is not ("World" or "Local")) return false;
        if (buffer==null) Bind(system.GetType());
        int entries=Fetch(system,count);
        if (buffer==null || read==null || entries==0) return false;
        var basis=mode=="Local" ? Live.Get(system,"transform") : null;
        if (mode=="Local" && !Live.Alive(basis)) return false;
        float best=float.PositiveInfinity;
        for (int i=0;i<entries;++i)
        {
            var p=read(buffer,i);
            float age=p.Duration-p.Life;
            if (p.Seed==prior || age is not (>=0 and <=.25f) || !(p.Life>0)) continue;
            var at=p.At;
            var speed=p.Speed;
            if (basis!=null && (!Live.TryPosition(Live.Call(basis,"TransformPoint",Live.Vector(at)),out at) ||
                !Live.TryPosition(Live.Call(basis,"TransformDirection",Live.Vector(speed)),out speed))) continue;
            if (V(speed).LengthSquared() is not (>=.1225f and <=75*75)) continue;
            var birth=V(at)-V(speed)*age;
            float d2=Vector3.DistanceSquared(V(contact),birth);
            if (!(d2<.65f*.65f) || d2+.4f*age>=best) continue;
            // Use the current measured point and velocity. Extrapolation
            // above only assigns a young particle to its likely source.
            best=d2+.4f*age;
            seed=p.Seed;
            Age=age;
            source=at;
            velocity=speed;
        }
        return float.IsFinite(best);
    }

    internal void Reset()
    {
        buffer=null;
        read=null;
        copy=null;
    }
}

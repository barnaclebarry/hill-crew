using System;
using HillCrew.Host;
using HillCrew.V1;

namespace HillCrew.Tests;

internal static partial class Program
{
    private class BaseProjection
    {
        private static string Label { get; set; } = "base";
        private object Read(object v) => "wrong overload";
        private int Read(int v) => v + 1;
        private void Write(out int v) => v = 7;
    }

    private sealed class Projection : BaseProjection
    {
        public float x = 1, y = 2;
        public float z { get; set; } = 3;
        public Projection GetComponent(Type type) => this;
    }

    static partial void MoreTests()
    {
        var instance = new Projection();
        var type = Live.TypeOf(typeof(Projection).FullName);
        Check(type == typeof(Projection) && Live.TypeOf("HillCrew.AbsentType") == null, "runtime lookup by qualified name");
        Check((string)Live.Get(type, "Label") == "base" && Live.Set(type, "Label", "changed") &&
            (string)Live.Get(type, "Label") == "changed", "inherited static projections");
        Check((int)Live.Call(instance, "Read", 8) == 9 && Live.Call(type, "Missing") == null, "overload selection and optional APIs");
        var args = new object[] { null };
        Check(Live.Invoke(instance, "Write", out var returned, args) && returned == null && (int)args[0] == 7,
            "out parameter and void return");
        Check(Live.TryPosition(instance, out var v) && v == new Vec(1, 2, 3) && !Live.Set(instance, "x", 0) &&
            Live.Set(instance, "z", float.NaN) && !Live.TryPosition(instance, out _), "finite vector read, exact writes");
        Check(!Live.Alive(null) && Live.Alive(instance) && Live.Component(instance, type) == instance, "managed lifetime checks");
        TestRuntime();
    }

    static partial void TestRuntime();
}

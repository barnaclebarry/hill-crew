// Managed substitutes only. The player resolves the actual IL2CPP projections instead.
using System;
using HillCrew.Seats;
using HillCrew.V1;

namespace Il2CppFusion
{
    public struct NetworkButtons
    {
        private uint mask;
        public bool IsSet(int bit) => (mask & (1u << bit)) != 0;
        public void Set(int bit, bool value) => mask = value ? mask | (1u << bit) : mask & ~(1u << bit);
    }
}

namespace Il2Cpp
{
    public struct NetworkInputData
    {
        public enum VehicleButtons { ExtendWinch = 31, ReleaseWinch = 1, AttachAndPullWinch = 7 }
        public float Steering, Throttle, Brake, Clutch;
        public Il2CppFusion.NetworkButtons Buttons;
    }

    public sealed class FusionPlayer
    {
        public object Object { get; init; }
        public object vehicleBase { get; } = new { transform = new UnityEngine.Transform() };
        public object rigidbody { get; } = new { linearVelocity = new UnityEngine.Vector3() };
    }

    public static class OverlandNetworkRunner
    {
        public static object Instance { get; set; }
    }
}

namespace UnityEngine
{
    public sealed class Shader : Object { public static Shader Find(string name) => new(); }
    public partial class Material
    {
        public Material() { }
        public Material(Shader shader) { }
    }
    public sealed class LineRenderer : Renderer
    {
        public bool useWorldSpace;
        public int positionCount;
        public float startWidth, endWidth;
        public Color startColor, endColor;
        public void SetPosition(int index, Vector3 point)
        {
            if (index >= positionCount) throw new IndexOutOfRangeException();
        }
    }
}

internal sealed class Seats : ISeatPort
{
    public object CaptureCamera() => this;
    public ParkingBrake ReadBrake(Truck home) => ParkingBrake.AutoHandbrake;
    public Guid PushOrbitMap() => Guid.NewGuid();
    public void Park(Truck home) { }
    public void FollowTruck(Truck occupied) { }
    public void FollowWalker(CameraTarget target) { }
    public void RestoreCamera(object saved) { }
    public void PopMap(Guid token) { }
    public void RestoreBrake(Truck home, ParkingBrake original) { }
}

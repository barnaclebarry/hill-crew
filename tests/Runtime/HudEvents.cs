namespace UnityEngine;

// The installed IL2CPP projection has both Repaint and repaint at 7. Use only
// the lowercase alias so this fixture stays deterministic on every .NET runtime.
public enum EventType { KeyDown = 4, repaint = 7, Layout = 8 }
public sealed class Event
{
    public static Event current = new();
    public EventType type = EventType.repaint;
}
public static class Screen
{
    public static int width = 960, height = 540;
}

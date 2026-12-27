using System;
using System.Runtime.InteropServices;

namespace HillCrew.Host;

// Shared by the walk-up interaction and the Q picker. We do not open a second
// native selection state just to display points or take the driver's cursor.
internal enum RingStyle { Guide, Ready, Aimed }

internal sealed class WinchRings : IDisposable
{
    private const int Size = 64;
    private readonly object[] surfaces = new object[3];
    private readonly Type texture = Live.TypeOf("UnityEngine.Texture2D");
    private readonly Type gui = Live.TypeOf("UnityEngine.GUI");
    private readonly Type colour = Live.TypeOf("UnityEngine.Color");
    private bool failed;

    // Generate the three reusable transparent circles once. Dark edges keep
    // the light ring legible on the sky, snow, dark trees and painted metal.
    internal static byte[] Raster(RingStyle style)
    {
        var pixels = new byte[Size * Size * 4];
        bool focus = style == RingStyle.Aimed;
        bool guide = style == RingStyle.Guide;
        for (int y = 0, i = 0; y < Size; ++y)
        for (int x = 0; x < Size; ++x, i += 4)
        {
            float dx = x + .5f - Size/2, dy = y + .5f - Size/2;
            float radius = MathF.Sqrt(dx*dx + dy*dy);
            // The two small breaks distinguish a distant destination from an
            // immediately usable one, even without any colour information.
            if (guide && MathF.Abs(dx) < 3 && radius > 16) continue;
            float band = MathF.Abs(radius - 23);
            float edge = Math.Clamp(30 - radius, 0, 1);
            float line = Math.Clamp((focus ? 4.2f : guide ? 2.7f : 3.5f) - band, 0, 1);
            float dot = focus ? Math.Clamp(7 - radius, 0, 1) : 0;
            float lit = MathF.Max(line, dot);
            float dark = Math.Clamp(7.5f - band, 0, 1);
            if (focus) dark = MathF.Max(dark, Math.Clamp(10 - radius, 0, 1));
            pixels[i]   = (byte)(23 + (255-23)*lit);
            pixels[i+1] = (byte)(28 + ((focus ? 200 : 250)-28)*lit);
            pixels[i+2] = (byte)(32 + ((focus ? 75 : 234)-32)*lit);
            pixels[i+3] = (byte)(edge * MathF.Max(255*lit, 193*dark));
        }
        return pixels;
    }

    private object Create(RingStyle style)
    {
        var format = Live.TypeOf("UnityEngine.TextureFormat");
        if (format == null) return null;
        var rgba = Enum.Parse(format, "RGBA32");
        var icon = Activator.CreateInstance(texture, Size, Size, rgba, false);
        var bytes = Raster(style);
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            // LoadRawTextureData copies the buffer synchronously. No native
            // pointer is retained, transmitted, or used after the call.
            if (!Live.Invoke(icon, "LoadRawTextureData", out _, handle.AddrOfPinnedObject(), bytes.Length) ||
                !Live.Invoke(icon, "Apply", out _, false, true))
                throw new MissingMethodException("Missing texture upload");
            return icon;
        }
        catch
        {
            Free(icon);
            throw;
        }
        finally { handle.Free(); }
    }

    internal bool Draw(object rectangle, RingStyle style, float opacity)
    {
        if (failed || texture == null || gui == null) return false;
        object restore = null;
        try
        {
            ref var image = ref surfaces[(int)style];
            if (!Live.Alive(image)) image = Create(style);
            if (image == null) { failed = true; return false; }
            if (opacity < .995f && colour != null && Live.Get(gui,"color") is object current)
            {
                restore = current;
                Live.Set(gui, "color", Activator.CreateInstance(colour, 1f, 1f, 1f, Math.Clamp(opacity, 0, 1)));
            }
            if (Live.Invoke(gui, "DrawTexture", out _, rectangle, image)) return true;
        }
        catch (Exception) { /* Keep labels and controls on stripped Unity builds. */ }
        finally { if (restore != null) Live.Set(gui, "color", restore); }
        failed = true;
        return false;
    }

    private static void Free(object obj)
    {
        try { if (Live.Alive(obj)) Live.Call(Live.TypeOf("UnityEngine.Object"), "Destroy", obj); }
        catch (Exception) { /* Unity teardown. */ }
    }

    public void Dispose()
    {
        for (int i = 0; i < surfaces.Length; ++i)
        {
            Free(surfaces[i]);
            surfaces[i] = null;
        }
    }
}

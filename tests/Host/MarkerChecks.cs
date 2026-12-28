using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using HillCrew.Host;
using UnityEngine;

namespace UnityEngine
{
    internal enum TextureFormat { RGBA32 }
    internal sealed class Texture2D
    {
        public byte[] Pixels;
        public bool Applied;
        public Texture2D(int w, int h, TextureFormat format, bool mip)
        {
            if (w != 64 || h != 64 || mip || format != TextureFormat.RGBA32) throw new ArgumentException();
        }
        public void LoadRawTextureData(IntPtr pixels, int length)
        {
            if (length != 64*64*4) throw new ArgumentException();
            Pixels = new byte[length];
            Marshal.Copy(pixels, Pixels, 0, length);
        }
        public void Apply(bool mip, bool discard) => Applied = !mip && discard && Pixels != null;
    }
    internal static partial class GUI
    {
        public static Color color = new(1,1,1,1);
        public static readonly List<(Texture2D Image, Color Tint)> Images = new();
        public static void DrawTexture(Rect _, Texture2D image) => Images.Add((image,color));
    }
}

namespace HillCrew.Tests
{
    internal static partial class Program
    {
        private static void MarkerChecks()
        {
            var type = Live.TypeOf("HillCrew.Host.WinchRings");
            var style = Live.TypeOf("HillCrew.Host.RingStyle");
            using var drawer = (IDisposable)Activator.CreateInstance(type,true);
            GUI.Images.Clear();
            Texture2D Draw(string name, float alpha)
            {
                int next = GUI.Images.Count;
                var before = GUI.color;
                Check(Live.Call(drawer,"Draw",new Rect(2,3,22.1f,22.1f),Enum.Parse(style,name),alpha) is true &&
                    GUI.Images.Count == next+1 && GUI.Images[next].Image.Applied &&
                    GUI.Images[next].Tint.a == alpha && GUI.color == before,
                    $"stock-scale {name} ring uploads valid RGBA and restores GUI state");
                return GUI.Images[next].Image;
            }
            var guide = Draw("Guide",.85f);
            var ready = Draw("Ready",1);
            var aimed = Draw("Aimed",1);
            int A(int x, int y) => 4*(y*64+x)+3;
            Check(guide.Pixels[A(32,9)]==0 && guide.Pixels[A(9,32)]==255 &&
                ready.Pixels[A(32,9)]==255 && ready.Pixels[A(32,32)]==0 &&
                aimed.Pixels[A(32,32)]==255 && aimed.Pixels[A(0,0)]==0,
                "distant gaps, graspable ring and selected dot read independently of hue");
            Check(Draw("Ready",.5f)==ready && Draw("Aimed",1)==aimed, "repeated repaints reuse textures");
            float Opacity(float distance, bool carrying, bool near) =>
                (float)Live.Call(typeof(GameSession),"RingOpacity",distance,carrying,near);
            Check(Opacity(2,false,true)==1 && Opacity(5,false,false)>0 && Opacity(6.3f,false,false)==0 &&
                Opacity(20,true,false)>.5f && Opacity(float.NaN,true,true)==0,
                "empty-hand points fade past the vehicle while cable targets stay discoverable");
        }
    }
}

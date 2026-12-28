using System;
using System.Collections.Generic;
using System.Numerics;
using HillCrew.V1;

namespace HillCrew.Foot;

public sealed partial class HumanRig
{
    internal Wear Coating { get; set; }
    internal bool Presented => started;
}

internal enum Fabric { Coat, Boot, Glove, Face, Eye }

internal sealed partial class TrailMesh
{
    internal static Fabric Region(Garment part,Stitch v,uint dye)
    {
        if (part == Garment.Gloves) return Fabric.Glove;
        if (part == Garment.Body && v.P.Y < .23f && dye != Indigo) return Fabric.Boot;
        if (part != Garment.Head) return Fabric.Coat;
        if (v.W.A is Joint.EyeL or Joint.EyeR or Joint.LidL or Joint.LidR) return Fabric.Eye;
        return dye is SkinTone or Cheek or Blush or Lid or Lip or Bright or Hair or HairLight
            ? Fabric.Face : Fabric.Coat;
    }
}

// A 2x2 tile for each combination of dye and surface. The first coordinate
// selects a broken-up dirt pattern, the second the upper faces where snow
// settles. Bind-space UVs hold the same stains through rig and view changes.
// Skinning, draw count and texture dimensions are unchanged.
internal sealed class WeatherDyes
{
    private readonly Dictionary<(Fabric,int),int> tiles = new();
    private readonly uint[] baseColors;
    private readonly (Fabric Area,int Dye)[] swatches;

    internal WeatherDyes(TrailMesh source)
    {
        baseColors = source.Palette.ToArray();
        int Tile(Fabric area,int dye)
        {
            var key = (area,dye);
            if (!tiles.TryGetValue(key,out int index)) tiles[key] = index = tiles.Count;
            return index;
        }
        Tile(Fabric.Coat,0);
        for (int i = 0; i < source.Skins.Length; ++i)
            foreach (var v in source.Skins[i].Data)
                Tile(Region((Garment)i,v),v.Dye);
        if (tiles.Count > 64) throw new InvalidOperationException("Character wear tiles exceed the 16x16 atlas.");
        swatches = new (Fabric,int)[tiles.Count];
        foreach (var pair in tiles) swatches[pair.Value] = pair.Key;
    }

    internal int Count => swatches.Length;
    private Fabric Region(Garment part, Stitch v) => TrailMesh.Region(part,v,baseColors[v.Dye]);
    internal int Tile(Garment part,Stitch v) => tiles[(Region(part,v),v.Dye)];

    internal Vector2 Uv(Garment part,Stitch v)
    {
        int tile = Tile(part,v);
        var p = v.P;
        float grit = MathF.Sin(93*p.X+147*p.Z-32*p.Y) + MathF.Sin(58*p.Z+71*p.Y+17*p.X);
        float patch = MathF.Cos(181*p.Y-63*p.Z+31*p.X) + .54f*grit;
        float dust = Math.Clamp(.46f*patch,-.5f,.5f);
        float top = Math.Clamp(.73f*v.Normal.Y+.16f*grit-.12f,-.5f,.5f);
        return new(((tile%8)*2+1+dust)/16,((tile/8)*2+1+top)/16);
    }

    internal AreaWear Layer(int tile,Wear wear) => swatches[tile].Area switch
    {
        Fabric.Coat => wear.Coat,
        Fabric.Boot => wear.Boots,
        Fabric.Glove => wear.Hands,
        Fabric.Face => wear.Skin,
        _ => default
    };

    internal uint Color(int tile,int corner,uint jacket,AreaWear layer)
    {
        uint rgb = TrailMesh.Color(baseColors,swatches[tile].Dye,jacket);
        if (layer == default || swatches[tile].Area == Fabric.Eye) return rgb;
        float broken = (corner&1)==0 ? .36f : 1;
        float snow = (corner&2)==0 ? .21f : .96f;
        float skin = swatches[tile].Area == Fabric.Face ? .57f : 1;
        float damp = layer.Wetness/255f;
        float silt = layer.Mud/255f*broken*skin;
        float sand = layer.Sand/255f*broken*skin*(1-.48f*damp);
        float frost = layer.Snow/255f*snow*skin;
        uint Channel(int shift,float mud,float dust,float white)
        {
            float value = (rgb>>shift)&255;
            value += (dust-value)*sand*.83f;
            value += (mud-value)*silt*.88f;
            value *= 1-.31f*skin*damp;
            value += (white-value)*frost;
            return (uint)(value+.5f);
        }
        return Channel(16,95,226,223)<<16 | Channel(8,60,178,237)<<8 | Channel(0,36,107,246);
    }
}

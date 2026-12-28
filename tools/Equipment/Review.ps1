#Requires -Version 7.2
[CmdletBinding()]
param([switch]$Built)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath("$PSScriptRoot/../..")
if (!$Built) { & "$root/Build.ps1" -Suite Runtime | Select-Object -Last 2 }
# Offline turntable of the production meshes. Useful for checking silhouette, winding
# and the panel at source scale. It does not substitute for the actual Unity view.
$asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes("$root/tests/Runtime/bin/Release/net6.0/Runtime.Tests.dll"))
if (!('EquipmentPlate' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections;
using System.Numerics;
using System.Reflection;

public class EquipmentPlate {
    const int W = 1600, H = 900;
    readonly int[] pixels = new int[W*H];
    readonly float[] depth = new float[W*H];
    readonly Assembly source;
    readonly Vector3 sun = Vector3.Normalize(new Vector3(-.6f, .9f, -.68f));

    public EquipmentPlate(Assembly asm) {
        source = asm;
        Array.Fill(depth, float.PositiveInfinity);
        for (int y=0; y<H; ++y) {
            var p = Vector3.Lerp(new Vector3(135,194,203),new Vector3(251,211,149),y/(float)H);
            for(int x=0;x<W;x++) pixels[x+y*W]=Pack((int)p.X,(int)p.Y,(int)p.Z);
        }
    }

    static int Pack(int r,int g,int b) => -16777216 | (r<<16) | (g<<8) | b;
    static float Cross(Vector3 a, Vector3 b) => a.X*b.Y-a.Y*b.X;
    static int Scale(uint value,float light) => (int)Math.Clamp((value&255)*light,0,255);

    void Triangle(Vector3 a, Vector3 b, Vector3 c, uint tint) {
        var n=Vector3.Cross(b-a,c-a);
        float area=n.Z;
        if (area <= .0001f) return;
        n=Vector3.Normalize(new Vector3(-n.X,n.Y,-n.Z));
        float key=MathF.Max(0,Vector3.Dot(n,sun));
        float light=.69f+.39f*key+.13f*n.Y;
        int pixel=Pack(Scale(tint>>16,light),Scale(tint>>8,light+.015f),Scale(tint,light+.02f));
        var lo=Vector3.Max(Vector3.Zero,Vector3.Min(a,Vector3.Min(b,c)));
        var hi=Vector3.Min(new Vector3(W-1,H-1,0),Vector3.Max(a,Vector3.Max(b,c)));
        for(int y=(int)lo.Y;y<=hi.Y;y++) for(int x=(int)lo.X;x<=hi.X;x++){
            var p=new Vector3(x,y,0)-a;
            float u=Cross(p,c-a)/area,v=Cross(b-a,p)/area;
            if (u < -.00001f || v < -.00001f || u+v>1.00001f) continue;
            float z=a.Z+u*(b.Z-a.Z)+v*(c.Z-a.Z);
            int index=y*W+x;
            if(z>=depth[index]) continue;
            depth[index]=z;
            pixels[index]=pixel;
        }
    }

    public void Draw(bool hook, int x,int y, float scale,float yaw,float pitch,float roll,bool open=false) {
        var flags=BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
        var kit=source.GetType("HillCrew.Hands.RecoveryKit");
        var part=source.GetType("HillCrew.Hands.GearPart");
        var hinge=(Vector3)source.GetType("HillCrew.Hands.HandSpace").GetField("Hinge",flags).GetValue(null);
        var turn=Quaternion.CreateFromYawPitchRoll(yaw,pitch,roll);
        foreach(object p in Enum.GetValues(part)) {
            bool gate=p.ToString()=="Gate";
            if((p.ToString()=="Hook" || gate)!=hook) continue;
            var mesh=kit.GetMethod("Create",flags).Invoke(null,new[]{p});
            IList Read(string field)=>(IList)mesh.GetType().GetField(field,flags).GetValue(mesh);
            var points=Read("Vertices"); var tints=Read("Tints"); var tris=Read("Triangles");
            var projected=new Vector3[points.Count];
            for(int i=0;i<points.Count;i++){
                var point=(Vector3)points[i];
                if(gate) {
                    if(open) point=Vector3.Transform(point,Quaternion.CreateFromAxisAngle(Vector3.UnitZ,.93f));
                    point+=hinge;
                }
                var v=Vector3.Transform(point,turn)*scale;
                projected[i]=new Vector3(x+v.X,y-v.Y,v.Z);
            }
            for(int i=0;i<tris.Count;i+=3) {
                int t=(int)tris[i];
                Triangle(projected[t],projected[(int)tris[i+1]],projected[(int)tris[i+2]],
                    p.ToString()=="Pilot"?0xA5DB77u:(uint)tints[t]);
            }
        }
    }

    public int[] Plate() => pixels;
}
'@
}
$renderer = [EquipmentPlate]::new($asm)
$renderer.Draw($false, 250, 490, 5200, 0, 0, 0)
$renderer.Draw($false, 635, 251, 2750, -.6, .23, -.16)
$renderer.Draw($false, 627, 666, 2550, 2.61, -.05, .18)
$renderer.Draw($true, 1400, 94, 2550, -.32, -.28, .04)
$renderer.Draw($true, 1180, 556, 2220, 1.17, .19, -.05, $true)
$bitmap = [Drawing.Bitmap]::new(1600,900)
try {
    $data = $bitmap.LockBits([Drawing.Rectangle]::new(0,0,1600,900),[Drawing.Imaging.ImageLockMode]::WriteOnly,
        [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    try { [Runtime.InteropServices.Marshal]::Copy($renderer.Plate(),0,$data.Scan0,1600*900) }
    finally { $bitmap.UnlockBits($data) }
    $path = "$root/artifacts/EquipmentPlate.png"
    $bitmap.Save($path, [Drawing.Imaging.ImageFormat]::Png)
    $path
}
finally { $bitmap.Dispose() }

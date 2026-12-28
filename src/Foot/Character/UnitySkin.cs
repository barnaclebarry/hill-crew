using System;
using System.Linq.Expressions;
using System.Numerics;
using HillCrew.Host;
using static HillCrew.Foot.UnityFootPort;

namespace HillCrew.Foot;

// Unity's loaded projections use Il2CppStructArray<T> and Il2CppReferenceArray<T>.
// Feed each whole array to its native constructor once. Do not cross the managed
// boundary for every vertex or mutate the mesh on each pose update.
internal sealed class UnitySkin : IDisposable
{
    private readonly Type vector=Unity("Vector3"), uv=Unity("Vector2"), weight=Unity("BoneWeight");
    private readonly Type rotation=Unity("Quaternion"), transform=Unity("Transform");
    private readonly Type skin=Unity("SkinnedMeshRenderer");
    private readonly object[] meshes=new object[4];
    private readonly uint[] palette;
    private readonly object shader;
    private const int Width=16;
    internal readonly Action<object,Link> Place;

    private static Type Unity(string name)=>Live.TypeOf("UnityEngine."+name) ??
        throw new MissingMemberException("UnityEngine."+name);

    internal UnitySkin(uint jacket,bool? rightArm=null)
    {
        shader=FindShader();
        Place=PoseWriter();
        var source=new TrailMesh(jacket);
        palette=source.Palette.ToArray();
        try
        {
            var bind=Bindposes();
            for(int i=0;i<meshes.Length;i++)
            {
                if(rightArm.HasValue && i<(int)Garment.Sleeves) continue;
                var mesh=meshes[i]=Activator.CreateInstance(Unity("Mesh"));
                Live.Set(mesh,"name","HillCrew."+((Garment)i));
                Upload(mesh,rightArm.HasValue?Sleeve(source.Skins[i],rightArm.Value):source.Skins[i],bind);
            }
        }
        catch { Dispose(); throw; }
    }

    // The passenger camera may be out over the bonnet. Project only
    // one sleeve and glove from their original bind pose. Do not
    // enable the seated body, the other hand, or an extra shadow.
    internal static Pattern Sleeve(Pattern source,bool right)
    {
        var arm=new Pattern();
        int[] index=new int[source.Data.Count];
        for(int i=0;i<source.Data.Count;i++)
        {
            var v=source.Data[i];
            if(right?v.P.X<=0:v.P.X>=0) continue;
            index[i]=arm.Data.Count+1;
            arm.Data.Add(v);
        }
        for(int i=0;i<source.Faces.Count;i+=3)
        {
            int a=index[source.Faces[i]], b=index[source.Faces[i+1]], c=index[source.Faces[i+2]];
            if(a==0 || b==0 || c==0) continue;
            arm.Faces.Add(a-1); arm.Faces.Add(b-1); arm.Faces.Add(c-1);
        }
        return arm;
    }

    // The projected vector and quaternion are value types. Bind the public
    // transform method once, avoiding boxing and argument arrays per bone.
    private Action<object,Link> PoseWriter()
    {
        var target=Expression.Parameter(typeof(object));
        var link=Expression.Parameter(typeof(Link));
        var p=Expression.Property(link,nameof(Link.P));
        var q=Expression.Property(link,nameof(Link.Q));
        var xyz=Expression.New(vector.GetConstructor(new[]{typeof(float),typeof(float),typeof(float)}),
            Expression.Field(p,"X"),Expression.Field(p,"Y"),Expression.Field(p,"Z"));
        var xyzw=Expression.New(rotation.GetConstructor(new[]{typeof(float),typeof(float),typeof(float),typeof(float)}),
            Expression.Field(q,"X"),Expression.Field(q,"Y"),Expression.Field(q,"Z"),Expression.Field(q,"W"));
        var set=transform.GetMethod("SetPositionAndRotation",new[]{vector,rotation}) ??
            throw new MissingMethodException("Transform.SetPositionAndRotation");
        var body=Expression.Call(Expression.Convert(target,transform),set,xyz,xyzw);
        return Expression.Lambda<Action<object,Link>>(body,target,link).Compile();
    }

    private Array Bindposes()
    {
        var matrix=Unity("Matrix4x4");
        var bind=Array.CreateInstance(matrix,Skeleton.Count);
        for(int i=0;i<bind.Length;i++)
        {
            var m=Activator.CreateInstance(matrix);
            var v=-Skeleton.Bind[i];
            Require(Live.Set(m,"m00",1f) && Live.Set(m,"m11",1f) && Live.Set(m,"m22",1f) &&
                Live.Set(m,"m33",1f) && Live.Set(m,"m03",v.X) && Live.Set(m,"m13",v.Y) &&
                Live.Set(m,"m23",v.Z),"inverse character bind matrix");
            bind.SetValue(m,i);
        }
        return bind;
    }

    private static void Assign(object target,string member,Array data)
    {
        var type=target.GetType().GetProperty(member)?.PropertyType ??
            throw new MissingMemberException(target.GetType().Name,member);
        var values=type.IsInstanceOfType(data)?data:Activator.CreateInstance(type,new object[]{data});
        Require(Live.Set(target,member,values),member);
    }

    private void Upload(object mesh,Pattern part,Array bind)
    {
        int n=part.Data.Count;
        var positions=Array.CreateInstance(vector,n);
        var normals=Array.CreateInstance(vector,n);
        var maps=Array.CreateInstance(uv,n);
        var weights=Array.CreateInstance(weight,n);
        object Point(Vector3 p)=>Activator.CreateInstance(vector,p.X,p.Y,p.Z);
        for(int i=0;i<n;i++)
        {
            var v=part.Data[i];
            positions.SetValue(Point(v.P),i);
            normals.SetValue(Point(v.Normal),i);
            maps.SetValue(Activator.CreateInstance(uv,(v.Dye%Width+.5f)/Width,(v.Dye/Width+.5f)/Width),i);
            var w=Activator.CreateInstance(weight);
            Require(Live.Set(w,"weight0",1f-v.W.Blend) && Live.Set(w,"weight1",v.W.Blend) &&
                Live.Set(w,"boneIndex0",(int)v.W.A) && Live.Set(w,"boneIndex1",(int)v.W.B),"BoneWeight");
            weights.SetValue(w,i);
        }
        Assign(mesh,"vertices",positions);
        Assign(mesh,"normals",normals);
        Assign(mesh,"uv",maps);
        Assign(mesh,"bindposes",bind);
        Assign(mesh,"boneWeights",weights);
        Assign(mesh,"triangles",part.Faces.ToArray());
        Require(Live.Invoke(mesh,"RecalculateBounds",out _),"Mesh.RecalculateBounds");
    }

    private static object FindShader()
    {
        var shaders=Unity("Shader");
        bool headless=Live.Get(Live.TypeOf("UnityEngine.SystemInfo"),"graphicsDeviceType")?.ToString()=="Null";
        foreach(string name in new[]{"Universal Render Pipeline/Lit","Universal Render Pipeline/Simple Lit",
            "Universal Render Pipeline/Unlit","Unlit/Texture","Sprites/Default"})
        {
            var choice=Live.Call(shaders,"Find",name);
            if(Live.Alive(choice) && (headless || Live.Get(choice,"isSupported") is not false)) return choice;
        }
        throw new MissingMemberException("Supported character texture shader");
    }

    internal void Paint(uint jacket,out object atlas,out object material)
    {
        var color=Unity("Color");
        atlas=Activator.CreateInstance(Unity("Texture2D"),Width,Width,EnumValue("TextureFormat","RGBA32"),false);
        // On the null graphics device the fallback material may not hold
        // a texture reference during scene unload. Model.Dispose owns it.
        var lifetime=EnumValue("HideFlags","DontUnloadUnusedAsset");
        if(lifetime!=null) Live.Set(atlas,"hideFlags",lifetime);
        Require(Live.Set(atlas,"filterMode",EnumValue("FilterMode","Point")),"point-filtered character palette");
        for(int i=0;i<palette.Length;i++)
        {
            uint rgb=TrailMesh.Color(palette,i,jacket);
            var tint=Activator.CreateInstance(color,((rgb>>16)&255)/255f,((rgb>>8)&255)/255f,(rgb&255)/255f,1f);
            Require(Live.Invoke(atlas,"SetPixel",out _,i%Width,i/Width,tint),"character palette");
        }
        Require(Live.Invoke(atlas,"Apply",out _,false,true),"Texture2D.Apply");
        material=Activator.CreateInstance(Unity("Material"),shader);
        Require(Live.Set(material,"mainTexture",atlas),"character material texture");
        if(Live.Call(material,"HasProperty","_BaseMap") is true)
            Live.Call(material,"SetTexture","_BaseMap",atlas);
        if(Live.Call(material,"HasProperty","_Smoothness") is true)
            Live.Call(material,"SetFloat","_Smoothness",.17f);
    }

    internal object Attach(object item,Garment part,object[] bones,object material)
    {
        var type=Live.Call(Live.TypeOf("Il2CppInterop.Runtime.Il2CppType"),"From",skin)??skin;
        var renderer=Live.Project(Live.Call(item,"AddComponent",type),skin);
        Require(Live.Alive(renderer),"SkinnedMeshRenderer");
        var joints=Array.CreateInstance(transform,bones.Length);
        Array.Copy(bones,joints,bones.Length);
        Assign(renderer,"bones",joints);
        Require(Live.Set(renderer,"rootBone",bones[0]) &&
            Live.Set(renderer,"sharedMesh",meshes[(int)part]) &&
            Live.Set(renderer,"sharedMaterial",material) &&
            Live.Set(renderer,"updateWhenOffscreen",true),"character skin");
        // Explicitly honor both weights even on the lowest near-camera preset.
        var quality=EnumValue("SkinQuality","Bone2");
        if(quality!=null) Live.Set(renderer,"quality",quality);
        return renderer;
    }

    public void Dispose()
    {
        foreach(var mesh in meshes) Destroy(mesh);
        Array.Clear(meshes);
    }
}

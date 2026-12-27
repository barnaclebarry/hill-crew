using System;
using System.Collections.Generic;
using HillCrew.Host;
using static HillCrew.Foot.UnityFootPort;

namespace HillCrew.Foot;

// One immutable set of four meshes per scene. Each participant has one skeleton,
// material and tiny palette. No decorative colliders, scripts or physics bodies.
internal sealed class UnityHumanView : IDisposable
{
    private readonly Dictionary<int,Model> models=new();
    private UnitySkin wardrobe;

    private sealed class Model : IDisposable
    {
        public object Root,Material,Atlas;
        public readonly object[] Bones=new object[Skeleton.Count];
        public readonly object[] Skins=new object[4];
        public readonly List<object> UpperBody=new(1);
        public bool EyeView;

        public void Dispose()
        {
            try { Destroy(Root); }
            finally
            {
                Destroy(Material);
                Destroy(Atlas);
            }
        }
    }

    private static object Child(object parent,string name)
    {
        var item=Create(name);
        try
        {
            var tr=Live.Get(item,"transform");
            Require(Live.Invoke(tr,"SetParent",out _,parent,false),"Transform.SetParent");
            Require(Live.Set(item,"layer",0),"character world layer");
            return item;
        }
        catch { Destroy(item); throw; }
    }

    private Model Build(HumanRig rig)
    {
        var model=new Model {Root=Create("HillCrew.Human."+rig.Player)};
        try
        {
            Require(Live.Invoke(model.Root,"SetActive",out _,false),"GameObject.SetActive");
            var parent=Live.Get(model.Root,"transform");
            var lower=Child(parent,"Pelvis");
            var bones=model.Bones;
            bones[0]=Live.Get(lower,"transform");
            for(int i=1;i<bones.Length;i++)
                bones[i]=Live.Get(Child(bones[0],((Joint)i).ToString()),"transform");
            wardrobe??=new UnitySkin(rig.Jacket);
            wardrobe.Paint(rig.Jacket,out model.Atlas,out model.Material);
            model.Skins[(int)Garment.Lower]=wardrobe.Attach(lower,Garment.Lower,bones,model.Material);
            foreach(var part in new[]{Garment.Upper,Garment.Sleeves,Garment.Gloves})
                model.Skins[(int)part]=wardrobe.Attach(Child(parent,part.ToString()),part,bones,model.Material);
            model.UpperBody.Add(model.Skins[(int)Garment.Upper]);
            return model;
        }
        catch
        {
            model.Dispose();
            if(models.Count==0) { wardrobe?.Dispose(); wardrobe=null; }
            throw;
        }
    }

    public void SetEyeView(int player,bool active)
    {
        if(!models.TryGetValue(player,out var model) || model.EyeView==active) return;
        foreach(var part in model.UpperBody)
            Require(Live.Set(part,"enabled",!active),"Renderer.enabled");
        model.EyeView=active;
    }

    public void Draw(HumanRig rig)
    {
        bool created=!models.TryGetValue(rig.Player,out var model) || !Live.Alive(model.Root);
        if(created)
        {
            Remove(rig.Player);
            models.Add(rig.Player,model=Build(rig));
        }
        try
        {
            var pose=rig.Joints;
            for(int i=0;i<pose.Length;i++) wardrobe.Place(model.Bones[i],pose[i]);
            if(created) Require(Live.Invoke(model.Root,"SetActive",out _,true),"GameObject.SetActive");
        }
        catch
        {
            Remove(rig.Player);
            throw;
        }
    }

    public void Remove(int player)
    {
        if(models.Remove(player,out var model)) model.Dispose();
    }

    public void Dispose()
    {
        foreach(var model in models.Values) model.Dispose();
        models.Clear();
        wardrobe?.Dispose();
        wardrobe=null;
    }
}

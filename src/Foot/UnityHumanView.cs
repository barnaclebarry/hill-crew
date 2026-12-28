using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using HillCrew.Host;
using static HillCrew.Foot.UnityFootPort;

namespace HillCrew.Foot;

// One immutable set of four meshes per scene. Each participant has one skeleton,
// material and tiny palette. No decorative colliders, scripts or physics bodies.
internal sealed class UnityHumanView : IDisposable
{
    private readonly Dictionary<int,Model> models=new();
    private UnitySkin wardrobe;
    private Func<object,bool> exists;

    // Retain Unity's destroyed-object semantics, including scene unloads,
    // without allocating reflection arguments on every displayed frame.
    private static Func<object,bool> ExistenceCheck()
    {
        var type=Live.TypeOf("UnityEngine.Object");
        var cast=type?.GetMethod("op_Implicit",new[]{type});
        if(cast?.ReturnType!=typeof(bool)) return Live.Alive;
        var root=Expression.Parameter(typeof(object));
        var check=Expression.Call(cast,Expression.Convert(root,type));
        return Expression.Lambda<Func<object,bool>>(check,root).Compile();
    }

    private sealed class Model : IDisposable
    {
        public object Root,Material,Atlas;
        public readonly object[] Bones=new object[Skeleton.Count];
        public readonly object[] Skins=new object[4];
        public readonly List<object> UpperBody=new(1);
        public bool EyeView,Seated;

        public void Present(bool seated,bool eye,bool created=false)
        {
            // The seat is authoritative. Walking keeps a single world rig
            // even when the picker owns input or the eye camera is looking down.
            eye &= !seated;
            if(!created && seated==Seated && eye==EyeView) return;
            var head=Skins[(int)Garment.Head];
            var mode=EnumValue("Rendering.ShadowCastingMode",eye?"ShadowsOnly":"On");
            bool shadow=mode!=null && Live.Set(head,"shadowCastingMode",mode);
            foreach(var skin in Skins)
            {
                // If shadow-only is unavailable, protect the eye from its
                // own face. The other three sections remain fully visible.
                bool visible=!seated && (skin!=head || !eye || shadow);
                Require(Live.Set(skin,"enabled",visible),"Renderer.enabled");
            }
            Seated=seated;
            EyeView=eye;
        }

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

    internal sealed class LampSleeve : IDisposable
    {
        private readonly UnitySkin sleeve;
        private readonly Model model=new();

        internal LampSleeve(uint jacket,bool right=false)
        {
            sleeve=new UnitySkin(jacket,right);
            try
            {
                model.Root=Create(right?"HillCrew.PassengerBrake":"HillCrew.PassengerLamp");
                Require(Live.Invoke(model.Root,"SetActive",out _,false),"passenger glove visibility");
                var parent=Live.Get(model.Root,"transform");
                for(int j=0;j<model.Bones.Length;j++)
                    model.Bones[j]=Live.Get(Child(parent,((Joint)j).ToString()),"transform");
                sleeve.Paint(jacket,out model.Atlas,out model.Material);
                foreach(var part in new[]{Garment.Gloves,Garment.Sleeves})
                {
                    var skin=sleeve.Attach(Child(parent,part.ToString()),part,model.Bones,model.Material);
                    Require(Live.Set(skin,"shadowCastingMode",EnumValue("Rendering.ShadowCastingMode","Off")),
                        "passenger glove shadow");
                    model.Skins[(int)part]=skin;
                }
            }
            catch { Dispose(); throw; }
        }

        internal bool Visible { get; private set; }
        internal void Draw(HumanRig actor,Link frame)
        {
            var pose=actor.Joints;
            for(int j=0;j<pose.Length;j++)
                sleeve.Place(model.Bones[j],new Link(frame.Point(pose[j].P),frame.Q*pose[j].Q));
            if(!Visible) Require(Live.Invoke(model.Root,"SetActive",out _,true),"passenger glove draw");
            Visible=true;
        }
        internal void Hide()
        {
            if(Visible) Live.Invoke(model.Root,"SetActive",out _,false);
            Visible=false;
        }
        public void Dispose()
        {
            Visible=false;
            model.Dispose();
            sleeve.Dispose();
        }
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
            exists??=ExistenceCheck();
            wardrobe??=new UnitySkin(rig.Jacket);
            wardrobe.Paint(rig.Jacket,out model.Atlas,out model.Material);
            model.Skins[(int)Garment.Body]=wardrobe.Attach(lower,Garment.Body,bones,model.Material);
            foreach(var part in new[]{Garment.Head,Garment.Sleeves,Garment.Gloves})
                model.Skins[(int)part]=wardrobe.Attach(Child(parent,part.ToString()),part,bones,model.Material);
            model.UpperBody.Add(model.Skins[(int)Garment.Head]);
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
        if(models.TryGetValue(player,out var model)) model.Present(model.Seated,active);
    }

    public void Draw(HumanRig rig)
    {
        bool created=!models.TryGetValue(rig.Player,out var model) || !exists(model.Root);
        if(created)
        {
            Remove(rig.Player);
            models.Add(rig.Player,model=Build(rig));
        }
        try
        {
            var pose=rig.Joints;
            for(int i=0;i<pose.Length;i++) wardrobe.Place(model.Bones[i],pose[i]);
            model.Present(rig.Seated,model.EyeView,created);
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

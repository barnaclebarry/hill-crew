using System;
using System.Collections.Generic;
using HillCrew.Host;
using HillCrew.V1;
using static HillCrew.Foot.UnityFootPort;

namespace HillCrew.Foot
{
    // Transforms are cached per participant. All decorative collider components are
    // disabled immediately, before Unity processes the deferred Destroy calls.
    internal sealed class UnityHumanView : IDisposable
    {
        private readonly Type gameObject=Live.TypeOf("UnityEngine.GameObject");
        private readonly Type rotation=Live.TypeOf("UnityEngine.Quaternion");
        private readonly Type color=Live.TypeOf("UnityEngine.Color");
        private readonly Type renderer=Live.TypeOf("UnityEngine.Renderer");
        private readonly Type collider=Live.TypeOf("UnityEngine.Collider");
        private readonly object cube=EnumValue("PrimitiveType","Cube"), sphere=EnumValue("PrimitiveType","Sphere");
        private readonly Dictionary<int,Model> models=new();

        private sealed class Model : IDisposable
        {
            public object Root;
            public object[] Transforms;
            public readonly List<object> UpperBody=new();
            public bool EyeView;
            public readonly Dictionary<uint,object> Swatches=new();
            public void Dispose()
            {
                try { Destroy(Root); }
                finally
                {
                    foreach (object material in Swatches.Values) Destroy(material);
                    Swatches.Clear();
                }
            }
        }

        // Game builds using a scriptable rendering pipeline can leave primitives
        // with an unsupported shader. Only modify our own cloned material.
        private object worldShader;
        private void ChooseShader(object material)
        {
            if (Live.Get(Live.Get(material,"shader"),"isSupported") is not false) return;
            // Unity's Null graphics backend has no supported shaders. Keep the
            // primitive material and the complete physical rig in batch mode.
            var info=Live.TypeOf("UnityEngine.SystemInfo");
            if (Live.Get(info,"graphicsDeviceType")?.ToString()=="Null") return;
            if (!Live.Alive(worldShader))
            {
                var shaders=Live.TypeOf("UnityEngine.Shader");
                foreach (string name in new[] { "Universal Render Pipeline/Lit", "Universal Render Pipeline/Simple Lit",
                             "Universal Render Pipeline/Unlit", "Unlit/Color", "Sprites/Default" })
                {
                    var choice=Live.Call(shaders,"Find",name);
                    if (!Live.Alive(choice) || Live.Get(choice,"isSupported") is not true) continue;
                    worldShader=choice;
                    break;
                }
            }
            Require(Live.Alive(worldShader) && Live.Set(material,"shader",worldShader),"supported character shader");
            if (Live.Call(material,"HasProperty","_Smoothness") is true)
                Live.Call(material,"SetFloat","_Smoothness",.16f);
        }

        private object Tint(Model model,object render,uint rgb)
        {
            if (!model.Swatches.TryGetValue(rgb,out var material))
            {
                // Unity clones the default primitive material on first access.
                material=Live.Get(render,"material");
                Require(material!=null,"Renderer.material");
                model.Swatches.Add(rgb,material);
                ChooseShader(material);
                var tint=Activator.CreateInstance(color,(rgb>>16 & 255)/255f,(rgb>>8 & 255)/255f,(rgb & 255)/255f,1f);
                Require(Live.Set(material,"color",tint),"Material.color");
                if (Live.Call(material,"HasProperty","_BaseColor") is true)
                    Live.Call(material,"SetColor","_BaseColor",tint);
            }
            return material;
        }

        private Model Build(HumanRig rig)
        {
            Require(cube!=null && sphere!=null && rotation!=null && color!=null &&
                renderer!=null && collider!=null,"primitive mesh support");
            var model=new Model {Root=Create("HillCrew.Human."+rig.Player), Transforms=new object[rig.Pieces.Length]};
            object unparented=null;
            try
            {
                Require(Live.Invoke(model.Root,"SetActive",out _,false),"GameObject.SetActive");
                var parent=Live.Get(model.Root,"transform");
                for (int i=0;i<rig.Pieces.Length;i++)
                {
                    Piece p=rig.Pieces[i];
                    var item=unparented=Live.Call(gameObject,"CreatePrimitive",p.Shape==Shape.Round ? sphere : cube);
                    var tr=model.Transforms[i]=Live.Get(item,"transform");
                    Require(Live.Invoke(tr,"SetParent",out _,parent,false),"Transform.SetParent");
                    unparented=null;
                    var hit=Live.Component(item,collider);
                    Require(Live.Set(hit,"enabled",false),"Collider.enabled");
                    Destroy(hit);
                    var render=Live.Component(item,renderer);
                    if (p.ObstructsEye) model.UpperBody.Add(render);
                    // The chase camera can omit Ignore Raycast. These renderers have
                    // no live colliders, so use the regular world layer for their meshes.
                    Require(Live.Set(item,"layer",0) &&
                        Live.Set(tr,"localScale",Live.Vector(new Vec(p.Size.X,p.Size.Y,p.Size.Z))) &&
                        Live.Set(render,"sharedMaterial",Tint(model,render,p.Rgb)),"primitive appearance");
                }
                return model;
            }
            catch
            {
                Destroy(unparented);
                model.Dispose();
                throw;
            }
        }

        public void SetEyeView(int player,bool active)
        {
            if (!models.TryGetValue(player,out var model) || model.EyeView==active) return;
            foreach (var part in model.UpperBody)
                Require(Live.Set(part,"enabled",!active),"Renderer.enabled");
            model.EyeView=active;
        }

        public void Draw(HumanRig rig)
        {
            bool created=!models.TryGetValue(rig.Player,out var model) || !Live.Alive(model.Root);
            if (created)
            {
                Remove(rig.Player);
                models.Add(rig.Player,model=Build(rig));
            }
            try
            {
                var pieces=rig.Pieces;
                for (int i=0;i<pieces.Length;i++)
                {
                    var p=pieces[i];
                    var q=p.Rotation;
                    var turn=Activator.CreateInstance(rotation,q.X,q.Y,q.Z,q.W);
                    var pos=Live.Vector(new Vec(p.Center.X,p.Center.Y,p.Center.Z));
                    Require(Live.Invoke(model.Transforms[i],"SetPositionAndRotation",out _,pos,turn),
                        "Transform.SetPositionAndRotation");
                }
                if (created) Require(Live.Invoke(model.Root,"SetActive",out _,true),"GameObject.SetActive");
            }
            catch
            {
                Remove(rig.Player);
                throw;
            }
        }

        public void Remove(int player)
        {
            if (models.Remove(player,out var model)) model.Dispose();
        }

        public void Dispose()
        {
            foreach (var model in models.Values) model.Dispose();
            models.Clear();
        }
    }
}

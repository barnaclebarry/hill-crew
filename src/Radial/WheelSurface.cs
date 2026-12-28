using System;
using System.Collections.Generic;

namespace HillCrew.Host;

// Borrow only the local, closed radial's existing visual controls. The
// controller stays disabled, so its navigation map and home-car callbacks
// cannot run while a walker is choosing another truck. No assets are copied.
internal sealed class WheelSurface
{
    private readonly object menu;
    private readonly List<Action> restore=new();
    private readonly Dictionary<WheelItem,(object Icon,object Original)> icons=new();
    private readonly object gold;
    private WheelItem selected=WheelItem.Neutral;
    private WheelSurface(object menu)
    {
        this.menu=menu;
        gold=Activator.CreateInstance(Live.TypeOf("UnityEngine.Color"),1f,.84f,.32f,1f);
    }

    private void Borrow(object target,string name,object value)
    {
        var previous=Live.Get(target,name);
        if(previous==null || !Live.Set(target,name,value)) throw new MissingMemberException(name);
        restore.Add(()=>
        {
            if(Live.Alive(target) && Equals(Live.Get(target,name),value)) Live.Set(target,name,previous);
        });
    }

    private bool Present(Dictionary<WheelItem,object> items,Func<WheelItem,bool> available,out string issue)
    {
        issue="canvas";
        // In the installed game the backdrop and the icons are siblings.
        // Every icon inherits the second group's alpha even when its own
        // Image and CanvasRenderer are opaque. Verify both before writing.
        var backdrop=Live.Get(menu,"canvasGroupToActivate");
        var content=Live.Get(menu,"canvasGroupToFade");
        if(!Live.Alive(backdrop) || !Live.Alive(content) || Live.Get(menu,"isOpen") is not false) return false;
        var groups=Live.Same(backdrop,content) ? new[]{backdrop} : new[]{backdrop,content};
        foreach(var panel in groups)
        {
            var root=Live.Get(panel,"gameObject");
            issue="fade";
            if(Live.Get(panel,"alpha") is not 0f || Live.Get(menu,"isActiveAndEnabled") is not false) return false;
            issue="parent";
            if(!Live.Alive(root) || Live.Get(root,"activeSelf") is not true || Live.Get(root,"activeInHierarchy") is not true ||
                Live.Get(panel,"enabled") is not true || Live.Get(panel,"blocksRaycasts") is not true ||
                Live.Get(panel,"interactable") is not true) return false;
        }
        issue="properties";
        foreach(var panel in groups)
        {
            Borrow(panel,"blocksRaycasts",false);
            Borrow(panel,"interactable",false);
            Borrow(panel,"alpha",1f);
        }
        var wedge=Live.Get(menu,"selectorHighlightImage");
        if(Live.Alive(wedge)) Borrow(wedge,"enabled",false);
        var disabled=Live.Get(menu,"tutorialDisabledItemColor") ??
            Activator.CreateInstance(gold.GetType(),.43f,.43f,.43f,.6f);
        foreach(var entry in items)
        {
            issue="icon "+entry.Key;
            var icon=Live.Get(entry.Value,"icon");
            var original=Live.Get(icon,"color");
            if(original==null || !Live.Alive(icon)) return false;
            bool ready=available(entry.Key);
            if(ready && (Live.Get(Live.Get(icon,"gameObject"),"activeInHierarchy") is not true ||
                Live.Get(icon,"enabled") is not true)) return false;
            if(!ready) Borrow(icon,"color",disabled);
            else
            {
                icons.Add(entry.Key,(icon,original));
                restore.Add(()=>
                {
                    if(Live.Alive(icon) && Equals(Live.Get(icon,"color"),gold)) Live.Set(icon,"color",original);
                });
            }
        }
        issue="controller";
        return icons.Count>0 && Live.Get(menu,"isOpen") is false && Live.Get(menu,"isActiveAndEnabled") is false;
    }

    internal static WheelSurface TryShow(object menu,Dictionary<WheelItem,object> items,Func<WheelItem,bool> available,
        out string issue)
    {
        issue="initialization";
        WheelSurface scope=null;
        try
        {
            scope=new WheelSurface(menu);
            if(scope.Present(items,available,out issue))
            {
                issue=null;
                return scope;
            }
        }
        catch(Exception) { /* a missing presentation member uses the local labels */ }
        scope?.Restore();
        return null;
    }

    public void Select(WheelItem item)
    {
        if(selected==item) return;
        if(icons.TryGetValue(selected,out var prior) && Live.Alive(prior.Icon))
            Live.Set(prior.Icon,"color",prior.Original);
        selected=item;
        if(icons.TryGetValue(item,out var next) && Live.Alive(next.Icon))
        {
            Live.Set(next.Icon,"color",gold);
        }
    }

    private void Restore()
    {
        for(int i=restore.Count-1;i>=0;i--)
            try { restore[i](); } catch(Exception) { /* retired scene object */ }
        restore.Clear();
    }

    public void Close() => Restore();
}

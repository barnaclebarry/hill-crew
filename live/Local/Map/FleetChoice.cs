using System;
using System.Collections.Generic;
using System.Globalization;

namespace HillCrew.Local;

// Values from normal game reads. No inventory write, purchase, DLC grant,
// unlock, cosmetic edit or selection from an index inferred from UI order.
public readonly record struct FleetOption(uint Item,bool Bed,int Count,bool Listed,bool Owned,bool InUse,
    bool Spare,bool ForSale,bool Entitled)
{
    public bool Eligible => Item>0 && Count>0 && Listed && Owned && !InUse && Spare && !ForSale && Entitled;
}

public readonly record struct FleetRequest(bool Survey,bool Bed,uint Specific)
{
    public static FleetRequest Parse(string marker)
    {
        if (marker=="survey") return new(true,false,0);
        if (marker=="bed") return new(false,true,0);
        if (marker!=null && marker.StartsWith("owned:",StringComparison.Ordinal) &&
            uint.TryParse(marker[6..],NumberStyles.None,CultureInfo.InvariantCulture,out uint item) && item!=0 &&
            marker=="owned:"+item.ToString(CultureInfo.InvariantCulture)) return new(false,false,item);
        throw new ArgumentException("Use survey, bed or owned:<positive item id>.");
    }

    // A zero result is an unavailable option. A request must never fall
    // through to an arbitrary garage tab, a different model or a purchase.
    public uint Pick(uint current,IReadOnlyList<FleetOption> options)
    {
        if (current==0 || options==null || options.Count is <1 or >128) return 0;
        var seen=new HashSet<uint>();
        uint first=0;
        bool active=false,already=false;
        foreach (var row in options)
        {
            if (row.Item==0 || !seen.Add(row.Item) || row.InUse!=(row.Item==current)) return 0;
            if (row.Item==current)
            {
                active=true;
                already=Survey || (Bed ? row.Bed : Specific==current);
            }
            else if (row.Eligible && (Bed ? row.Bed : Specific==row.Item) && (first==0 || row.Item<first))
                first=row.Item;
        }
        return !active ? 0 : already ? current : first;
    }

    public bool CanSubmit(uint current,uint expected,uint selected,IReadOnlyList<FleetOption> options,
        bool garage,bool vehicles,bool active,bool ownedSpare,bool forSale,bool inUse)
    {
        return !Survey && expected!=0 && expected!=current && expected==selected &&
            expected==Pick(current,options) && garage && vehicles && active && ownedSpare && !forSale && !inUse;
    }
}

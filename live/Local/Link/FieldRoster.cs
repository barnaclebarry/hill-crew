using System;
using System.IO;

namespace HillCrew.Local;

// Only the supervised development lab can add a third or fourth local slot.
// IDs belong to this trip's Fusion simulation. They contain no account data.
internal sealed class FieldRoster
{
    private static readonly string[] Names={"Host","Guest","Third","Fourth"};
    private readonly Guid trip;
    public int Count { get; }
    public int Position { get; }
    public int Capacity => Count == 2 ? 3 : 4;
    public int LocalIndex => Index(Position);
    public bool Host => Position == 0;
    public int Index(int position)
    {
        if (position<0 || position>=Count) throw new ArgumentOutOfRangeException(nameof(position));
        return Capacity-1-position;
    }

    public FieldRoster(Guid trip,string name,string size,bool controlled)
    {
        if (trip==Guid.Empty) throw new InvalidDataException("Missing field trip.");
        this.trip=trip;
        Count=size switch
        {
            null => 2, "3" when controlled => 3, "4" when controlled => 4,
            _ => throw new InvalidDataException("Invalid supervised roster.")
        };
        Position=Array.IndexOf(Names,name);
        _=Index(Position);
    }

    public byte[] Participant(int position)
    {
        if (position==0) throw new ArgumentOutOfRangeException(nameof(position));
        _=Index(position);
        var id=trip.ToByteArray()[..8];
        id[7]^=(byte)(position-1);
        return id;
    }
}

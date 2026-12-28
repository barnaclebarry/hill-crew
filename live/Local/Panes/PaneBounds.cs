using System;

namespace HillCrew.Local;

internal readonly record struct PaneBounds(int X, int Y, int Width, int Height)
{
    public PaneBounds Tile(int count, int slot, bool host, int frameWidth, int frameHeight)
    {
        if (count==2) return Fit(host,frameWidth,frameHeight);
        if (count is <3 or >4 || slot<0 || slot>=count || host!=(slot==0)) return default;
        int rowHeight=Height/2;
        var row=new PaneBounds(X,Y+(slot/2)*rowHeight,Width,rowHeight);
        return row.Fit(slot%2==0,frameWidth,frameHeight);
    }

    // Keep each decorated window inside its own half of the primary monitor's work area.
    public PaneBounds Fit(bool host, int frameWidth, int frameHeight)
    {
        const int gap = 4;
        if (Width is < 640 or > 65536 || Height is < 240 or > 65536 ||
            frameWidth < 0 || frameHeight < 0 || frameWidth >= Width / 2 || frameHeight >= Height) return default;
        int half = Width / 2;
        int unit = Math.Min((half - frameWidth - 2 * gap) / 16, (Height - frameHeight - 2 * gap) / 9);
        if (unit < 16) return default;
        int w = 16 * unit + frameWidth, h = 9 * unit + frameHeight;
        return new PaneBounds(X + (host ? 0 : Width - half) + (half - w) / 2, Y + (Height - h) / 2, w, h);
    }
}

using System;

namespace HillCrew.Local;

// Time Unity Update calls on a single game process. Only commit intervals
// bracketed by two connected snapshots. Loading, pauses and quit stay out.
// The bucket counts measure total frame time on the test PC, including the
// recorder. They cannot isolate a GPU cost or predict another machine's FPS.
public sealed class SessionCost
{
    private const int Limit = 1000;
    private readonly int[] times = new int[Limit+1];
    private readonly int[] pending = new int[Limit+1];
    private int first = Limit, last, players, count;
    private long at, peak, duration, previous, start, high;
    private long sent, bytes, batches, beginSent, beginBytes, beginBatches;
    private bool open;

    public void Frame(long microseconds)
    {
        if (open && microseconds > previous)
        {
            long delta = microseconds-previous;
            int bin = (int)Math.Min(Limit,(delta+999)/1000);
            first = Math.Min(first,bin);
            last = Math.Max(last,bin);
            pending[bin]++;
            high = Math.Max(high,delta);
        }
        else if (open)
        {
            open = false;
            Clear();
        }
        at = previous = microseconds;
    }

    private void Clear()
    {
        if (last >= first) Array.Clear(pending,first,last-first+1);
        first = Limit;
        last = 0;
        high = 0;
    }

    public void Sample(bool linked, int roster, long messages, long payloadBytes, long grouped)
    {
        bool valid = linked && roster is >=2 and <=4 && (players==0 || players==roster) &&
            messages>=0 && grouped>=0 && grouped<=messages && payloadBytes>=messages;
        if (open && valid && last>0 && messages>=beginSent && payloadBytes>=beginBytes &&
            grouped>=beginBatches && grouped-beginBatches<=messages-beginSent &&
            payloadBytes-beginBytes>=messages-beginSent)
        {
            for (int n=first; n<=last; n++)
            {
                times[n]+=pending[n];
                count+=pending[n];
            }
            duration+=at-start;
            peak=Math.Max(peak,high);
            sent+=messages-beginSent;
            bytes+=payloadBytes-beginBytes;
            batches+=grouped-beginBatches;
        }
        Clear();
        open=valid;
        if (!valid) return;
        players=roster;
        start=at;
        beginSent=messages;
        beginBytes=payloadBytes;
        beginBatches=grouped;
    }

    private int Upper(int percentile)
    {
        int below=0;
        for (int bin=1;bin<Limit;bin++)
        {
            below+=times[bin];
            if (below*100L>=count*(long)percentile) return bin;
        }
        // The overflow bucket has no upper bound.
        return -1;
    }

    public string Summary(string run="", string role="")
    {
        if (count==0 || duration<=0) return null;
        // Fixed numeric fields only. Never collect a payload, peer ID or game path.
        return System.Text.Json.JsonSerializer.Serialize(new {
            run, role, players, frames=count, durationUs=duration, p50CeilMs=Upper(50),
            p95CeilMs=Upper(95), maxUs=peak, sent, payloadBytes=bytes, grouped=batches
        });
    }
}

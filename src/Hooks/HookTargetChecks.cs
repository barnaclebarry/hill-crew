#nullable enable
using HillCrew.V1;

namespace HillCrew.Hooks;

public sealed partial class HookModule
{
    // A network decision identifies the sender. Recheck the actual free hook and
    // walker's hand in the truck owner's session immediately before stock selection.
    internal bool TryClipHand(Request request, out Hand hand)
    {
        hand = default;
        var intent = request.Intent;
        return request.Epoch == bus.Current.Epoch && request.Sequence != 0 &&
            intent.Kind == ActionKind.Clip && Live(intent.Truck) &&
            trucks[intent.Truck.NetworkId].Driver == bus.Current.Me &&
            (request.Sender != bus.Current.Me || awaiting == intent) &&
            carriers.TryGetValue(request.Sender, out var carry) &&
            carry.Truck == intent.Truck && carry.Socket == intent.Target.Socket &&
            (!sequence.TryGetValue(request.Sender, out var previous) ||
                unchecked((int)(request.Sequence - previous)) >= 0) &&
            HandNow(request.Sender, out hand);
    }
}

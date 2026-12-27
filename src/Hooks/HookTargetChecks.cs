#nullable enable
using HillCrew.V1;

namespace HillCrew.Hooks;

public sealed partial class HookModule
{
    // A network decision identifies the sender. Recheck the actual free hook and
    // walker's hand in the truck owner's session immediately before stock selection.
    private bool TryOperator(Request request, out Hand hand)
    {
        hand = default;
        var intent = request.Intent;
        return request.Epoch == bus.Current.Epoch && request.Sequence != 0 &&
            intent.Kind == ActionKind.Clip && intent.Seat == 0 && intent.Cable == 0 &&
            intent.Target.Socket is > 0 and <= 128 && Live(intent.Truck) &&
            trucks[intent.Truck.NetworkId].Driver == bus.Current.Me &&
            (request.Sender != bus.Current.Me || awaiting == intent) &&
            (!sequence.TryGetValue(request.Sender, out var previous) ||
                unchecked((int)(request.Sequence - previous)) >= 0) &&
            HandNow(request.Sender, out hand) && AvailableTo(hand, intent.Truck, intent.Target.Socket);
    }

    internal bool TryClipHand(Request request, out Hand hand)
    {
        hand = default;
        return request.Intent.Ref == 0 && carriers.ContainsKey(request.Sender) && TryOperator(request, out hand);
    }

    internal bool CanSelectPoint(Request request) =>
        request.Intent.Ref == ManualSelection && TryOperator(request, out _);
}

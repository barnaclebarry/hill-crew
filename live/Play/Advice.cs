#nullable enable
using System;
using System.Linq;
using System.Windows;

namespace HillCrew.Play;

public partial class PlayerWindow
{
    private void Advice(Panel now, Panel peer, Person person)
    {
        var trucks = now.View.Trucks;
        var neighbor = now.View.People[other - 1];
        string label = "";
        if (now.Prompt != "")
        {
            Headline.Text = $"Player {other} wants to " + (now.Prompt switch
            {
                "Board" => "ride with you", "Clip" => "attach your winch", "RequestControl" => "operate your winch",
                _ => "use your truck"
            });
            Hint.Text = "Press Y to approve or N to decline before the request expires.";
            ShowActions(Button.Y, Button.N);
            label = "Driver approval needed";
        }
        else if (peer.Prompt != "")
        {
            Headline.Text = $"Waiting for Player {other}";
            Hint.Text = $"Press Tab to switch to Player {other}, then Y to approve or N to decline.";
            label = "Request sent";
            ShowActions(Button.Home);
        }
        else if (Array.FindIndex(trucks, t => t.Carrier == player) is int own && own >= 0)
        {
            Headline.Text = now.Clip ? "Anchor in reach" : $"Carrying Truck {own + 1}’s hook";
            Hint.Text = now.Clip ? "Press C to attach the cable. Switch players if the owner needs to approve."
                : "Walk up to a marked tree or an orange ground anchor. Press C when you reach it.";
            ShowActions(Button.C, Button.B, Button.Home);
            label = now.Clip ? "Ready to clip" : "Hook in hand";
        }
        else
        {
            int index = Array.IndexOf(now.Operators, player);
            if (index >= 0 && trucks[index].Anchor == 0) index = -1;
            if (index < 0 && trucks[player - 1].Anchor != 0) index = player - 1;
            if (index < 0 && trucks[other - 1].Anchor != 0) index = other - 1;
            if (index >= 0)
            {
                int owner = index + 1;
                var truck = trucks[index];
                string line = now.View.Targets[truck.Anchor - 1].Portable ? "Ground anchor" : "Tree";
                label = now.Motors[index] switch { 1 => "Reeling in", 2 => "Paying out", _ => "Holding" };
                label += $"    /    {truck.Length:0.0} m";
                Headline.Text = $"{line} attached to Truck {owner}";
                if (now.Operators[index] == player)
                {
                    Hint.Text = "Hold [ or ] to move the winch. Release to hold. Cable length is simulated.";
                    ShowActions(Button.In, Button.Out, Button.Stop, Button.X, Button.V);
                }
                else if (now.Operators[index] == other)
                {
                    Hint.Text = $"Player {other} controls the winch. Switch with Tab to try reeling in or paying out.";
                    if (owner == player) ShowActions(Button.V, Button.E); else ShowActions(Button.Home);
                }
                else
                {
                    Hint.Text = "Press R to ask for winch control. The truck owner can approve a remote operator with Y.";
                    if (person.Mode == 1) ShowActions(Button.R, Button.J, Button.Home);
                    else ShowActions(Button.R, Button.E);
                }
            }
            else if (person.Mode == 1)
            {
                Headline.Text = now.Pickup > 0 ? $"Truck {now.Pickup}’s hook is within reach" : "Explore on foot";
                Hint.Text = now.Pickup > 0
                    ? "Press J to board at the nearest door, or G to carry the hook to a marked tree."
                    : "Use WASD to walk and Shift to jog. Approach a truck door to board or a red socket to take a hook.";
                if (now.Pickup > 0) ShowActions(Button.J, Button.G, Button.Home);
                else ShowActions(Button.J, Button.Home);
            }
            else if (person.Mode == 2)
            {
                Headline.Text = $"Riding in Truck {person.Truck}";
                Hint.Text = $"Press Tab to drive as Player {other}. Come to a stop before getting out.";
                ShowActions(Button.E, Button.Home);
            }
            else if (neighbor.Mode == 2 && neighbor.Truck == player)
            {
                Headline.Text = $"Player {other} is riding with you";
                Hint.Text = "Drive with W and S. Hold A or D while moving to steer. Release to stop.";
                ShowActions(Button.E);
            }
            else
            {
                Headline.Text = $"Drive Truck {player}";
                Hint.Text = player == 2
                    ? "Start here. Press E to get out and J to request a ride, or G to grab Truck 1’s hook."
                    : "Drive with WASD. To test a passenger request, switch to Player 2 and press E, then J.";
                if (now.View.Trucks.Any(t => t.Speed != 0 || t.Z != 0) || neighbor.Mode == 1)
                    Hint.Text = "W and S drive forward and back. Steer with A or D while moving. Release to stop.";
                if (trucks[player - 1].Carrier == other)
                    Hint.Text = $"Player {other} is carrying your hook. Use Tab to switch windows and walk to a marked anchor.";
                ShowActions(Button.E);
            }
            if (label == "" && now.Hints.Length > 1)
            {
                string notice = now.Hints[^1];
                if (!notice.Contains("Ctrl+") && !notice.Contains("WASD") && !notice.Contains("input samples") &&
                    !notice.Contains("Request sent") && notice.Length <= 96) label = notice;
            }
        }
        Message.Text = label;
        MessageBox.Visibility = label == "" ? Visibility.Collapsed : Visibility.Visible;
    }
}

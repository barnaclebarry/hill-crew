using System;
using HillCrew.V1;
using HillCrew.Winch;

namespace HillCrew.Tests.Winch;

internal static partial class Program
{
    static readonly Truck T1 = new(101, 1), T2 = new(102, 1);
    static readonly Control grant = new(T1, 7, 11, 2);
    static readonly WinchButtons pull = new(true, false, false), pay = new(false, true, false), release = new(false, false, true);
    static int assertions;
    static void Check(bool ok, string message)
    {
        assertions++;
        if (!ok) throw new Exception(message);
    }

    static DriveWinch Drive(Direction direction, long deadline = 1400) =>
        new(T1, grant.Cable, grant.Grant, direction, deadline);

    static WinchMotor Pulling()
    {
        var motor = new WinchMotor(T1);
        motor.Observe(7);
        Check(motor.Assign(grant) && motor.Apply(Drive(Direction.In), 1000), "apply first host pulse");
        return motor;
    }

    // Stand-in for the narrow projection into the native keyboard, controller and wheel input paths.
    readonly record struct FrameInput(float Steering, float Throttle, float Brake, int Gear, int Lights, WinchButtons Buttons);

    static void MotorTests()
    {
        var motor = new WinchMotor(T1);
        Check(!motor.Assign(grant), "no cable");
        motor.Observe(7);
        Check(!motor.Apply(Drive(Direction.In), 1000), "no grant");
        Check(motor.MergeInput(pull, 7, 1000) == pull, "stock driver behavior without delegation");
        Check(!motor.Assign(grant with { Truck = T2 }), "wrong truck");
        Check(!motor.Assign(grant with { Truck = new Truck(101, 2) }), "wrong generation");
        Check(!motor.Assign(grant with { Cable = 8 }), "wrong cable");
        Check(!motor.Assign(grant with { Operator = 0 }), "invalid operator");
        Check(motor.Assign(grant), "identify current operation");
        Check(!motor.Apply(Drive(Direction.In) with { Grant = 8 }, 1000), "wrong grant");
        Check(!motor.Apply(Drive(Direction.In) with { Truck = T2 }, 1000), "wrong truck command");
        Check(!motor.Apply(Drive(Direction.In) with { Cable = 8 }, 1000), "wrong cable command");
        Check(!motor.Apply(Drive((Direction)99), 1000), "malformed direction");
        Check(!motor.Apply(Drive(Direction.In, 1000), 1000), "expired before receipt");
        Check(motor.Apply(Drive(Direction.In), 1000), "pull");
        Check(motor.Assign(grant), "idempotent grant");
        var driver = new FrameInput(-0.73f, 0.9f, 0.2f, 2, 23, default);
        var sample = driver with { Buttons = motor.MergeInput(driver.Buttons,7,1399) };
        Check(sample == driver with { Buttons = pull }, "steering, throttle, brakes, gear, aux buttons preserved");
        Check(motor.MergeInput(default,7,1399) == pull, "same tick deterministic");
        Check(motor.MergeInput(default,7,1400) == default, "neutral on first expired tick");
        Check(motor.Cable == 7 && motor.Assignment.Grant == 0, "timeout does not detach");
        Check(!motor.Apply(Drive(Direction.Out,2000),1600) && !motor.Assign(grant), "dead grant stays dead");
        motor = Pulling();
        Check(!motor.Apply(Drive(Direction.In,1800),1400), "no last-moment revival when ticks stall");
        motor = Pulling();
        Check(motor.Apply(Drive(Direction.Out,1525),1125), "renew on time");
        Check(motor.MergeInput(default,7,1400) == pay, "direction changed");
        Check(motor.Apply(Drive(Direction.Neutral,0),1400), "stop");
        Check(motor.MergeInput(default,7,1401) == default && motor.Cable == 7, "stop retains attachment");
        Check(!motor.Apply(Drive(Direction.In,1525),1402), "duplicate movement after stop");
        Check(!motor.Apply(Drive(Direction.In,long.MaxValue),1403) && !motor.Assign(grant),
            "a stopped token cannot restart");
        Check(motor.Assign(grant with { Grant = 12 }) &&
            motor.Apply(Drive(Direction.In,long.MaxValue) with { Grant = 12 },1403) &&
            motor.DeadlineMs == 1803, "fresh press and local deadline ceiling");
        motor = Pulling();
        Check(motor.MergeInput(default,0,1100) == default && motor.MergeInput(default,8,1200) == default, "no autoattach after loss or replacement");
        Check(!motor.Assign(grant with { Cable = 8 }), "retired grant cannot apply to replacement");
        motor = Pulling();
        Check(motor.MergeInput(default,7,1001,true) == default, "driver emergency stop");
        motor = Pulling();
        Check(motor.MergeInput(release,7,1001) == release && motor.Motion == Direction.Neutral, "driver release wins");
        motor = Pulling();
        Check(motor.MergeInput(pull,7,1001) == default && motor.MergeInput(pull,0,1002) == default, "held driver pull cannot reattach");
        motor.MergeInput(default,0,1003);
        Check(motor.MergeInput(pull,0,1004) == pull, "fresh stock press restored");
        motor = Pulling();
        motor.Assign(new Control(T1,0,0,0));
        Check(motor.MergeInput(default,7,1050) == default, "host revocation");

        var lever = new WinchLever();
        var down = new Input(ActionKind.ReelIn,true);
        var outDown = new Input(ActionKind.PayOut,true);
        Check(!lever.Change(down,false) && !lever.Change(down,true), "held before cable blocked");
        lever.Change(down with { Held = false },true);
        Check(lever.Change(down,true) && lever.Motion == Direction.In, "fresh press");
        Check(lever.Change(outDown,true) && lever.Motion == Direction.Neutral, "opposite controls stop");
        Check(!lever.Change(outDown with { Held = false },true), "no automatic restart");
        lever.Change(down with { Held = false },true);
        Check(lever.Change(outDown,true) && lever.Motion == Direction.Out, "pay out after both released");
        lever.Cancel();
        Check(!lever.Change(outDown,true) && lever.Motion == Direction.Neutral, "held input inhibited after cancel");
    }

    static partial void ModuleTests();
    static void Main(string[] args)
    {
        MotorTests();
        ModuleTests();
        if (args.Length == 1 && args[0] == "--motor-only")
        {
            Console.WriteLine($"PASS: {assertions} standalone motor assertions (offline only).");
            return;
        }
        NativeTests();
        NetworkReplay(1);
        NetworkReplay(2);
        NetworkReplay(1, lateTruck: true);
        NetworkReplay(2, lateTruck: true);
        Console.WriteLine($"PASS: {assertions} winch assertions (offline only).");
    }
}

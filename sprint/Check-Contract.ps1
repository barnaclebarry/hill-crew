#Requires -Version 7.2
# Run in a fresh PowerShell process. No install, game references, or disk output.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$source = Get-Content -LiteralPath (Join-Path $root 'src/Shared/CrewV1.cs') -Raw
$fixture = @'
namespace HillCrew.V1
{
    public static class ContractSmoke
    {
        public static string Run()
        {
            var t1 = new Truck(101,1);
            var t2 = new Truck(102,1);
            var seat = new CrewState(2, Mode.Riding, t2, t1, 1, default);
            var tree = new Target(1, TargetKind.Tree, new Vec(8,0,1));
            var clip = new Request(1,2,1,new Intent(ActionKind.Clip,t1,Target:tree));
            var pull = new DriveWinch(t1,7,11,Direction.In,1000 + 400);
            if (seat.Home == seat.Current || seat.Current != clip.Intent.Truck ||
                seat.Player != clip.Sender || seat.Seat != 1 || tree.Socket != 1 ||
                pull.ExpiresLocalMs != 1400 || t1 == new Truck(101,2))
                throw new System.Exception("Fixture mapping failed");
            return "Contract compiled. P2 keeps T2, rides T1 seat 1, targets S1, test deadline 1400 ms.";
        }
    }
}
'@
Add-Type -TypeDefinition ($source + [Environment]::NewLine + $fixture) -Language CSharp
[HillCrew.V1.ContractSmoke]::Run()
Write-Output 'Fixture data only. No plugin logic, live input or network behavior exercised.'

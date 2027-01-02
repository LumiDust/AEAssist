using System.Numerics;
using System.Text.Json;
using Xunit;

namespace AEAssist4.DutyFlow.Tests;

public sealed class DutyFlowTowerOfZotRegressionTests
{
    [Theory]
    [InlineData(64.469f, -460.733f, -3.168f)] // pull_3
    [InlineData(87.49f, -457.90f, -7.53f)]   // 实测内弯卡点
    public void PullFourRoutesAroundTheInsideCornerBeforeClimbing(float x, float y, float z)
    {
        var flow = LoadTowerOfZot();
        var engine = new DutyFlowEngine(new StubFlowPort());
        var start = new Vector3(x, y, z);
        var validation = engine.Start(flow, DutyFlowRoleCategory.Caster, start, 0);
        Assert.Empty(validation.Issues);
        Assert.True(engine.JumpToNode(flow.Nodes.FindIndex(n => n.Id == "pull_4"), start, 0));

        var now = 0f;
        Vector3 MoveFrom(Vector3 position)
        {
            var step = engine.Tick(new DutyFlowContext
            {
                NowSec = now += 0.5f,
                TerritoryId = 952,
                InDuty = true,
                IsDutyStarted = true,
                PlayerRole = DutyFlowRoleCategory.Caster,
                PlayerPosition = position
            });
            Assert.True(step.MoveRequest.IsActive, step.FailureDetail);
            Assert.Equal(DutyFlowTravelMode.NavexPath, step.MoveRequest.TravelMode);
            return step.MoveRequest.TargetPosition;
        }

        // m5d1_a1_arf07.pcb 的坡面。先向东绕过内弯，再沿原路上坡。
        var approach = MoveFrom(start);
        Assert.InRange(Vector3.Distance(approach, new Vector3(92f, -456.812f, -3.9f)), 0f, 0.15f);
        var bend = MoveFrom(approach + Vector3.Normalize(start - approach) * 2.4f);
        Assert.Equal(new Vector3(100.66f, -450.106f, -30.615f), bend);
        Assert.Equal(new Vector3(72.481f, -444.172f, -42.547f), MoveFrom(bend));
    }

    private static DutyFlowDocument LoadTowerOfZot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "data", "packs", "_official", "duties", "d01tower_of_zot", "flow.json");
            if (File.Exists(path))
                return JsonSerializer.Deserialize(File.ReadAllText(path), DutyFlowJsonContext.Default.DutyFlowDocument)!;
        }
        throw new FileNotFoundException("Official Tower of Zot flow.json not found.");
    }

    private sealed class StubFlowPort : IDutyFlowPort
    {
        public DutyFlowCapabilities Capabilities => DutyFlowCapabilities.ConfirmYesNo | DutyFlowCapabilities.UseReturn;
        public DutyFlowPortResult TryInteract(ulong gameObjectId, uint dataId, DutyInteractableKind kind) => throw new NotSupportedException();
        public DutyFlowPortResult TryConfirmSelectYesNo(bool accept) => throw new NotSupportedException();
        public DutyFlowPortResult TryUseReturn() => throw new NotSupportedException();
        public DutyFlowPortResult TryConfirmRevive() => throw new NotSupportedException();
        public void SetCombatActive(bool active, bool suspendAutoTarget) { }
        public DutyFlowPortResult TryLeaveDuty(bool forced) => throw new NotSupportedException();
    }
}

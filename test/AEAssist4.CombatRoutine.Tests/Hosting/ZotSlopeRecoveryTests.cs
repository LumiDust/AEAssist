using System.Numerics;
using AEAssist4.Framework.MemApi;
using AEAssist4.Mechanics;
using AEAssist4.Movement;
using AEAssist4.Simulation;
using AEAssist4.Simulator.Mocks;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Hosting;

public sealed class ZotSlopeRecoveryTests
{
    [Theory]
    [InlineData(87.49f, -457.9f, -7.53f, 88.125f, -6.875f, MacroTravelMode.NavexPath)]
    [InlineData(87.43f, -457.96f, -7.59f, 87.90732f, -7.043043f, MacroTravelMode.AutoSlopeDirect)]
    public void ShortVerifiedStepRecoversZotPullFourAndReleasesMovement(
        float x, float y, float z, float tx, float tz, MacroTravelMode mode)
    {
        var start = new Vector3(x, y, z);
        var next = new Vector2(tx, tz);
        var micro = FloorHold(start, next);
        var world = new SimulatedCombatWorld();
        world.SetPlayer(world.Player with { PositionYalms = start });
        var movement = new MockMemApiMovement(world);
        var nav = new MockMemApiNavigation(world);
        var collision = new MockMemApiCollision { IsAvailable = true };
        collision.SetFloorEvaluator((xz, _) => (true, y + 0.72f * Vector2.Distance(xz, new(x, z)), Vector3.UnitY, 0UL));
        using var services = Register(movement, nav, collision);
        var arbiter = services.GetRequiredService<MovementArbiter>();
        var macro = new MacroMovementRequest(true, new(100.66f, -450.106f, -30.615f), TravelMode: mode);

        var step = arbiter.Update(start, micro, macro, 1f);

        Assert.True(step.LocalMovementActive);
        Assert.True(arbiter.IsAutoDriving);
        Assert.Equal(MovementLockReason.MicroFloorRecovery, arbiter.LastLockReason);
        Assert.True(movement.DesiredDestination.HasValue);
        var end = movement.DesiredDestination.Value;
        Assert.Equal(next, new Vector2(end.X, end.Z));
        Assert.Equal(MovementMacroBlockKind.None, arbiter.MacroBlockKind);
        Assert.False(arbiter.WasMacroTeleportedLastFrame);
        Assert.Equal(0, movement.JumpCount);
        Assert.True(collision.RaycastCount >= 5);
        Assert.True(nav.SpatialQueryCount >= 3);
        var probes = collision.RaycastCount;
        Assert.True(arbiter.Update(start, micro, macro, 1.04f).LocalMovementActive);
        Assert.Equal(probes, collision.RaycastCount);
        world.SetPlayer(world.Player with { PositionYalms = end });
        var resumed = arbiter.Update(end, MicroMovementRequest.None, macro, 1.2f);
        Assert.Equal(MovementOwner.MacroNavex, resumed.Owner);
    }

    [Theory]
    [InlineData(0.07f, 0.06f, 0.12f, true)]
    [InlineData(-0.25f, 0f, 0.5f, true)]
    [InlineData(-0.20f, 0.16f, 0f, false)]
    [InlineData(0f, 0f, -0.51f, false)]
    public void RefinedFloorExitKeepsOnlyTheOriginalVerifiedStep(float dx, float dz, float dy, bool continues)
    {
        var start = new Vector3(87.43f, -457.96f, -7.59f);
        var first = new Vector2(88.125f, -6.875f);
        var world = new SimulatedCombatWorld();
        world.SetPlayer(world.Player with { PositionYalms = start });
        var movement = new CountingMovement(new MockMemApiMovement(world));
        var nav = new MockMemApiNavigation(world);
        var collision = new MockMemApiCollision { IsAvailable = true };
        collision.SetFloorEvaluator((xz, _) => (true, start.Y + 0.72f * Vector2.Distance(xz, new(start.X, start.Z)), Vector3.UnitY, 0UL));
        var arbiter = new MovementArbiter(movement, nav, collision: collision);
        var macro = new MacroMovementRequest(true, new(100.66f, -450.106f, -30.615f));
        var initial = FloorHold(start, first);
        Assert.True(arbiter.Update(start, initial, macro, 1f).LocalMovementActive);
        var original = movement.DesiredDestination;
        var rays = collision.RaycastCount;
        var queries = nav.SpatialQueryCount;

        // 玩家尚未跨过格角，下一帧精修点和格心采样高度都可能变化。
        var moved = new Vector3(87.465f, -457.93f, -7.57f);
        world.SetPlayer(world.Player with { PositionYalms = moved });
        var refined = FloorHold(moved, first + new Vector2(dx, dz),
            tier: SolveTier.L2AnalyticRefined, floorY: -457.22064f + dy);
        Assert.NotNull(refined.FloorExitCandidate);
        Assert.Equal(continues, arbiter.Update(moved, refined, macro, 1.04f).LocalMovementActive);
        Assert.Equal(continues ? original : null, movement.DesiredDestination);
        Assert.False(arbiter.Update(moved, initial, macro, continues ? 1.31f : 1.08f).LocalMovementActive);
        Assert.Equal(1, movement.MoveCount);
        Assert.Equal(rays, collision.RaycastCount);
        Assert.Equal(queries, nav.SpatialQueryCount);
    }

    [Fact]
    public void ShortStepCannotFollowARefinementAcrossTheZeroCellBoundary()
    {
        var start = new Vector3(-0.001f, -457.9f, -7.59f);
        var world = new SimulatedCombatWorld();
        world.SetPlayer(world.Player with { PositionYalms = start });
        var movement = new MockMemApiMovement(world);
        var collision = new MockMemApiCollision { IsAvailable = true };
        collision.SetFloorEvaluator((xz, _) => (true, start.Y + 0.72f * Vector2.Distance(xz, new(start.X, start.Z)), Vector3.UnitY, 0UL));
        var arbiter = new MovementArbiter(movement, new MockMemApiNavigation(world), collision: collision);
        var macro = new MacroMovementRequest(true, new(10f, -450f, -30f));
        var initial = FloorHold(start, new(0.04f, -6.875f));
        Assert.True(arbiter.Update(start, initial, macro, 1f).LocalMovementActive);
        // 即使横向只差 0.08 码，向下取整后也从第 0 格切到了第 -1 格。
        var crossed = initial with { FloorExitCandidate = new Vector3(-0.04f, -457.22064f, -6.875f) };
        Assert.False(arbiter.Update(start, crossed, macro, 1.04f).LocalMovementActive);
        Assert.False(movement.IsOverrideActive);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("unknown side")]
    [InlineData("blocked corner")]
    [InlineData("wall")]
    [InlineData("wall on other axis")]
    [InlineData("physical wall")]
    [InlineData("hole")]
    [InlineData("cliff")]
    [InlineData("steep slope")]
    [InlineData("no collision")]
    [InlineData("no navigation")]
    [InlineData("mesh pending")]
    [InlineData("off mesh")]
    [InlineData("disconnected")]
    [InlineData("combat")]
    [InlineData("unknown combat")]
    [InlineData("casting")]
    [InlineData("channel")]
    [InlineData("hazard")]
    [InlineData("manual")]
    [InlineData("explicit direct walk")]
    public void RecoveryNeverBypassesTerrainOrHigherPriorityControls(string obstruction)
    {
        var start = new Vector3(87.49f, -457.9f, -7.53f);
        var next = new Vector2(88.125f, -6.875f);
        var micro = FloorHold(start, next, obstruction) with { HasActiveHazard = obstruction == "hazard" };
        var world = new SimulatedCombatWorld();
        world.SetPlayer(world.Player with { PositionYalms = start });
        var movement = new MockMemApiMovement(world) { SimulatedUserManualOverride = obstruction == "manual" };
        var nav = new MockMemApiNavigation(world)
        {
            IsAvailable = obstruction != "no navigation",
            IsGroundReady = obstruction != "mesh pending"
        };
        if (obstruction == "off mesh")
            nav.WalkablePredicate = p => p.X < next.X;
        if (obstruction == "disconnected")
            nav.WalkablePredicate = p => p.X is < 87.7f or > 87.95f;
        var collision = new MockMemApiCollision { IsAvailable = obstruction != "no collision" };
        collision.SetFloorEvaluator((xz, _) =>
        {
            var middle = xz.X is > 87.7f and < 87.95f;
            var y = start.Y + 0.72f * Vector2.Distance(xz, new(start.X, start.Z));
            if (middle && obstruction == "cliff")
                y -= 0.8f;
            var normal = middle && obstruction == "steep slope" ? Vector3.UnitX : Vector3.UnitY;
            return (!(middle && obstruction == "hole"), y, normal, 0UL);
        });
        if (obstruction == "physical wall")
            collision.AddBarrierSegment(new(87.8f, -8f), new(87.8f, -6f));
        using var services = Register(movement, nav, collision);
        var arbiter = services.GetRequiredService<MovementArbiter>();
        var mode = obstruction == "explicit direct walk" ? MacroTravelMode.DirectWalkExplicit : MacroTravelMode.NavexPath;
        var macro = new MacroMovementRequest(true, new(100.66f, -450.106f, -30.615f), ShouldJump: true, TravelMode: mode);

        var decision = arbiter.Update(start, micro, CombatPositioningRequest.None, macro, 1f,
            isCastingOutsideSlidecast: obstruction == "casting", isChannelFreezeActive: obstruction == "channel",
            inCombat: obstruction == "combat", combatStateKnown: obstruction != "unknown combat");

        Assert.False(decision.LocalMovementActive);
        Assert.False(movement.IsOverrideActive);
        Assert.Equal(0, movement.JumpCount);
        if (obstruction is "combat" or "unknown combat" or "casting" or "channel" or "hazard" or "manual")
            Assert.Equal(MovementMacroBlockKind.ExternalPreemption, arbiter.MacroBlockKind);
        else
            Assert.Equal(MovementLockReason.MicroIdleFloor, arbiter.LastLockReason);
    }

    [Theory]
    [InlineData("timeout")]
    [InlineData("new epoch")]
    [InlineData("mesh lost")]
    public void AShortStepCannotRemainActiveOrProbeEveryFrame(string reason)
    {
        var start = new Vector3(87.49f, -457.9f, -7.53f);
        var micro = FloorHold(start, new(88.125f, -6.875f));
        var world = new SimulatedCombatWorld();
        world.SetPlayer(world.Player with { PositionYalms = start });
        var movement = new MockMemApiMovement(world);
        var nav = new MockMemApiNavigation(world);
        var collision = new MockMemApiCollision { IsAvailable = true };
        collision.SetFloorEvaluator((xz, _) => (true, start.Y + 0.72f * Vector2.Distance(xz, new(start.X, start.Z)), Vector3.UnitY, 0UL));
        using var services = Register(movement, nav, collision);
        var arbiter = services.GetRequiredService<MovementArbiter>();
        var macro = new MacroMovementRequest(true, new(100.66f, -450.106f, -30.615f));
        Assert.True(arbiter.Update(start, micro, macro, 1f).LocalMovementActive);
        var probes = collision.RaycastCount;
        if (reason == "new epoch")
            nav.BumpSessionEpoch();
        if (reason == "mesh lost")
            nav.IsGroundReady = false;
        var now = reason == "timeout" ? 1.31f : 1.05f;
        for (; now < 2.8f; now += 0.05f)
        {
            Assert.False(arbiter.Update(start, micro, macro, now).LocalMovementActive);
            Assert.Equal(MovementMacroBlockKind.None, arbiter.MacroBlockKind);
        }
        Assert.Equal(probes, collision.RaycastCount);
    }

    private static ServiceProvider Register(MockMemApiMovement movement, MockMemApiNavigation nav, MockMemApiCollision collision)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IMemApiMovement>(movement);
        services.AddSingleton<IMemApiNavigation>(nav);
        services.AddSingleton<IMemApiCollision>(collision);
        new MovementModuleStartup().ConfigureServices(services);
        return services.BuildServiceProvider();
    }

    private sealed class CountingMovement(MockMemApiMovement inner) : IMemApiMovement
    {
        public int MoveCount { get; private set; }
        public bool IsOverrideActive => inner.IsOverrideActive;
        public Vector3? DesiredDirection => inner.DesiredDirection;
        public Vector3? DesiredDestination => inner.DesiredDestination;
        public void MoveTowards(Vector3 worldDestination, float arrivalToleranceYalms = 0.3f)
        {
            MoveCount++;
            inner.MoveTowards(worldDestination, arrivalToleranceYalms);
        }
        public void MoveInDirection(Vector3 worldDirection) => inner.MoveInDirection(worldDirection);
        public void SetFacing(float radians) => inner.SetFacing(radians);
        public void Stop() => inner.Stop();
        public bool TryJump() => inner.TryJump();
        public float? GetMovementSpeed() => inner.GetMovementSpeed();
        public bool IsManualMovementActive() => inner.IsManualMovementActive();
        public bool IsMovementLocked() => inner.IsMovementLocked();
        public bool TrySetPosition(Vector3 worldPosition) => inner.TrySetPosition(worldPosition);
    }

    private static MicroMovementRequest FloorHold(Vector3 start, Vector2 next, string? obstruction = null,
        SolveTier tier = SolveTier.L0Analytic, float floorY = -457.22064f)
    {
        // 佐特塔 pull_4 的两次实测坐标。模拟动态地格正东格心受阻、角色在格角，直连先跨 X 再跨 Z。
        var xz = new Vector2(start.X, start.Z);
        var floor = new DynamicFloorGrid();
        floor.SetAnchorCenteredAt(xz, start.Y);
        Assert.True(floor.TryWorldToCell(xz, out var px, out var pz));
        if (obstruction != "unknown")
            Assert.True(floor.SetCellState(px, pz, DynamicFloorCellState.Blocked, start.Y));
        Assert.True(floor.SetCellState(px + 1, pz, DynamicFloorCellState.Blocked, start.Y));
        if (obstruction != "unknown side")
            Assert.True(floor.SetCellState(px, pz + 1, obstruction == "blocked corner"
                ? DynamicFloorCellState.Blocked : DynamicFloorCellState.Walkable, start.Y));
        Assert.True(floor.SetCellState(next, DynamicFloorCellState.Walkable, floorY));
        if (obstruction == "wall")
            Assert.True(floor.SetBarrierBetween(px, pz, px + 1, pz, blocked: true));
        if (obstruction == "wall on other axis")
            Assert.True(floor.SetBarrierBetween(px, pz, px, pz + 1, blocked: true));
        floor.RecomputeConnectivity(xz, isArenaUnbounded: true);
        Assert.True(floor.ContainsConfirmedReachableWalkable(next, true));
        Assert.False(floor.CanExitToConfirmedFloor(xz, next));
        var corridor = new RollingWalkablePatch();
        corridor.UpdateAnchor(start, sessionEpoch: 1);
        Assert.True(corridor.ApplyProbeResult(xz, isWalkable: false));
        Assert.True(corridor.ApplyProbeResult(next, isWalkable: true));
        var domain = new WalkableDomain(ArenaBounds.CreateUnbounded(), corridor, floor);
        var solve = new TacticalSolveFrameOutput
        {
            Domain = domain,
            Result = new SolverResult
            {
                Tier = tier, PlanNeedsMove = true, NeedsMove = true,
                NextWaypoint = next, TargetPoint = next
            }
        };
        var micro = WalkAndFacingArbiterSystem.BuildMicroRequest(
            new PerceptionFrameSnapshot { IsFrameExecutable = true, PlayerPos3D = start, PlayerXZ = xz },
            new CombatObjectiveFrameOutput { IsTurretMode = true, PlayerState = new SolverPlayerState { Position = xz } },
            solve, domain, [], [], LatencyBudgetModel.Default, default, default,
            controlMove: true, takeoverActive: false, hasActiveHazardOrBranch: false, hasActiveBranchMask: false,
            mobilityRequestedPreFacing: false, holdPositionForPreFacing: false, effectiveLockedFacingRad: null,
            safetyMarginYalms: 0.25f);
        Assert.Equal(MicroFloorConstraint.IdleFloorOnlyHold, micro.FloorConstraint);
        return micro;
    }
}

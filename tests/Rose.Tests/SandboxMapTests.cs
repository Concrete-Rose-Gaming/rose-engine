using System.Numerics;
using Rose.Maps;
using Rose.Sim;
using Sandbox.Sim;

namespace Rose.Tests;

public sealed class SandboxMapTests
{
    private static MapPosition At(int x, int y, int floor) => new(SandboxMap.Map.Center(new TileCoord(x, y, floor)), floor);

    [Fact]
    public void PlayersSpawnOnOpenGround()
    {
        for (uint client = 1; client <= 14; client++)
            Assert.True(SandboxMap.Map.Fits(new MapPosition(SandboxZone.SpawnPoint(client), 0), PlayerMovement.BodyRadius), $"client {client}");
    }

    [Fact]
    public void APlayerWalksOverTheBridgeAndAnotherUnderIt()
    {
        var south = PlayerInput.From(new Vector2(0, -1));
        var p = At(33, 19, 0);
        var floors = new HashSet<int>();
        for (var i = 0; i < 60; i++) floors.Add((p = PlayerMovement.Apply(SandboxMap.Map, p, south)).Floor);
        Assert.Equal([0, 1], floors.Order());
        Assert.Equal(0, p.Floor);
        Assert.True(p.Position.Y < At(33, 3, 0).Position.Y);

        var q = At(30, 11, 0);
        for (var i = 0; i < 20; i++) q = PlayerMovement.Apply(SandboxMap.Map, q, PlayerInput.From(new Vector2(1, 0)));
        Assert.Equal(0, q.Floor);
        Assert.True(q.Position.X > At(36, 11, 0).Position.X);
    }

    [Fact]
    public void SomeoneDroppedIntoAWallStepsOut()
    {
        var stuck = new MapPosition(SandboxMap.Map.Center(new TileCoord(0, 5, 0)), 200);
        var free = PlayerMovement.Apply(SandboxMap.Map, stuck, PlayerInput.From(Vector2.Zero));
        Assert.True(SandboxMap.Map.Fits(free, PlayerMovement.BodyRadius));
    }

    [Fact]
    public void WanderersGetAroundOnBothFloorsWithoutWalkingThroughAnything()
    {
        var world = new World();
        var wanderers = new Wanderers(world, SandboxMap.Map, 4);
        var floors = new int[2];
        for (uint tick = 1; tick <= 6000; tick++)
        {
            wanderers.Tick(tick);
            foreach (var item in world.Query<Wanderer, Transform2D>())
            {
                Assert.True(SandboxMap.Map.Fits(item.Item2.Place, PlayerMovement.BodyRadius), $"tick {tick}: {item.Item2.Place}");
                floors[item.Item2.Floor]++;
            }
        }
        Assert.True(floors[0] > 1000 && floors[1] > 1000, $"{floors[0]} below, {floors[1]} above");
        Assert.True(wanderers.Paths.Completed > 60);
    }

    [Theory]
    [InlineData(float.NaN, 0), InlineData(float.NegativeInfinity, 1), InlineData(1e20f, 0), InlineData(0f, 200)]
    public void WanderersRecoverFromJunkPositions(float x, byte floor)
    {
        var world = new World();
        var wanderers = new Wanderers(world, SandboxMap.Map, 1);
        for (uint tick = 1; tick <= 400; tick++)
        {
            if (tick == 40)
                foreach (var item in world.Query<Wanderer, Transform2D>()) item.Item2 = new Transform2D { Position = new Vector2(x, 5), Floor = floor };
            wanderers.Tick(tick);
        }
        foreach (var item in world.Query<Wanderer, Transform2D>())
            Assert.True(SandboxMap.Map.Fits(item.Item2.Place, PlayerMovement.BodyRadius), $"{item.Item2.Place}");
    }

    [Fact]
    public void ABuildWithOtherWallsIsADifferentBuild()
    {
        var bare = ReplicatedComponents.Register(new ReplicationSchema());
        Assert.NotEqual(bare.Fingerprint, SandboxSimulation.CreateSchema().Fingerprint);
        Assert.Throws<InvalidOperationException>(() => bare.RequireContent(1));
    }
}

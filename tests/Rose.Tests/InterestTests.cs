using System.Numerics;
using Rose.Net;
using Rose.Serialization;
using Rose.Server;
using Rose.Sim;
using Sandbox.Sim;

namespace Rose.Tests;

/// <summary>Each player is sent what is near them, and nothing else.</summary>
public sealed class InterestTests
{
    private readonly World _server = new(), _client = new();
    private readonly ServerReplicator _out;
    private readonly ClientReplicator _in;
    private readonly BitWriter _writer = new(4096);
    private readonly Entity _me;
    private InterestGrid _grid;
    private uint _tick;

    public InterestTests()
    {
        var schema = SandboxSimulation.CreateSchema();
        _out = new ServerReplicator(schema, 1);
        _in = new ClientReplicator(schema, _client);
        _grid = Grid(new SightOptions { Near = 100, Far = 200 });
        _me = Put(0, 0);
        _server.Set(_me, new NetOwner(1));
    }

    private InterestGrid Grid(SightOptions options) => new(options, (Entity e, out Vector3 place) =>
    {
        var found = _server.TryGet(e, out Transform2D t);
        place = new Vector3(t.Position, 0);
        return found;
    });

    private Entity Put(float x, float y)
    {
        var e = _server.Create();
        _server.AssignNetId(e);
        _server.Set(e, new Transform2D { Position = new Vector2(x, y) });
        return e;
    }

    private void Move(Entity e, float x, float y) => _server.Get<Transform2D>(e).Position = new Vector2(x, y);

    private void Tick(bool arrives = true, bool acked = true)
    {
        _grid.Update(_server);
        _out.WriteSnapshot(_server, ++_tick, _writer, _grid, _me);
        if (!arrives) return;
        Assert.Equal(ReceiveResult.Applied, _in.Receive(_writer.AsSpan()));
        if (acked) _out.Acknowledge(_tick);
    }

    private bool Sees(Entity e)
    {
        var id = _server.GetNetId(e);
        Assert.Equal(_out.Sees(id), _client.TryGetEntity(id, out _));
        return _out.Sees(id);
    }

    private float XOf(Entity e) => _client.TryGetEntity(_server.GetNetId(e), out var there) ? _client.Get<Transform2D>(there).Position.X : float.NaN;

    [Fact]
    public void ThingsComeIntoSightAndGo()
    {
        var near = Put(50, 0);
        var far = Put(0, -190);
        var beyond = Put(210, 0);
        var otherCell = Put(-5000, 90_000);
        var nowhere = _server.Create();
        _server.AssignNetId(nowhere);
        _server.Set(nowhere, new Sprite { Size = 3 });
        Tick();
        Assert.True(Sees(near));
        Assert.True(Sees(far));
        Assert.False(Sees(beyond));
        Assert.False(Sees(otherCell));
        Assert.True(Sees(nowhere));

        // Once seen it holds on a little past the edge; it does not come and go there.
        Move(beyond, 199, 0);
        Tick();
        Assert.True(Sees(beyond));
        Move(beyond, 215, 0);
        Tick();
        Assert.True(Sees(beyond));
        Move(beyond, 225, 0);
        Tick();
        Assert.False(Sees(beyond));
        Move(beyond, 215, 0);
        Tick();
        Assert.False(Sees(beyond));

        // The player goes there instead.
        Move(_me, -5000, 90_050);
        Tick();
        Assert.True(Sees(otherCell));
        Assert.False(Sees(near));
        Assert.True(Sees(_me));
        Assert.True(Sees(nowhere));
        Assert.Equal(3, _client.NetEntityCount);
    }

    [Fact]
    public void FarThingsAreBroughtUpToDateInTurn()
    {
        var near = Put(50, 0);
        var far = Put(150, 0);
        Tick();
        var updates = 0;
        for (var i = 1; i <= 16; i++)
        {
            Move(near, 50 + i, 0);
            Move(far, 150 + i, 0);
            var before = XOf(far);
            Tick();
            Assert.Equal(50 + i, XOf(near));
            if (XOf(far) == before) continue;
            Assert.Equal(150 + i, XOf(far));
            updates++;
        }
        Assert.Equal(4, updates);
    }

    [Fact]
    public void WhatALostPacketHeldStillArrives()
    {
        var far = Put(150, 0);
        Tick();
        Move(far, 160, 0);
        for (var i = 0; i < 4; i++) Tick(arrives: false); // its turn came and went, unheard
        Tick();
        Assert.Equal(160, XOf(far));
        var late = Put(20, 0);
        Tick(acked: false);
        Tick(acked: false);
        Assert.True(Sees(late));
        _server.Destroy(late);
        Tick();
        Assert.Equal(2, _client.NetEntityCount);
    }

    [Fact]
    public void InACrowdTheNearestCome()
    {
        _grid = Grid(new SightOptions { Near = 100, Far = 200, Most = 10 });
        var crowd = Enumerable.Range(1, 60).Select(i => Put(i * 3, 0)).ToArray();
        Tick();
        Assert.Equal(11, _client.NetEntityCount); // and the player
        for (var i = 0; i < crowd.Length; i++) Assert.Equal(i < 10, Sees(crowd[i]));
    }

    [Fact]
    public void APlayerWhoIsNowhereSeesWhereTheyWere()
    {
        var near = Put(50, 0);
        Tick();
        _server.Destroy(_me);
        Tick();
        Assert.True(Sees(near));

        // One who never was anywhere is told what everybody is, and no more.
        var schema = SandboxSimulation.CreateSchema();
        var other = new ServerReplicator(schema, 2);
        other.WriteSnapshot(_server, 1, _writer, _grid);
        Assert.False(other.Sees(_server.GetNetId(near)));
    }

    [Fact]
    public void TheirOwnThingsAreAlwaysSent()
    {
        var pet = Put(9000, 0);
        _server.Set(pet, new NetOwner(1));
        var theirs = Put(9000, 10);
        _server.Set(theirs, new NetOwner(2));
        Tick();
        Assert.True(Sees(pet));
        Assert.False(Sees(theirs));
        Move(pet, 9001, 0);
        Tick();
        Assert.Equal(9001, XOf(pet));
    }

    /// <summary>Against checking every pair, with everything moving about and a third of the packets lost.</summary>
    [Fact]
    public void TheGridAgreesWithLookingAtEverything()
    {
        var random = new Random(5);
        var things = Enumerable.Range(0, 400).Select(_ => Put(random.Next(-900, 900), random.Next(-900, 900))).ToList();
        for (var step = 0; step < 100; step++)
        {
            foreach (var e in things) Move(e, _server.Get<Transform2D>(e).Position.X + random.Next(-30, 31), _server.Get<Transform2D>(e).Position.Y + random.Next(-30, 31));
            Move(_me, MathF.Sin(step * 0.1f) * 700, MathF.Cos(step * 0.07f) * 700);
            var arrives = random.Next(3) > 0;
            Tick(arrives, random.Next(3) > 0);
            var me = _server.Get<Transform2D>(_me).Position;
            foreach (var e in things)
            {
                var distance = Vector2.Distance(me, _server.Get<Transform2D>(e).Position);
                var seen = _out.Sees(_server.GetNetId(e));
                if (distance <= 200) Assert.True(seen);
                if (distance > 200 / 0.9f + 0.01f) Assert.False(seen);
                if (seen && arrives && distance < 90) Assert.True(_client.TryGetEntity(_server.GetNetId(e), out var there) && Vector2.Distance(_client.Get<Transform2D>(there).Position, _server.Get<Transform2D>(e).Position) < 0.1f);
            }
        }
    }

    [Fact]
    public void BadOptionsAreTurnedDown()
    {
        Assert.Throws<ArgumentException>(() => Grid(new SightOptions { Near = 0, Far = 10 }));
        Assert.Throws<ArgumentException>(() => Grid(new SightOptions { Near = 20, Far = 10 }));
        Assert.Throws<ArgumentException>(() => Grid(new SightOptions { Near = 20, Far = 30, FarEvery = 0 }));
    }
}

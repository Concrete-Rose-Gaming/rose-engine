using System.ComponentModel;
using Lua;
using Rose.Data;
using Rose.Render;
using Rose.Scenes;

namespace Rose.Scripting;

/// <summary>The functions of a script that the engine calls.</summary>
internal enum Hook { Start, OnLoaded, Update, FixedUpdate, OnTouch, OnLeave, OnPress, OnJoin, OnQuit, OnAsked, OnTold, OnSlide, OnEnter, Draw }

/// <summary>A Lua file that is in the game's scripts: what it is called, and what it says.</summary>
/// <param name="name">What a component of it is called, or what <c>require</c> finds it by.</param>
/// <param name="text">What is in the file.</param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class LuaSourceAttribute(string name, string text) : Attribute
{
    /// <summary>What a component of it is called, or what <c>require</c> finds it by.</summary>
    public string Name { get; } = name;
    /// <summary>What is in the file.</summary>
    public string Text { get; } = text;
}

/// <summary>
/// A script in Lua. Rose Editor makes a class like this of each <c>.lua</c> file in Scripts, with the script's fields in it, so scripts in C#
/// can use it too: <c>other.Get&lt;Door&gt;()!.Locked = false</c>, and its functions with <see cref="Call"/>.
/// </summary>
public abstract class LuaBehaviour : Behaviour, ILuaUserData
{
    private LuaWorld? _world;
    private LuaClass? _class;
    private LuaTable? _memory;

    internal LuaWorld World => _world ??= LuaWorld.Of(Object?.Scene ?? throw new InvalidOperationException($"{GetType().Name} is on no object yet"), GetType().Assembly);
    private LuaClass Class => _class ??= World.ClassOf(GetType());
    /// <summary>What the script put into <c>self</c> besides its fields.</summary>
    internal LuaTable Memory => _memory ??= new LuaTable();

    LuaTable? ILuaUserData.Metatable { get => World.TypeOf(GetType()).Metatable; set => throw new LuaMistake("the metatable of a script stays as it is"); }
    Span<LuaValue> ILuaUserData.UserValues => default;

    /// <summary>Call a function of the script from C#.</summary>
    /// <param name="function">Its name, as after the colon: <c>door.Call("Open", 2)</c> for <c>function Door:Open(seconds)</c>.</param>
    /// <param name="arguments">What to give it: numbers, texts, objects, components and so on.</param>
    /// <returns>What it returns: a double for a number, and null for nothing.</returns>
    public object? Call(string function, params object?[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (!Class.Table[function].TryRead<LuaFunction>(out var f)) throw new ArgumentException($"{GetType().Name} has no function called {function}", nameof(function));
        var all = new LuaValue[arguments.Length + 1];
        all[0] = LuaValue.FromUserData(this);
        for (var i = 0; i < arguments.Length; i++) all[i + 1] = Values.From(World, arguments[i]);
        return Values.Plain(World.Call(f, all));
    }

    private void Run(Hook hook)
    {
        if (Class.Hooks[(int)hook] is { } f) World.Call(f, [LuaValue.FromUserData(this)]);
    }

    private void Run(Hook hook, LuaValue a)
    {
        if (Class.Hooks[(int)hook] is { } f) World.Call(f, [LuaValue.FromUserData(this), a]);
    }

    private void Run(Hook hook, object a)
    {
        if (Class.Hooks[(int)hook] is { } f) World.Call(f, [LuaValue.FromUserData(this), Values.From(World, a)]);
    }

    public override void Start() => Run(Hook.Start);
    public override void OnLoaded() => Run(Hook.OnLoaded);
    public override void Update(float seconds) => Run(Hook.Update, (LuaValue)Values.Number(seconds));
    public override void FixedUpdate(float seconds) => Run(Hook.FixedUpdate, (LuaValue)Values.Number(seconds));
    public override void OnTouch(SceneObject other) => Run(Hook.OnTouch, other);
    public override void OnLeave(SceneObject other) => Run(Hook.OnLeave, other);
    public override void OnPress() => Run(Hook.OnPress);
    public override void OnJoin(Player player) => Run(Hook.OnJoin, player);
    public override void OnQuit(Player player) => Run(Hook.OnQuit, player);
    public override void OnTold(string message) => Run(Hook.OnTold, (LuaValue)message);
    public override void OnSlide(float value) => Run(Hook.OnSlide, (LuaValue)Values.Number(value));
    public override void OnEnter(string text) => Run(Hook.OnEnter, (LuaValue)text);
    public override void Draw(Renderer renderer) => Run(Hook.Draw, renderer);
    public override void OnAsked(Player player, string message)
    {
        if (Class.Hooks[(int)Hook.OnAsked] is { } f) World.Call(f, [LuaValue.FromUserData(this), Values.From(World, player), message]);
    }

    public override void VisitState(IDataVisitor visitor)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        var was = _memory is null || Object?.Scene is null ? "" : LuaMemory.Write(this);
        var now = was;
        visitor.Field("Memory", ref now);
        if (now != was) _memory = LuaMemory.Read(this, now);
    }

    /// <summary>What it remembers, to look at.</summary>
    internal IEnumerable<(string Name, string Value)> Remembered =>
        _memory is null ? [] : LuaMemory.Sorted(_memory).Select(e => (e.Key.ToString(), LuaMemory.Shown(World, e.Value)));
}

using Rose.Data;

namespace CaravanWars.Sim;

/// <summary>
/// The units and doctrines of Project 4X-2, from data assets (<c>Data/Units</c>, <c>Data/Doctrines</c>). Until a game
/// hands it the content it built (<see cref="Use"/>), it reads the copies embedded in this assembly, so a test, a
/// headless server or a balance run needs no build. Everything here is shared: change a unit in the inspector and
/// every army of that kind changes at once.
/// </summary>
public static class CaravanData
{
    /// <summary>Every kind of unit, by <see cref="UnitKind"/>.</summary>
    internal static UnitDef[] Units = [];
    private static Dictionary<string, Doctrine> _doctrines = new(StringComparer.Ordinal);

    static CaravanData() => Use(Embedded());

    /// <summary>Where the units and doctrines come from now.</summary>
    public static DataStore Store { get; private set; } = null!;

    /// <summary>The data built into this assembly: read-only, and always there.</summary>
    public static DataStore Embedded() => DataStore.FromResources(typeof(CaravanData).Assembly, "Data/");

    /// <summary>
    /// Read units and doctrines from <paramref name="store"/> from now on: a game passes <c>context.Assets.Data</c>,
    /// so its inspector edits the same objects the campaign uses. Campaigns started before keep the doctrines they had.
    /// </summary>
    public static void Use(DataStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        var kinds = Enum.GetValues<UnitKind>();
        var units = new UnitDef?[kinds.Length];
        foreach (var unit in store.All<UnitDef>())
        {
            if (units[(int)unit.Kind] is { } twice) throw new DataException($"{unit} and {twice} are both {unit.Kind}: each kind of unit needs one file");
            units[(int)unit.Kind] = unit;
        }
        foreach (var kind in kinds)
            if (units[(int)kind] is null) throw new DataException($"No data for {kind} units: add a UnitDef .asset with \"Kind\": \"{kind}\"");
        var doctrines = new Dictionary<string, Doctrine>(StringComparer.Ordinal);
        foreach (var d in store.All<Doctrine>())
            if (!doctrines.TryAdd(d.FactionId, d)) throw new DataException($"{d} and {doctrines[d.FactionId]} are both for '{d.FactionId}'");
        (Units, _doctrines, Store) = (units!, doctrines, store);
    }

    /// <summary>The doctrine for a faction id, or null when it has none of its own.</summary>
    public static Doctrine? DoctrineOf(string faction) => _doctrines.GetValueOrDefault(faction);
}

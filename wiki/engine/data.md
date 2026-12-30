# Data assets

What a unit costs, how fast a creature walks, which sprite it has: numbers that you change often, and that are not code. A data asset is a class for them, and
files with values. They are what ScriptableObjects are in Unity.

## The class

```csharp
[DataAsset]
public sealed partial class UnitDef : DataAsset
{
    [DataTip("Damage in one volley.")] [DataRange(0, 50)] public float Power = 4;
    public int Cost = 25;
    public AssetId Sprite;                 // any asset
    public UnitDef? UpgradesTo;            // another data asset
    public List<Bonus> Bonuses = [];
}

[DataStruct]
public partial struct Bonus
{
    public string Against;
    public float Times;
}
```

A source generator writes the code that reads, saves and shows it. Add it to your project file:

```xml
<ProjectReference Include="engine/tools/Rose.Generators/Rose.Generators.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
```

A field can be a number, `bool`, `string`, an enum, `Vector2` to `Vector4`, an `AssetId`, another data asset, a `[DataStruct]`, or a `List` of these. Anything else needs
`[DataIgnore]`, and the compiler says so.

## The file

`Content/Units/regulars.asset`:

```json
{
  "$type": "UnitDef",
  "Power": 6,
  "UpgradesTo": { "asset": "Game/Units/veterans" }
}
```

What the file leaves out keeps the value from the class. A field that the class does not have is an error, with a guess at what you meant.

## In the game

```csharp
public sealed class Units(GameContext context, AssetId regulars)
{
    public UnitDef Regulars { get; } = context.Assets.Data.Load<UnitDef>(regulars);
    public IReadOnlyList<UnitDef> All { get; } = context.Assets.Data.All<UnitDef>();
}
```

Whoever loads an asset gets the same object. So when you change a number in the [developer tools](dev-tools.md), under **Windows > Data**, the whole game goes by it at once.
**Save** there writes it back into the file.

A server without a window has a [`DataStore`](xref:Rose.Data.DataStore) of its own: `new DataStore("Built")`, or `DataStore.FromResources` for files that are packed into the program.

## Renaming a field

`[DataWas("Strength")]` on the field says what it was called before, and old files go on working.

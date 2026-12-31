using System.Numerics;
using Rose.Scenes;

namespace Rose.Editor;

/// <summary>What a component or an object is, at a glance: the picture and colour that stand for it in lists and headings.</summary>
internal static class ObjectIcon
{
    private static readonly Vector4 Seen = new(0.56f, 0.76f, 0.98f, 1), Touched = new(0.50f, 0.82f, 0.68f, 1), Heard = new(0.92f, 0.77f, 0.48f, 1), Shown = new(0.80f, 0.67f, 0.96f, 1), Written = new(0.95f, 0.60f, 0.72f, 1);

    /// <summary>The first that fits counts, so what comes earlier says more about an object that has several.</summary>
    private static readonly (Func<Behaviour, bool> Is, string Icon, Vector4 Color)[] All =
    [
        (b => b is MissingBehaviour, Icon.Missing, Theme.Danger),
        (b => b is GameCamera, Icon.Camera, Seen),
        (b => b is Menu, Icon.Menu, Shown),
        (b => b is Button, Icon.Button, Shown),
        (b => b is TextBox, Icon.TextBox, Shown),
        (b => b is Slider, Icon.Slider, Shown),
        (b => b is ScreenText, Icon.Text, Shown),
        (b => b is ScreenItem, Icon.Panel, Shown),
        (b => b is PlayerControl or PlayerStart, Icon.Player, Written),
        (b => b is Daylight, Icon.Light, Heard),
        (b => b is SoundSource, Icon.Sound, Heard),
        (b => b is Particles, Icon.Particles, Heard),
        (b => b is Animations, Icon.Animation, Shown),
        (b => b is CameraPicture, Icon.CameraPicture, Seen),
        (b => b is Label, Icon.Text, Seen),
        (b => b is Sprite, Icon.Picture, Seen),
        (b => b is Model3D or Shape3D, Icon.Model, Seen),
        (b => b is Collider or Body, Icon.Collider, Touched),
        (b => b.GetType().Assembly != typeof(Behaviour).Assembly, Icon.Script, Written),
        (_ => true, Icon.Settings, Theme.Muted),
    ];

    public static (string Icon, Vector4 Color) Of(Behaviour b)
    {
        foreach (var kind in All) if (kind.Is(b)) return (kind.Icon, kind.Color);
        return (Icon.Settings, Theme.Muted);
    }

    public static (string Icon, Vector4 Color) Of(SceneObject o)
    {
        foreach (var kind in All)
            foreach (var b in o.Behaviours)
                if (kind.Is(b)) return (kind.Icon, kind.Color);
        return o.Prefab is not null ? (Icon.Prefab, Theme.Link) : (Icon.Empty, Theme.Faint);
    }
}

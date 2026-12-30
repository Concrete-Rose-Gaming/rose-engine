using System.Numerics;
using Rose.Data;
using Rose.Render;

namespace Rose.Scenes;

/// <summary>Text in the scene: a sign, a name over a head. In 3D it always faces the player and shows in front of everything.</summary>
public sealed partial class Label : Behaviour
{
    [DataTip("{Jump} in it shows the key for that control.")]
    [DataLines] public string Text = "Text";
    [DataTip("A .ttf or .otf file in Content. Leave empty for the engine's own font.")]
    [DataKind(AssetKind.Font)] public AssetId Font;
    [DataTip("How high a line of letters is. Around 32 suits a 2D scene, around 0.5 a 3D one.")]
    public float Size = 32;
    public Vector4 Color = Vector4.One;
    public TextAlign Align = TextAlign.Center;
    [DataTip("Where a line goes on in the next. 0 never breaks a line by itself.")]
    public float Wrap;
    [DataTip("Higher layers are drawn over lower ones.")]
    public int Layer = 10;

    private string Filled => Scene.Host.Controls.Fill(Text);
    private TextStyle Style => new(Size) { Font = Font, Color = Color, Align = Align, Wrap = Wrap };

    public override (Vector3 Min, Vector3 Max)? Bounds
    {
        get
        {
            var half = Scene.Host.Renderer.Text.Measure(Filled, Style) * 0.5f;
            return half == Vector2.Zero ? null : (new Vector3(-half, 0), new Vector3(half, 0));
        }
    }

    public override void Draw(Renderer renderer)
    {
        var camera = renderer.Camera;
        var scale = new Vector2(Object.WorldScale.X, Object.WorldScale.Y);
        if (!Scene.Is3D)
        {
            renderer.Text.Draw(renderer.Sprites, Filled, Object.WorldPosition, Style, layer: Layer, rotation: Object.WorldTurn * MathF.PI / 180f, pixelsPerUnit: camera.Zoom, scale: scale);
            return;
        }
        var away = Vector3.Dot(Object.WorldPosition - camera.Position, camera.Forward);
        if (away <= camera.Near) return;
        var (width, height) = renderer.ViewSize;
        var at = camera.WorldToScreen(Object.WorldPosition, width, height);
        var pixels = height / (2 * MathF.Tan(camera.FieldOfViewY * 0.5f) * away); // in one unit, that far away
        // Under the game's menus, and nearer text over text behind it.
        renderer.Text.Draw(renderer.Ui, Filled, new Vector3(at.X, height - at.Y, MathF.Min(away, 999)), Style, layer: Layer - 1000, scale: scale * pixels);
    }
}

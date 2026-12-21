using System.Numerics;
using CaravanWars.Sim;
using Rose.Render;

namespace CaravanWars;

/// <summary>The event card: what happened, and the answers, each with what it would do.</summary>
public sealed partial class CaravanGame
{
    private static Vector4 KindColor(Happening h) => h.Def.Kind switch
    {
        EventKind.Story => MapView.ColorOf(h.Faction),
        EventKind.Disaster => new(0.62f, 0.16f, 0.12f, 1),
        EventKind.Windfall => new(0.36f, 0.56f, 0.22f, 1),
        EventKind.Politics => new(0.50f, 0.36f, 0.62f, 1),
        _ => Rust,
    };

    private static string KindName(Happening h) => h.Def.Kind switch
    {
        EventKind.Story => h.Faction.Name,
        EventKind.Disaster => "Disaster",
        EventKind.Windfall => "Good fortune",
        EventKind.Politics => "Politics",
        _ => "A choice",
    };

    /// <returns>True if a card is up: other notices wait behind it.</returns>
    private bool DrawEvent(Renderer renderer, int w, int h)
    {
        if (_campaign.Player is null || _campaign.Pending.FirstOrDefault(x => x.Faction == _campaign.Player) is not { } e) return false;
        var font = HudFont.Size17;
        var line = font.Height + 2;
        var wide = Math.Min(640f, w - 40f);
        var inner = wide - 40;
        var text = Wrap(font, e.Text, inner);
        var answers = e.Choices.Select(c => (c, Lines: Wrap(font, c.Cannot is { } why ? $"{why}. " + string.Join(", ", c.Effects) : string.Join(", ", c.Effects), inner - 16))).ToArray();
        var height = 20 + line + 6 + HudFont.Display40.Height + 8 + text.Count * line + 14 + answers.Sum(a => 34 + a.Lines.Count * line + 10) + 10;
        var corner = new Vector2(MathF.Round((w - wide) / 2), MathF.Round(Math.Max(70, (h - height) / 2 - 40)));
        Banner(renderer, corner, new Vector2(wide, height), null);
        HudFont.Panel(renderer, _font, corner, new Vector2(wide, 6), KindColor(e), layer: 1);
        var y = corner.Y + 16;
        var where = e.County is { } county ? $", {county.Province.Name} County" : "";
        font.Draw(renderer, _font, $"{KindName(e)}{where}, day {(int)e.Day + 1}".ToUpperInvariant(), new Vector2(corner.X + 20, y), Faded, layer: 1);
        y += line + 6;
        var title = e.Title.ToUpperInvariant();
        HudFont.Display40.Draw(renderer, _font, title, new Vector2(MathF.Round(corner.X + (wide - HudFont.Display40.Measure(title)) / 2), y), Paper, layer: 1);
        y += HudFont.Display40.Height + 8;
        foreach (var l in text)
        {
            font.Draw(renderer, _font, l, new Vector2(corner.X + 20, y), Paper, layer: 1);
            y += line;
        }
        y += 14;
        for (var i = 0; i < answers.Length; i++)
        {
            var (choice, lines) = answers[i];
            var index = i;
            var key = $"{i + 1}";
            Button(renderer, new Vector2(corner.X + 20, y), new Vector2(inner, 30), choice.Label, choice.Cannot is null ? () => Choose(e, index) : null, right: key,
                tip: choice.Cannot is { } why ? $"Not now: {why}." : "What it does: " + string.Join(", ", choice.Effects) + ". [Event|About events]");
            y += 34;
            foreach (var l in lines)
            {
                font.Draw(renderer, _font, l, new Vector2(corner.X + 36, y), choice.Cannot is null ? Faded : Rust, layer: 1);
                y += line;
            }
            y += 10;
        }
        return true;
    }

    private void Choose(Happening e, int index)
    {
        _campaign.Answer(e, index); // the news line says what was chosen
    }
}

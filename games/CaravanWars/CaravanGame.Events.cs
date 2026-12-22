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
    /// <remarks>
    /// As in CK3: who and where in small capitals, the title, the story, then one button per answer. What an answer
    /// does is in its tooltip, not printed under it; an answer that cannot be taken now is greyed out and says why.
    /// </remarks>
    private bool DrawEvent(Renderer renderer, int w, int h)
    {
        if (_campaign.Player is null || _campaign.Pending.FirstOrDefault(x => x.Faction == _campaign.Player) is not { } e) return false;
        var font = HudFont.Plain18;
        var line = font.Height + 3;
        var wide = Math.Min(560f, w - 40f);
        const float pad = 28, button = 34;
        var inner = wide - pad * 2;
        var big = HudFont.Display40;
        var title = e.Title.ToUpperInvariant();
        if (big.Measure(title) > inner) big = HudFont.Display26;
        var text = Wrap(font, e.Text, inner);
        var height = 20 + HudFont.Size17.Height + 4 + big.Height + 12 + text.Count * line + 22 + e.Choices.Count * (button + 8) + 14;
        var corner = new Vector2(MathF.Round((w - wide) / 2), MathF.Round(Math.Max(70, (h - height) / 2 - 60)));
        Banner(renderer, corner, new Vector2(wide, height), null);
        HudFont.Panel(renderer, _font, corner, new Vector2(wide, 6), KindColor(e), layer: 1);
        var y = corner.Y + 20;
        var where = e.County is { } county ? $", {county.Province.Name} County" : "";
        var header = $"{KindName(e)}{where}".ToUpperInvariant();
        HudFont.Size17.Draw(renderer, _font, header, new Vector2(MathF.Round(corner.X + (wide - HudFont.Size17.Measure(header)) / 2), y), Faded, layer: 1);
        y += HudFont.Size17.Height + 4;
        big.Draw(renderer, _font, title, new Vector2(MathF.Round(corner.X + (wide - big.Measure(title)) / 2), y), Paper, layer: 1);
        y += big.Height + 12;
        foreach (var l in text)
        {
            font.Draw(renderer, _font, l, new Vector2(corner.X + pad, y), Paper, layer: 1);
            y += line;
        }
        y += 10;
        HudFont.Panel(renderer, _font, new Vector2(corner.X + pad, y), new Vector2(inner, 2), Band, layer: 1);
        y += 12;
        for (var i = 0; i < e.Choices.Count; i++)
        {
            var choice = e.Choices[i];
            var index = i;
            var does = string.Join(", ", choice.Effects);
            Button(renderer, new Vector2(corner.X + pad, y), new Vector2(inner, button), $"{i + 1}.  {choice.Label}", choice.Cannot is null ? () => Choose(e, index) : null, on: _autopilot && _autoPick == i,
                tip: "\u0001" + choice.Label + "\u0002" + (choice.Cannot is { } why ? $"Not now: {why}. It would: {does}." : $"{Capital(does)}. [Event|About events]"));
            y += button + 8;
        }
        return true;
    }

    private void Choose(Happening e, int index)
    {
        _campaign.Answer(e, index); // the news line says what was chosen
    }
}

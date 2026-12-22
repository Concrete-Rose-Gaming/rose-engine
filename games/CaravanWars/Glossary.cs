using CaravanWars.Sim;

namespace CaravanWars;

/// <summary>
/// The words the tooltips explain. A tooltip that mentions one in square brackets, [Influence], links it: hover the
/// word and its own tooltip opens beside it, which may link others in turn.
/// </summary>
public static class Glossary
{
    private static readonly Dictionary<string, string> Terms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Food"] = "What people and soldiers eat. Every [Army|army] eats some each day; recruiting costs it too. Farms grow it, if there are people to work them. With none left, troops desert.",
        ["Fuel"] = "Diesel, kerosene and alcohol from stills and old depots. Vehicles and aircraft burn it every day, and they cost it to build.",
        ["Scrap"] = "Salvaged metal, tools and parts: the price of buildings, repairs and anything with an engine. Scrapyards gather it.",
        ["Manpower"] = "People on your land who could fight for you. The pool is everyone of fighting age who trusts you enough to be asked; of them, so many are ready to serve at a time, and a little more of the pool becomes ready each day. Recruiting, signing up locals and filling [Brigade|brigades] all draw on the ready, and the men leave the counties they lived in. Losing land loses its people; see [Influence].",
        ["Training"] = "How well an army's soldiers know their trade, from raw recruits to veterans, who fight half again as well. Every real battle teaches those who come through it, winners more. Men who join mix in: a few recruits barely dilute veterans, many do. Most factions raise raw soldiers; the Board of Security trains its own longer and turns them out trained.",
        ["Commander"] = "The officer at the head of a brigade. Skills in attack, defence and logistics; a speciality that helps when the fight calls for it; and a personality. Loyal three ways: to you, which rises with victories and falls with defeats, hunger and neglect; to themselves; and to their soldiers. When loyalty to you runs out they act: the ambitious take their brigade with them.",
        ["Band"] = "A tribal brigade: fighters under their own chief, who stand with you as allies, not subordinates. They come from events, or from risings next door when your influence there is strong. They live off the land, take no recruits and no orders, and stay only while their chief is content: honor them with gifts.",
        ["Brigade"] = "A standing formation: so many squads of each kind. It starts with one squad and fills itself up from your [Manpower|manpower] wherever it stands on your own land in [Supply|supply] and out of battle, paying for every man as he comes. Losses are made good the same way.",
        ["Influence"] = "How much the people of a county trust a faction, from 0 to 100. It seeps across borders and grows with envoys. Enough of it lets you annex free land without a fight, makes [Capture|capturing] quicker, and decides who signs up as [Manpower|recruits].",
        ["Happiness"] = "How each people of a county feel, from 0 to 100: living standards, the [Levy|levy], being ruled by strangers or from far away, war and its dead, and what happened lately. Below 35 they grow restless, and [Anger] builds.",
        ["Anger"] = "Restless people organize. When enough of a county is angry it [Rising|rises], with neighbours who are nearly ready. Soldiers on the spot, relief or [Self-rule|self-rule] calm it.",
        ["Rising"] = "An angry county throws out its rulers and becomes a free state at war with them, with an army of its own. It can be beaten, win its peace, grow, or join a neighbour.",
        ["Self-rule"] = "A county that runs its own affairs pays half its taxes, but nobody there minds being ruled by strangers or from far away any more. It calms [Anger].",
        ["Levy"] = "The share of what people make that goes to your stores. Higher fills them faster and makes people poorer, and less [Happiness|happy].",
        ["Capture"] = "An army standing on enemy or free land takes it, zone by zone, after a few days. The town [Watch|watch] fights back first. [Influence] makes it quicker; the owner's loyal people make it slower.",
        ["Watch"] = "Each town keeps a watch of armed locals. It holds off small raids and must be beaten before a county can be [Capture|captured].",
        ["Army"] = "Soldiers and vehicles that march together. Select one and right-click a county to march. Foot soldiers cross a county in eight to ten hours, vehicles alone in about an hour on a good road. Armies eat [Food] and vehicles burn [Fuel].",
        ["Garrison"] = "Troops kept in a county to hold it. The Board of Security starts with garrisons in bases with forts and barracks across the state.",
        ["Opening peace"] = $"For the first {Rules.OpeningPeace:0} days nobody starts a new war, and for as long again they only attack a neighbour they clearly outmatch. The wars against the Board of Security begin on the first day.",
        ["Grief"] = "The war dead weigh on everyone. Grief lowers [Happiness] everywhere and fades slowly.",
        ["Supply"] = "An army far from its own land, or cut off from it, runs short and fights worse. At home it is always supplied. Keeping it costs a fifth more for every county its supplies cross that is not yours, and double once cut off; when the stores run dry, those far away desert first.",
        ["Opinion"] = "What one faction thinks of another, from -100 to 100. Shared borders, wars, gifts and events move it. Low opinion makes war likely and peace slow.",
        ["Event"] = "Every month or so something happens to each faction. You get a card with the answers, each showing what it does; the world waits until you choose.",
        ["Ticks"] = "The world moves an hour at a time. Speeds 1 to 5 run 2, 4, 8, 16 and 48 hours a second.",
    };

    public static string? Explain(string term) => Terms.TryGetValue(term, out var text) ? text : null;

    public static IEnumerable<string> All => Terms.Keys;
}

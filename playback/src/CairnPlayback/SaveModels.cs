using System.Reflection;
using CairnPlayback.Core;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace CairnPlayback;

/// <summary>
/// What a tape's save names, against this game's models, once <see cref="SaveCheck"/> found its shape right and before a run is made
/// of it (docs/SAFE-TO-OPEN.md section 4). The game takes an unknown card, relic, potion or modifier for a stand-in of its own,
/// which no recorded run had: the mod build check saw the same game and mods. And it sets any property of a model that a save's
/// <c>props</c> name, saved or not; those that are no <c>[SavedProperty]</c> are taken out here.
/// </summary>
internal static class SaveModels
{
    /// <summary>Throws <see cref="InvalidDataException"/> when the save names what this game has not. Returns the properties taken out.</summary>
    public static List<string> Require(SerializableRun save)
    {
        var unknown = new List<string>();
        var dropped = new List<string>();
        void Known<T>(ModelId? id, string what) where T : AbstractModel
        {
            if (id == null || ModelDb.GetByIdOrNull<AbstractModel>(id) is not T) unknown.Add($"{what} {TapeText.Plain(id?.ToString(), 60)}");
        }
        foreach (var act in save.Acts) Known<ActModel>(act.Id, "act");
        foreach (var m in save.Modifiers) { Known<ModifierModel>(m.Id, "modifier"); Clean(m.Id, m.Props, dropped, 0); }
        foreach (var p in save.Players)
        {
            Known<CharacterModel>(p.CharacterId, "character");
            foreach (var c in p.Deck) { Known<CardModel>(c.Id, "card"); Card(c, dropped, 0); }
            foreach (var r in p.Relics) { Known<RelicModel>(r.Id, "relic"); Clean(r.Id, r.Props, dropped, 0); }
            foreach (var x in p.Potions) Known<PotionModel>(x.Id, "potion");
        }
        if (unknown.Count > 0)
            throw new InvalidDataException($"this game does not have {string.Join(", ", unknown.Distinct().Take(3))}{(unknown.Distinct().Count() > 3 ? " and more" : "")}, which the save names");
        return dropped;
    }

    private static void Card(SerializableCard? card, List<string> dropped, int depth)
    {
        if (card == null || depth > 8) return;
        Clean(card.Id, card.Props, dropped, depth);
        if (card.Enchantment is { } e) Clean(e.Id, e.Props, dropped, depth);
    }

    private static void Clean(ModelId? id, SavedProperties? props, List<string> dropped, int depth)
    {
        if (props == null || id == null || ModelDb.GetByIdOrNull<AbstractModel>(id)?.GetType() is not { } type) return;
        bool Unsaved(string? name)
        {
            PropertyInfo? p;
            try { p = name == null ? null : type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic); }
            catch (AmbiguousMatchException) { p = null; }
            if (p == null || Attribute.IsDefined(p, typeof(SavedPropertyAttribute), true)) return false;
            dropped.Add($"{id}.{TapeText.Plain(name, 60)}");
            return true;
        }
        props.ints?.RemoveAll(x => Unsaved(x.name));
        props.bools?.RemoveAll(x => Unsaved(x.name));
        props.strings?.RemoveAll(x => Unsaved(x.name));
        props.intArrays?.RemoveAll(x => Unsaved(x.name));
        props.modelIds?.RemoveAll(x => Unsaved(x.name));
        props.cards?.RemoveAll(x => Unsaved(x.name));
        props.cardArrays?.RemoveAll(x => Unsaved(x.name));
        foreach (var c in props.cards ?? new()) Card(c.value, dropped, depth + 1);
        foreach (var a in props.cardArrays ?? new()) foreach (var c in a.value ?? Array.Empty<SerializableCard>()) Card(c, dropped, depth + 1);
    }
}

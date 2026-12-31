using System.Numerics;
using Meitou.Data.Fcs;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Items;
using Meitou.Simulation.Population;

namespace PickAFight;

/// <summary>
/// Takes the army's gear back when it is cleaned up: off whoever has it, out of chests and off the ground. All of it carries the fight's mark, wherever it
/// went. What was already turned into something else stays: gear sold to a shop, food eaten, a robotic limb that somebody wears.
/// </summary>
static class Loot
{
    /// <summary>How many things went from people and from chests, and how many from the ground.</summary>
    public static (int Taken, int Lying) TakeBack(World world, PopulationData data, string tag)
    {
        int taken = 0, lying = 0;
        bool Theirs(ItemInstance i) => i.TagOf(Mod.Name) == tag;

        // On the mouse: it is in no inventory just then.
        foreach (var seat in world.Players.Seats)
            if (seat.Held is { Item: { } held })
            {
                var at = world.Characters.TryResolveNext(seat.Held.Actor, out int h) ? world.Characters.Next[h].Position : default;
                if (held.Contents is { } inside) taken += Empty(inside, Theirs, i => world.GroundItems.Drop(i, at, 0), Theirs(held));
                if (Theirs(held)) { seat.Held = null; taken++; }
            }

        var people = world.Characters;
        for (int s = 0; s < people.HighWater; s++)
        {
            // Everybody, the dead too: a passer-by who took a sword can be robbed of it later.
            if (people.Cold(s) is not { Inventory: { } bag } c) continue;
            var at = people.Next[s].Position;
            bool worn = bag.Items.Any(i => Theirs(i) && InventoryCommands.IsEquipmentSection(i.Section));
            int gone = Empty(bag, i => Theirs(i) && !Fitted(c, i), i => { if (!bag.AddTo("main", i)) world.GroundItems.Drop(i, at, 0); }, false);
            if (gone == 0) continue;
            taken += gone;
            if (worn) CharacterRefresh.Refresh(data, c, CharacterRefreshKind.Equipment);
        }
        foreach (var box in world.Fixtures.All)
            if (box.Contents is { } inside) taken += Empty(inside, Theirs, i => { if (!inside.Add(i)) world.GroundItems.Drop(i, box.Position, 0); }, false);

        foreach (var machine in world.Machines.All)
            if (machine.Storage is { } inside) taken += Empty(inside, Theirs, i => { if (!inside.Add(i)) world.GroundItems.Drop(i, machine.Position, 0); }, false);

        foreach (var g in world.GroundItems.All.ToList())
        {
            bool theirs = Theirs(g.Item);
            if (g.Item.Contents is { } inside) lying += Empty(inside, Theirs, i => world.GroundItems.Drop(i, g.Position, 0), theirs);
            if (theirs && world.GroundItems.Take(g.Id) is not null) lying++;
        }
        return (taken, lying);
    }

    /// <summary>What they took from you or from somebody else does not go with them: it is laid down where they are. How many things that was.</summary>
    public static int LeaveBehind(World world, IEnumerable<CharacterId> army, string tag)
    {
        int left = 0;
        foreach (var id in army)
        {
            if (!world.Characters.TryResolveNext(id, out int s) || world.Characters.Cold(s) is not { Inventory: { } bag }) continue;
            var at = world.Characters.Next[s].Position;
            foreach (var i in bag.All().Where(i => i.TagOf(Mod.Name) != tag).ToList())
                // With a bag goes what is in it.
                if (bag.Remove(i)) { world.GroundItems.Drop(i, at, 0); left++; }
        }
        return left;
    }

    /// <summary>A robotic limb that is part of somebody now.</summary>
    static bool Fitted(CharacterCold c, ItemInstance i) =>
        i.Type == FcsRecordType.LimbReplacement && Enumerable.Range(0, 4).Any(k => c.Medical?.LimbPart(k)?.ReplacementItem == i);

    /// <summary>
    /// Takes their things out of an inventory and the bags in it. What is yours in a bag of theirs is kept: it goes to <paramref name="keep"/>, as it does
    /// when the whole inventory is <paramref name="going"/>.
    /// </summary>
    static int Empty(Inventory from, Func<ItemInstance, bool> theirs, Action<ItemInstance> keep, bool going)
    {
        int gone = 0;
        List<ItemInstance> yours = [];
        foreach (var i in from.Items.ToList())
        {
            bool goes = theirs(i);
            if (i.Contents is { } inside) gone += Empty(inside, theirs, goes ? yours.Add : keep, goes);
            if (goes) { from.Items.Remove(i); gone++; }
            else if (going) { from.Items.Remove(i); yours.Add(i); }
        }
        yours.ForEach(keep);
        return gone;
    }
}

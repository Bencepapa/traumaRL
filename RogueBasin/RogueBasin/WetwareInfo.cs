using System;
using System.Collections.Generic;

namespace RogueBasin
{
    /// <summary>
    /// What each wetware does, in the player's words. Keep the numbers in step with
    /// Player.CalculateAimBonus, CalculateMeleeAttackModifiersOnMonster, CalculateDamageModifierForAttacksOnPlayer and ApplyDamageToPlayer.
    /// </summary>
    public static class WetwareInfo
    {
        /// <summary>World clock ticks in one turn of a creature with normal speed (turn clock limit 400, speed 100)</summary>
        public const int TicksPerTurn = 4;

        public static int Level(Item item)
        {
            if (item is Items.ShieldWare) return ((Items.ShieldWare)item).level;
            if (item is Items.AimWare) return ((Items.AimWare)item).level;
            if (item is Items.BoostWare) return ((Items.BoostWare)item).level;
            return 1;
        }

        /// <summary>One line: for the message log when wetware is picked up or switched on. Null for other items.</summary>
        public static string Summary(Item item)
        {
            int level = Level(item);
            if (item is Items.ShieldWare)
                return $"Your shield absorbs {level + 1}x as much damage.";
            if (item is Items.AimWare)
                return $"Stand still and hold fire: up to +{level * 135}% ranged damage after 3 turns.";
            if (item is Items.BoostWare)
                return $"You act {level + 1}x as fast. Moving cuts incoming damage by {20 * (level + 1)}%. Shooting or throwing ends it.";
            if (item is Items.StealthWare)
                return "Enemies don't notice you until you attack.";
            if (item is Items.BioWare)
                return "Nanobodies filter the Arcology's toxins. They do not heal you.";
            return null;
        }

        /// <summary>The full rules, for the help window and the item menu.</summary>
        public static string Details(Item item)
        {
            int level = Level(item);
            string text = Summary(item);
            if (text == null) return null;

            if (item is Items.AimWare)
                text += " Without AimWare the same bonus is only 45%. Moving resets it.";
            else if (item is Items.BoostWare)
                text += $" Without BoostWare moving cuts damage by 20%. Hard cover takes off another 50%, so running behind cover can stop {(level >= 2 ? "all" : "most")} damage." +
                    $" Melee hits do +{50 * level}% damage and do not end the boost. After a shot or throw it recharges for 20 turns, after switching it off for 5.";
            else if (item is Items.StealthWare)
                text += " After an attack it recharges for 20 turns, after switching it off for 5.";
            else if (item is Items.BioWare)
                text += " Without it the Arcology costs you 5 HP every turn, past your shield. It does nothing on other levels.";

            int drain = ((IEquippableItem)item).GetEnergyDrain();
            return text + $" Uses {drain} energy per action: a full charge lasts {Game.Dungeon.Player.MaxEnergy / drain} actions. Only one wetware can be on at a time.";
        }
    }
}

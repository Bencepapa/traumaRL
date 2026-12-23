using System;
using System.Collections.Generic;
using System.Text;

namespace RogueBasin
{
    [System.Serializable] abstract public class UseableItemUseOnPickup : Item, IUseableItem
    {
        /// <summary>
        /// Applies the effect of the object
        /// </summary>
        /// <param name="user"></param>
        /// <returns>True if the object could be used</returns>
        public abstract bool Use(Creature user);

        /// <summary>
        /// If the object has been used up by a Use()
        /// </summary>
        public abstract bool UsedUp
        {
            get;
            set;
        }

        /// <summary>
        /// Why picking this up now would waste it, or null. A wasted item stays on the floor.
        /// </summary>
        public virtual string WastedReason(Player player)
        {
            return null;
        }

        public override bool OnPickup(Creature pickupCreature) {
            return Use(pickupCreature);
        }
    }
}

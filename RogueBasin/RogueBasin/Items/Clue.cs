using System;
using System.Collections.Generic;
using System.Text;
using libtcodWrapper;

namespace RogueBasin.Items
{
    [System.Serializable] public class Clue : Item
    {
        System.Drawing.Color color;
        [System.Runtime.Serialization.OptionalField] int colorArgb;
        string id = "";
        string parentId;

        GraphMap.Clue mapClue;

        public Clue(GraphMap.Clue mapClue)
        {
            Setup(mapClue);

            color = System.Drawing.Color.Magenta;
            colorArgb = color.ToArgb();
            /*
            //Map id to color
            switch (parentId)
            {
                case "red":
                    color = System.Drawing.Color.Red;
                    break;
                case "green":
                    color = System.Drawing.Color.Green;
                    break;
                case "blue":
                    color = System.Drawing.Color.Blue;
                    break;
                case "yellow":
                    color = System.Drawing.Color.Yellow;
                    break;
                case "escape":
                    color = System.Drawing.Color.Yellow;
                    break;
                case "self-destruct":
                    color = System.Drawing.Color.LimeGreen;
                    break;
            }*/
        }

        public Clue(GraphMap.Clue mapClue, System.Drawing.Color lockColour, string id)
        {
            Setup(mapClue);

            color = lockColour;
            colorArgb = color.ToArgb();
            this.id = id;

        }

        private void Setup(GraphMap.Clue mapClue)
        {
            this.mapClue = mapClue;

            if (mapClue.LockedDoor != null)
            {
                parentId = mapClue.LockedDoor.Id;
            }
            else
            {
                parentId = mapClue.LockedObjective.Id;
            }
        }

        public GraphMap.Clue MapClue
        {
            get { return mapClue;  }
        }

        public override int GetWeight()
        {
            return 10;
        }

        public string ClueDescription
        {
            get { return id; }
        }

        /// <summary>
        /// Id of the door or objective this clue is for
        /// </summary>
        public string ParentId
        {
            get { return parentId; }
        }

        /// <summary>
        /// Text for clues that have no name of their own, only a number
        /// </summary>
        public string ProgressDescription(int count)
        {
            int needed = mapClue.LockedDoor != null ? mapClue.LockedDoor.NumCluesRequired : mapClue.LockedObjective.NumCluesRequired;
            string progress = ": " + Math.Min(count, needed) + "/" + needed;

            switch (parentId)
            {
                case "medical-security":
                    return "Cameras destroyed" + progress;
                case "prime-self-destruct":
                    return "Computer nodes destroyed" + progress;
                case "self-destruct":
                    return "Reactor primed for self-destruct";
            }

            string name = parentId.Replace('-', ' ').Replace('_', ' ');
            return needed > 1 ? name + progress : name;
        }

        public override string SingleItemDescription
        {
            get { return id; }
        }

        public override string GroupItemDescription
        {
            get { return id; }
        }

        public override System.Drawing.Color GetColour()
        {
            var storedColor = colorArgb != 0 ? System.Drawing.Color.FromArgb(colorArgb) : color;
            return StringEquivalent.KeyCardDisplayColor(id, storedColor, System.Drawing.Color.Magenta);
        }

        protected override char GetRepresentation()
        {
            return (char)307;
        }

        public override bool UseHiddenName { get { return false; } }

        public override string HiddenSuffix
        {
            get
            {
                return "key";
            }
        }
    }
}

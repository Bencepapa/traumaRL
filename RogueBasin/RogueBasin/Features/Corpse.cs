using System.Drawing;
using System.Runtime.Serialization;

namespace RogueBasin.Features
{
    [System.Serializable] public class Corpse : DecorationFeature
    {
        char representation;
        Color representationColor;
        // Keep the intended color as a primitive across browser save/load. Old saves only have the Color field.
        [OptionalField] int representationArgb;

        public Corpse() : this((char)479, Color.White) { }

        public Corpse(char representation, Color representationColor)
        {
            this.representationColor = representationColor;
            representationArgb = representationColor.ToArgb();
            this.representation = representation;
        }

        protected override char GetRepresentation()
        {
            return representation;
        }

        public override Color RepresentationColor()
        {
            if (representationArgb != 0)
                return Color.FromArgb(representationArgb);
            if (representationColor.A != 0)
                return representationColor;
            // The station's robots and swarmers use dark red remains.
            return representation == (char)479 ? Color.White : Color.DarkRed;
        }

        public override string Description
        {
            get
            {
                return "Corpse";
            }
        }
    }
}

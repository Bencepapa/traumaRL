using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using libtcodWrapper;

namespace RogueBasin.Features
{
    [System.Serializable] public class StandardDecorativeFeature : DecorationFeature
    {
        char representation;
        System.Drawing.Color representationColour;

        public StandardDecorativeFeature(char representation, System.Drawing.Color representationColour)
        {
            this.representation = representation;
            this.representationColour = representationColour;
        }

        protected override char GetRepresentation()
        {
            return representation;
        }

        public override System.Drawing.Color RepresentationColor()
        {
            if ((representationColour.ToArgb() & 0xFFFFFF) != 0)
                return representationColour;

            // Browser saves can lose the stored color. The sprite still identifies its original palette entry.
            var decoration = DecorationFeatureDetails.decorationFeatures.Values
                .FirstOrDefault(entry => entry.representation == representation);
            return decoration?.colour ?? representationColour;
        }

        public override string Description
        {
            get
            {
                if (IsBlocking)
                    return "Hard cover";
                else
                    return "Soft cover";
            }
        }

    }
}

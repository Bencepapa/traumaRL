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

        public string ExamineName
        {
            get
            {
                foreach (var entry in DecorationFeatureDetails.decorationFeatures)
                {
                    if (entry.Value.representation != representation) continue;
                    var name = entry.Key.ToString().TrimEnd('1', '2', '3', '4', '5', '6', '7', '8', '9');
                    switch (name)
                    {
                        case "CoffeePC": return "Coffee machine";
                        case "DesktopPC": case "SquarePC": return "Computer terminal";
                        case "HumanCorpse": return "Human corpse";
                        case "CorpseinGoo": return "Corpse in sludge";
                        case "Filing": return "Filing cabinet";
                        case "MachinePart": return "Machine part";
                        case "WheelChair": return "Wheelchair";
                    }
                    return System.Text.RegularExpressions.Regex.Replace(name, "([a-z])([A-Z])", "$1 $2");
                }
                return "Decoration";
            }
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

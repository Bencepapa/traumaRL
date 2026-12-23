using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;

namespace RogueBasin
{
    [System.Serializable] class LibtcodColorFlags : TileEngine.TileFlags
    {
        Color foregroundColor;
        Color backgroundColor;
        static readonly Color transparentColor = Color.FromArgb(255, 0, 255);

        /// <summary>
        /// Colors as 0xRRGGBB. The background is -1 when it is transparent.
        /// </summary>
        internal readonly int ForegroundRgb;
        internal readonly int BackgroundRgb;

        /// <summary>
        /// Foreground color only
        /// </summary>
        /// <param name="foregroundColor"></param>
        public LibtcodColorFlags(System.Drawing.Color foregroundColor)
        {
            this.foregroundColor = foregroundColor;
            this.backgroundColor = transparentColor;
            ForegroundRgb = foregroundColor.ToArgb() & 0xFFFFFF;
            BackgroundRgb = -1;
        }

        /// <summary>
        /// Background color only
        /// </summary>
        public LibtcodColorFlags(System.Drawing.Color foregroundColor, System.Drawing.Color backgroundColor)
        {
            this.foregroundColor = foregroundColor;
            this.backgroundColor = backgroundColor;
            ForegroundRgb = foregroundColor.ToArgb() & 0xFFFFFF;
            BackgroundRgb = backgroundColor.A == 0 || backgroundColor == transparentColor ? -1 : backgroundColor.ToArgb() & 0xFFFFFF;
        }

        public System.Drawing.Color ForegroundColor {
            get { return foregroundColor; }
        }

        public System.Drawing.Color BackgroundColor
        {
            get { return backgroundColor; }
        }

    }
}

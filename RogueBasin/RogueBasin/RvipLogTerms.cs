/* RVIP: words that stand out in the station logs. The page colors them when it lays the text
   out, because a name can be split over two lines of the original 40-column text. */
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace RogueBasin
{
    static class RvipLogTerms
    {
        static readonly Color place = Color.FromArgb(0xFF, 0xD7, 0x5F);
        static readonly Color person = Color.FromArgb(0x8F, 0xD3, 0xFF);
        static readonly Color thing = Color.FromArgb(0xFF, 0xA8, 0x5C);

        // Places and objectives named in the hand-written quest logs.
        static readonly string[] places = { "arcology", "bridge", "reactor", "the Core", "upper decks", "escape pods", "secure vault", "security vault",
            "vault", "security station", "security office", "security closet", "trauma centre" };
        static readonly string[] things = { "antennae", "interface demodulator", "BioWare module", "BioWare", "computer nodes", "security cameras", "cameras",
            "critical key card", "self-destruct", "PORIS", "hacker" };
        static readonly string[] people = { "captain", "Sarge" };

        /// Each term once, with its color. Key cards come first: they use the color of their lock.
        public static Dictionary<string, Color> All(Dungeon dungeon)
        {
            var terms = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase);
            void Add(string text, Color color) { if (!string.IsNullOrWhiteSpace(text)) terms.TryAdd(text.Trim(), color); }

            var items = dungeon.Items.Concat(dungeon.Player.Inventory.Items).ToList();
            foreach (var card in items.OfType<Items.Clue>()) Add(card.ClueDescription, card.GetColour());
            foreach (var door in dungeon.Locks.Values.SelectMany(l => l).OfType<Locks.SimpleLockedDoor>())
                Add(door.KeyDescription, door.RepresentationColor());

            // Lower-case spellings first: the page matches a capitalised term only where the log has a capital too.
            foreach (var name in places) Add(name, place);
            foreach (var name in dungeon.DungeonInfo.LevelNaming.Values) Add(name, place);
            foreach (var name in things) Add(name, thing);
            foreach (var name in people) Add(name, person);
            foreach (var name in dungeon.DungeonInfo.CrewNames ?? NamesFromTitles(items)) Add(name, person);
            foreach (var item in items)
                if (item is IEquippableItem) Add(item.SingleItemDescription, thing);
            return terms;
        }

        // Runs saved before CrewNames existed: log titles are "--.--Surname Firstname DX:123.45--.--".
        static IEnumerable<string> NamesFromTitles(IEnumerable<Item> items)
        {
            foreach (var log in items.OfType<Items.Log>())
            {
                string title = log.LogEntry.title ?? "";
                int end = title.IndexOf(" DX:");
                if (end < 0) continue;
                foreach (var name in title.Substring(0, end).Trim(' ', '-', '.').Split(' ')) yield return name;
            }
        }
    }
}

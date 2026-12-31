using System;
using System.Collections.Generic;

namespace NpcsAlive.Village
{
    /// <summary>
    /// Norwegian names for villagers, free of game types: a first name, and for most a family name, either a farm
    /// name (Haugen, Berg) or a patronymic from a father's name (Olavsen, Olavsdatter). Avoids names already used.
    /// </summary>
    internal static class NorwegianNames
    {
        private static readonly string[] Male =
        {
            "Arne", "Asbjørn", "Bjørn", "Bård", "Eirik", "Einar", "Erlend", "Finn", "Frode", "Geir", "Gunnar", "Gudmund",
            "Halvard", "Harald", "Hallvard", "Håkon", "Ivar", "Jon", "Kjell", "Knut", "Leif", "Magnus", "Nils", "Odd",
            "Olav", "Ole", "Ragnar", "Rolf", "Rune", "Sigurd", "Sindre", "Snorre", "Steinar", "Sverre", "Svein", "Tor",
            "Torbjørn", "Torstein", "Trond", "Trygve", "Ulf", "Vidar", "Øystein", "Ottar", "Aslak", "Ketil", "Gaute",
            "Eivind", "Audun", "Arnfinn", "Torleif", "Hogne", "Brynjar", "Kolbjørn", "Sølve", "Anders", "Per", "Lars",
        };

        private static readonly string[] Female =
        {
            "Astrid", "Aslaug", "Bergljot", "Borghild", "Brynhild", "Dagny", "Eldrid", "Frøydis", "Gudrun", "Gunhild",
            "Guri", "Hallgerd", "Helga", "Hilde", "Ingeborg", "Ingrid", "Ragna", "Ragnhild", "Randi", "Ranveig", "Sigrid",
            "Sigrun", "Signe", "Solveig", "Synnøve", "Tora", "Torunn", "Tove", "Turid", "Unn", "Vigdis", "Åse", "Åshild",
            "Liv", "Kari", "Gro", "Ingunn", "Jorunn", "Oddny", "Rannveig", "Sunniva", "Ylva", "Embla", "Hedda", "Eira",
            "Tyra", "Ronja", "Idun", "Siri", "Marit", "Margit", "Kjersti", "Brita", "Ellisiv", "Dagrun", "Herdis",
        };

        private static readonly string[] Farms =
        {
            "Haugen", "Berg", "Bakken", "Dahl", "Lie", "Moen", "Strand", "Nygaard", "Solberg", "Lund", "Fjeld", "Brekke",
            "Aas", "Vik", "Holm", "Eide", "Sæther", "Rønning", "Hagen", "Myhre", "Stokke", "Tveit", "Rud", "Bråten",
            "Lien", "Nes", "Sandvik", "Hovland", "Grønli", "Kvamme", "Lunde", "Øvrebø", "Engen", "Furu", "Hauge",
            "Lyngstad", "Breivik", "Kleiven", "Skjeldal", "Tjønn", "Elvestad", "Vollan", "Rognstad", "Kalstad",
            "Stavang", "Torvund", "Fosse", "Gjerde", "Melby", "Haldorsen", "Øyen", "Sletten", "Bjørge", "Midtgard",
        };

        /// <summary>Share of villagers known by their first name only.</summary>
        public const double FirstNameOnlyShare = 0.25;

        /// <summary>
        /// A name not in <paramref name="used"/> (compared ignoring case), when one can be found; the caller adds it.
        /// </summary>
        public static string Generate(Random rng, ICollection<string> used)
        {
            var taken = new HashSet<string>(used, StringComparer.OrdinalIgnoreCase);
            for (int attempt = 0; attempt < 50; attempt++)
            {
                string name = Make(rng);
                if (!taken.Contains(name))
                {
                    return name;
                }
            }
            // Thousands of names are possible, so this is rare: tell same-named villagers apart as vanilla sagas
            // do, by a byname.
            string basis = Make(rng, fullName: true);
            foreach (string by in Bynames)
            {
                string name = basis + " " + by;
                if (!taken.Contains(name))
                {
                    return name;
                }
            }
            for (int n = 2; ; n++)
            {
                string name = basis + " " + n;
                if (!taken.Contains(name))
                {
                    return name;
                }
            }
        }

        private static readonly string[] Bynames =
        {
            "den Unge", "den Gamle", "den Sterke", "den Stille", "den Røde", "den Kloke", "den Lange", "den Glade",
        };

        private static string Make(Random rng, bool fullName = false)
        {
            bool female = rng.Next(2) == 0;
            string first = Pick(rng, female ? Female : Male);
            if (!fullName && rng.NextDouble() < FirstNameOnlyShare)
            {
                return first;
            }
            // About a third get a patronymic from a father's name; the rest a farm name.
            if (rng.Next(3) == 0)
            {
                return first + " " + Patronymic(Pick(rng, Male), female);
            }
            return first + " " + Pick(rng, Farms);
        }

        /// <summary>Olav → Olavsen / Olavsdatter; names ending in s take no extra s (Nils → Nilsen).</summary>
        public static string Patronymic(string father, bool female)
        {
            string stem = father.EndsWith("s") ? father : father + "s";
            if (female)
            {
                return stem + "datter";
            }
            return father.EndsWith("s") ? father + "en" : father + "sen";
        }

        /// <summary>Whether a name from <see cref="Generate"/> starts with a woman's first name.</summary>
        public static bool IsFemale(string name) => Array.IndexOf(Female, name.Split(' ')[0]) >= 0;

        private static string Pick(Random rng, string[] list) => list[rng.Next(list.Length)];
    }
}

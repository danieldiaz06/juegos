using System;
using System.Collections.Generic;
using System.Linq;

namespace MacWin.Juegos
{
    /// <summary>Made-up games for the README pictures (--demo, only with --shot), so they don't show anyone's library.</summary>
    static class Demo
    {
        public static List<Game> Games() => new[]
        {
            ("Costa Brava Rally", "steam", 1260, 0, true, "#D9622B", "#4A1C2E"), ("Faro del Norte", "epic", 540, 1, true, "#2B7FB8", "#12283F"),
            ("Reino de Musgo", "gog", 2310, 2, false, "#3F8F4E", "#14301F"), ("Órbita 9", "steam", 95, 4, false, "#6A4FC9", "#1B1540"),
            ("Ciudad de Papel", "pc", 320, 6, false, "#C99A2E", "#4A2F14"), ("Última Parada", "epic", 48, 9, false, "#B83A4B", "#331522"),
            ("Mareas", "ps4", 610, 12, false, "#1F9E97", "#0F3038"), ("Torre de Sal", "pc", 0, -1, false, "#8A8F9C", "#2A2D36"),
            ("Pixel Granja", "steam", 0, -1, false, "#6FAF3A", "#23401A"), ("Eco", "gog", 0, -1, false, "#C2559B", "#3A1638"),
        }.Select(x => new Game
        {
            Id = "demo:" + x.Item1, Name = x.Item1, Source = x.Item2, TintA = x.Item6, TintB = x.Item7,
            Data = new GameData { Minutes = x.Item3, LastPlayed = x.Item4 < 0 ? (DateTime?)null : DateTime.Now.AddDays(-x.Item4), Favorite = x.Item5 },
        }).ToList();
    }
}

// Ported from Win_AirMap 4a22780.
using Win_AirMap.Models;

namespace Win_JapanMap.Aircraft;

public static class AircraftVisualProfileFactory
{
    public static AircraftVisualProfile Create(AirlineType airlineType)
    {
        return airlineType switch
        {
            AirlineType.ANA => new("#f7fbff", "#d8e8f8", "#064f9e", "#26a8ff", "#e9fbff"),
            AirlineType.JAL => new("#fbfbfb", "#f2f2f2", "#c92127", "#e84a4f", "#fff4f4"),
            AirlineType.SKY => new("#f7fbff", "#d8e9ff", "#1863c8", "#44a9ff", "#edf7ff"),
            AirlineType.AIRDO => new("#f8fdff", "#d3f5ff", "#1ca9d2", "#74d9f5", "#effcff"),
            AirlineType.Solaseed => new("#f8fff9", "#d9f1df", "#14864a", "#42d47a", "#f0fff4"),
            AirlineType.StarFlyer => new("#f7f7f7", "#d6d6d6", "#171717", "#f2f2f2", "#ffffff"),
            AirlineType.Peach => new("#fff8ff", "#efd8ff", "#9c3fb4", "#f064c8", "#fff0fb"),
            AirlineType.Jetstar => new("#f7f7f7", "#d7dadd", "#2a2a2a", "#ff6c10", "#fff8ed"),
            AirlineType.Qatar => new("#f7f3f5", "#d8c5ce", "#7a1733", "#d4d4d4", "#fff8fb"),
            AirlineType.Emirates => new("#f8fbf8", "#dce4dd", "#087338", "#e12727", "#ffffff"),
            AirlineType.Singapore => new("#fff9ee", "#ead29a", "#c88916", "#f2b233", "#fff8df"),
            AirlineType.KoreanAir => new("#f8fbff", "#cfe3ff", "#215fc5", "#e5212f", "#ffffff"),
            AirlineType.VietnamAir => new("#fff9e8", "#e0b344", "#b98617", "#ffce54", "#fff2c0"),
            AirlineType.Philippine => new("#fff7e8", "#dfd099", "#17408b", "#e21c2a", "#fff0c4"),
            AirlineType.ChinaAir => new("#fff8fb", "#f0c8d5", "#e95a8a", "#ff95b6", "#fff0f6"),
            AirlineType.AirCanada => new("#f7f7f7", "#dedede", "#d71920", "#ff3b3f", "#ffffff"),
            AirlineType.American => new("#f7fbff", "#d6e0ec", "#1e78b7", "#d71920", "#ffffff"),
            AirlineType.AirNZ => new("#f4ffff", "#c7eeec", "#0a9f9c", "#49d6d0", "#ffffff"),
            AirlineType.SpringAir => new("#fbffea", "#e1f27a", "#bade14", "#d8ff29", "#ffffeb"),
            AirlineType.Asiana => new("#fff6f0", "#ead5c5", "#7d2234", "#d94c2b", "#fff7ed"),
            AirlineType.EVA => new("#f3fff8", "#cde8d8", "#006b4f", "#3bbf73", "#effff5"),
            AirlineType.TigerairTaiwan => new("#fff7e8", "#f0d1a3", "#f48b20", "#ffb13b", "#fff3d6"),
            AirlineType.CathayPacific => new("#f3fffc", "#cce8e3", "#006564", "#32b7aa", "#effffc"),
            AirlineType.HongKongExpress => new("#fff7ff", "#ead0ec", "#7b2db7", "#d956ff", "#fff0ff"),
            AirlineType.AirChina => new("#fff7f7", "#ead1d1", "#b51f2b", "#f04848", "#fff2f2"),
            AirlineType.ChinaEastern => new("#f7fbff", "#d0dbef", "#173e8f", "#e93f47", "#ffffff"),
            AirlineType.ChinaSouthern => new("#f7fbff", "#cfdff0", "#1a5a9f", "#5eb8ff", "#ffffff"),
            AirlineType.ShanghaiAirlines => new("#f8fbff", "#d6e0ef", "#315798", "#d92832", "#ffffff"),
            AirlineType.JuneyaoAir => new("#fff8f3", "#ead5c8", "#9b3a2f", "#d99a45", "#fff8ed"),
            AirlineType.TianjinAirlines => new("#f4fbff", "#cce5f2", "#0f6ba8", "#3fc2ff", "#effaff"),
            AirlineType.ThaiAirways => new("#fbf5ff", "#dec9ea", "#4b1f78", "#d5a927", "#fff9e0"),
            AirlineType.VietJetAir => new("#fff7ea", "#efd2b5", "#d71920", "#ffbf2e", "#fff3d4"),
            AirlineType.AirAsiaX => new("#fff6f6", "#efcccc", "#c4161c", "#ff4c4c", "#ffffff"),
            AirlineType.GarudaIndonesia => new("#f2fffc", "#c8e4df", "#007c89", "#4fc3c7", "#effffc"),
            AirlineType.TurkishAirlines => new("#fff8f8", "#ead2d2", "#c8102e", "#f04c5d", "#ffffff"),
            AirlineType.Lufthansa => new("#f7f9ff", "#ced8e8", "#05164d", "#f9ba00", "#fff6d8"),
            AirlineType.AirFrance => new("#f7fbff", "#d5dfef", "#002157", "#e31b23", "#ffffff"),
            AirlineType.BritishAirways => new("#f7fbff", "#d4dfef", "#1f4e9d", "#c8102e", "#ffffff"),
            AirlineType.SAS => new("#f7fbff", "#d6e2f2", "#003a70", "#59a7df", "#ffffff"),
            AirlineType.ITA => new("#f4fbff", "#c8e6f0", "#0077c8", "#009246", "#ffffff"),
            AirlineType.Finnair => new("#f7fbff", "#d8e4f4", "#003580", "#5aa7ff", "#ffffff"),
            AirlineType.United => new("#f7fbff", "#d2e2f4", "#0033a0", "#6bb6ff", "#ffffff"),
            AirlineType.Delta => new("#f7fbff", "#d6e0ec", "#0b2341", "#c8102e", "#ffffff"),
            AirlineType.Hawaiian => new("#fff7fb", "#ebd0df", "#4b165f", "#db2977", "#fff0f7"),
            AirlineType.Qantas => new("#fff8f8", "#ead1d1", "#e4002b", "#ff6b6b", "#ffffff"),
            AirlineType.Scoot => new("#fffbea", "#eadf9a", "#f3d03e", "#101820", "#fff8cf"),
            AirlineType.Ground => new("#ffbe37", "#d58d21", "#5f6368", "#ffe28a", "#fff7cf"),
            _ => new("#f4f6f7", "#d6dde1", "#7b8790", "#b6c2c9", "#ffffff")
        };
    }
}

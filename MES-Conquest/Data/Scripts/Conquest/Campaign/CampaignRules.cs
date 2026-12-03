using System.Globalization;

namespace Conquest
{
    // Stage 03 preserves existing forecast balance; Stage 04 replaces category caps.
    internal static class CampaignRules
    {
        public const int MaxHistoryHours=1024, MineLimit=16, FortLimit=12, FrontierDuration=3;
        public const long StartingCredits=500000, HqIncome=50000, MineCost=250000, MineIncome=100000,
            MineUpkeep=10000, FortCost=400000, FortUpkeep=5000;
        public const double MaxLink=20000, FrontierStep=2500, Clearance=500;
        public static string Money(long value){return value.ToString("N0",CultureInfo.InvariantCulture)+" SC";}
        public static string Number(double value){return value.ToString("R",CultureInfo.InvariantCulture);}
    }
}

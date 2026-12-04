using System.Globalization;

namespace Conquest
{
    // Timeline bound and shared geographic constants; installation balance lives in AssetCatalogue.
    internal static class CampaignRules
    {
        public const int MaxHistoryHours=1024;
        public const int MaxPlannedSites=22, MaxFrontierForts=8;
        public const long StartingCredits=780000;
        public const double MaxLink=20000, FrontierStep=6000, Clearance=500;
        public const double HeadquartersSpacing=20000, MilitaryBaseSpacing=10000, MineSpacing=5000, FortSpacing=5000, SiteSpacing=3000;
        public static string Money(long value){return value.ToString("N0",CultureInfo.InvariantCulture)+" SC";}
        public static string Number(double value){return value.ToString("R",CultureInfo.InvariantCulture);}
    }
}

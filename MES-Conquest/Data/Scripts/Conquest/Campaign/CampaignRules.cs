using System.Globalization;

namespace Conquest
{
    // Timeline bound and shared geographic constants; installation balance lives in AssetCatalogue.
    internal static class CampaignRules
    {
        public const int MaxHistoryHours=1024;
        public const long StartingCredits=500000;
        public const double MaxLink=20000, FrontierStep=2500, Clearance=500;
        public static string Money(long value){return value.ToString("N0",CultureInfo.InvariantCulture)+" SC";}
        public static string Number(double value){return value.ToString("R",CultureInfo.InvariantCulture);}
    }
}

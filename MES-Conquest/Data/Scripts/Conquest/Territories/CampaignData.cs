using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    public sealed class CampaignData
    {
        public int Version = 1;
        public const int StarterVersion=2, StarterSlots=12;
        public const double StarterRadius=5000;
        public bool Starter { get { return Version==StarterVersion; } }
        public long PlanetId;
        public double Radius, CentreX, CentreY, CentreZ;
        public bool VictoryObjectivesInitialized, VictoryAchieved;
        public int VictoryObjectiveCount, VictoryControlledCount, VictoryUnassignedCount;
        public string VictoryWinner = "";
        public List<TerritoryRecord> Territories = new List<TerritoryRecord>();
    }

    public sealed class TerritoryRecord
    {
        public int Id;
        public double X, Y, Z;
        public long FactionId;
        public string AssignedTag = "";
        public bool PrimaryEnemy, StrategicHeadquarters, HasHeadquarters;
        public bool VictoryObjective;
        public bool HqCommissioned; // Verified physical ownership, retained through snapshot streaming.
        public double HqX, HqY, HqZ;
        public double ClaimX,ClaimY,ClaimZ;
        public Vector3D ClaimDirection(){return new Vector3D(ClaimX,ClaimY,ClaimZ);}
        public long HqSurveyAttempts; // Additive cursor for resumable missing-site surveys.
        // Additive fields: older Stage 01 saves default to dormant.
        public string HqPrefab = "";
        public long HqGridId;
        public bool HqSpawnPending, HqUnloading, HqProtected, HqBlocked;
        public string HqBaseline = ""; // Legacy field retained for save compatibility.
        public string HqSnapshot = "";
        public bool CoreInstalled, CoreInstallFailed;
        public int CoreInstallRevision;
        public int CoreX, CoreY, CoreZ;
        public long CapturedBy, CapturedFaction, CapturePendingBy, CapturePendingFaction;
        public string CapturedTag = "", CapturePendingTag = "";
        public Vector3D Seed() { return new Vector3D(X, Y, Z); }
        public Vector3D Headquarters() { return new Vector3D(HqX, HqY, HqZ); }
    }

    internal enum Relation { Unassigned, Friendly, Neutral, Hostile, Player, Missing }
}

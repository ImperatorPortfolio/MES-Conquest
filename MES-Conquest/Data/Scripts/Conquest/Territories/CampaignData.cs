using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    public sealed class CampaignData
    {
        public int Version = 1;
        public long PlanetId;
        public double Radius, CentreX, CentreY, CentreZ;
        public List<TerritoryRecord> Territories = new List<TerritoryRecord>();
    }

    public sealed class TerritoryRecord
    {
        public int Id;
        public double X, Y, Z;
        public long FactionId;
        public string AssignedTag = "";
        public bool PrimaryEnemy, StrategicHeadquarters, HasHeadquarters;
        public double HqX, HqY, HqZ;
        public Vector3D Seed() { return new Vector3D(X, Y, Z); }
        public Vector3D Headquarters() { return new Vector3D(HqX, HqY, HqZ); }
    }

    internal enum Relation { Unassigned, Friendly, Neutral, Hostile, Player, Missing }
}

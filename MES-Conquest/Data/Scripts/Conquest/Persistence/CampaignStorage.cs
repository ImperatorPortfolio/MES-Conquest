using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRageMath;

namespace Conquest
{
    internal static class CampaignStorage
    {
        private const string Key = "MES_CONQUEST_EARTH_V1";
        public static CampaignData Load()
        {
            string xml;
            if (!MyAPIGateway.Utilities.GetVariable<string>(Key, out xml)) return null;
            if (string.IsNullOrWhiteSpace(xml)) throw new InvalidOperationException("Saved campaign is empty; refusing to overwrite.");
            var data = MyAPIGateway.Utilities.SerializeFromXML<CampaignData>(xml);
            if (data == null || (data.Version != 1 && data.Version != CampaignData.StarterVersion) || data.PlanetId == 0 || !(data.Radius > 0))
                throw new InvalidOperationException("Invalid saved campaign; refusing to regenerate.");
            return data;
        }

        public static void Validate(CampaignData data, EarthPlanet planet, SphericalTerritories geometry)
        {
            if (data.PlanetId != planet.Entity.EntityId || !(Math.Abs(data.Radius - planet.Radius) <= 0.01) ||
                !(Vector3D.DistanceSquared(new Vector3D(data.CentreX, data.CentreY, data.CentreZ), planet.Centre) <= 1))
                throw new InvalidOperationException("Saved campaign belongs to a different planet.");
            var hqs = new HashSet<long>();
            var owners=new HashSet<long>();
            for (int i = 0; i < data.Territories.Count; i++)
            {
                var r = data.Territories[i];
                if(data.Starter&&r.FactionId!=0&&!owners.Add(r.FactionId))throw new InvalidOperationException("Duplicate starter faction.");
                if (r.HasHeadquarters)
                {
                    var offset = r.Headquarters() - planet.Centre;
                    double length = offset.Length();
                    if (!(length >= planet.MinimumRadius - 10 && length <= planet.MaximumRadius + 10) ||
                        (!data.Starter && geometry.Classify(offset) != i) || r.FactionId == 0)
                        throw new InvalidOperationException("Invalid saved HQ for region " + r.Id);
                    if(data.Starter)
                    {
                        Vector3D d=r.ClaimDirection();
                        if(!(Math.Abs(d.LengthSquared()-1)<1e-8)||Vector3D.Dot(d,Vector3D.Normalize(offset))<1-1e-8||
                            (r.HqCommissioned&&r.HqGridId==0&&string.IsNullOrEmpty(r.HqSnapshot)))
                            throw new InvalidOperationException("Invalid starter claim for "+r.Id);
                        for(int j=0;j<i;j++)
                            if(data.Territories[j].HasHeadquarters&&Vector3D.Dot(d,data.Territories[j].ClaimDirection())>Math.Cos(2*CampaignData.StarterRadius/planet.Radius))
                                throw new InvalidOperationException("Overlapping starter claims.");
                    }
                }
                if (r.StrategicHeadquarters && (!r.HasHeadquarters || !hqs.Add(r.FactionId)))
                    throw new InvalidOperationException("Invalid strategic HQ designation.");
            }
        }

        public static void Save(CampaignData data)
        {
            MyAPIGateway.Utilities.SetVariable<string>(Key, MyAPIGateway.Utilities.SerializeToXML(data));
        }
    }
}

using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using SpaceEngineers.Game.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace Conquest
{
    public sealed class GalaxyMarket
    {
        public long Id,Faction,World,Grid,SafeZone;
        public int Cell=-1;
        public string Name,Kind;
        public Vector3D Position;
        public bool SectorRegistered;
        internal GalaxyMarket Copy()
        {return new GalaxyMarket{Id=Id,Faction=Faction,World=World,Grid=Grid,SafeZone=SafeZone,Cell=Cell,
            Name=Name,Kind=Kind,Position=Position,SectorRegistered=SectorRegistered};}
    }

    internal static class GalaxyMarketCatalog
    {
        internal static void Locate(GalaxyCampaignSave s,GalaxyMarket market)
        {
            market.World=0;market.Cell=-1;
            double near=double.MaxValue;
            GalaxyWorld closest=null;double altitude=0;
            foreach(var w in s.Worlds)
            {
                double d=Vector3D.Distance(w.Centre,market.Position)-w.Radius;
                if(Math.Abs(d)<near){near=Math.Abs(d);altitude=d;closest=w;}
            }
            if(closest==null)return;
            bool surface=market.Kind=="Outpost"||market.Kind=="Safe zone";
            if(surface&&near<=Math.Max(1600,closest.Radius*.14))
            {
                market.World=closest.Id;
                market.Cell=TerritorialControl.Region(Vector3D.Normalize(market.Position-closest.Centre));
            }
            else if(market.Kind=="OrbitalStation"&&altitude>=0&&altitude<=Math.Max(180000,closest.Radius*3))
                market.World=closest.Id;
        }

        // Every native station gets one stable registration. In a mature save an
        // established rival sector stays intact: the station is a trade enclave.
        internal static bool Merge(GalaxyCampaignSave s,GalaxyMarket market)
        {
            if(market==null||market.Id==0||market.Faction==0)return false;
            Locate(s,market);
            var prior=s.Markets.Find(x=>x.Id==market.Id);
            bool edited=false;
            if(prior==null){prior=market;s.Markets.Add(prior);edited=true;}
            else if(prior.Grid!=market.Grid||prior.SafeZone!=market.SafeZone)
            {
                prior.Grid=market.Grid;prior.SafeZone=market.SafeZone;edited=true;
            }
            if(prior.SectorRegistered||prior.Cell<0)return edited;
            int owner=GalaxyFronts.Slot(s,prior.Faction);
            if(owner<0||s.Factions[owner].Player||s.Factions[owner].Defeated)return edited;
            var w=GalaxyCampaignRules.Find(s,prior.World);if(w==null)return edited;
            if(w.Control[prior.Cell]==-1)w.Control[prior.Cell]=owner;
            prior.SectorRegistered=true;return true;
        }

        internal static bool Overlaps(GalaxyCampaignSave s,Vector3D point,double range)
        {return s.Markets.Exists(m=>Vector3D.DistanceSquared(m.Position,point)<range*range);}

        internal static GalaxyMarket Local(GalaxyCampaignSave s,long world,int cell)
        {return s.Markets.Find(m=>m.World==world&&m.Cell==cell);}

        internal static List<GalaxyMarket> ReadNative(bool loadedSafeZones)
        {
            var markets=new List<GalaxyMarket>();
            var factions=MyAPIGateway.Session.Factions;
            foreach(var f in factions.Factions.Values)
            {
                if(f==null||!f.IsEveryoneNpc())continue;
                foreach(var station in f.Stations)
                {
                    if(station==null||station.Id==0)continue;
                    markets.Add(new GalaxyMarket{Id=station.Id,Faction=f.FactionId,Grid=station.StationEntityId,SafeZone=station.SafeZoneEntityId,
                        Name=string.IsNullOrEmpty(station.Name)?f.Tag+" trade station":station.Name,
                        Position=station.Position,Kind=station.Type.ToString()});
                }
            }

            if(!loadedSafeZones)return markets;
            var grids=new HashSet<IMyEntity>();var blocks=new List<IMySlimBlock>();
            MyAPIGateway.Entities.GetEntities(grids,e=>e is IMyCubeGrid&&!e.MarkedForClose&&((IMyCubeGrid)e).IsStatic);
            foreach(var e in grids)
            {
                if(markets.Exists(m=>m.Grid==e.EntityId))continue;
                var grid=(IMyCubeGrid)e;
                blocks.Clear();grid.GetBlocks(blocks,b=>b.FatBlock is IMySafeZoneBlock);
                foreach(var b in blocks)
                {
                    var zone=b.FatBlock as IMySafeZoneBlock;
                    if(zone==null||!zone.IsSafeZoneEnabled()||zone.OwnerId==0)continue;
                    var f=factions.TryGetPlayerFaction(zone.OwnerId);
                    if(f==null||!f.IsEveryoneNpc())continue;
                    var point=zone.GetPosition();
                    if(markets.Exists(m=>m.Faction==f.FactionId&&Vector3D.DistanceSquared(m.Position,point)<1000*1000))continue;
                    markets.Add(new GalaxyMarket{Id=zone.EntityId,Faction=f.FactionId,Grid=e.EntityId,SafeZone=zone.EntityId,
                        Position=point,Name=grid.DisplayName,Kind="Safe zone"});
                }
            }
            return markets;
        }
    }

    internal static class GalaxyProcurement
    {
        internal const long HeadquartersCost=220000;
        internal static void Authorize(GalaxyCampaignSave s,bool existing)
        {
            foreach(var h in s.Sites)
            {
                if(h.SpawnAuthorized||s.Factions[h.Owner].Player)continue;
                var owner=s.Factions[h.Owner];
                if(existing){h.SpawnAuthorized=true;continue;} // Existing scenario assets were already commissioned.
                if(owner.Defeated||owner.Credits<HeadquartersCost)continue;
                owner.Credits-=HeadquartersCost;h.SpawnAuthorized=true;h.SpawnCost=HeadquartersCost;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using VRageMath;

namespace Conquest
{
    // Strategic selection only. This class never buys a carrier, spawns a
    // grid, edits ownership, or substitutes strategic geometry for proof.
    internal static class GalaxyNpcExpeditionPlanner
    {
        private const int LandingShortlist=8;
        private sealed class Origin
        {
            internal GalaxyWorld World;
            internal GalaxyOperation Port;
            internal int FriendlyEdges,ThreatEdges,ThreatenedSectors,Holding;
            internal long OperatingCost;
        }
        private sealed class Landing
        {
            internal int Cell,Score,NeutralEdges,ThreatEdges,FriendlyEdges;
        }
        private sealed class RouteChoice
        {
            internal GalaxyWorld World;
            internal Origin From;
            internal List<Landing> Cells;
            internal double Distance;
            internal int Score;
            internal long OperatingReserve;
        }

        internal static bool TryChooseTarget(GalaxyCampaignSave s,int owner,long missionCost,
            out long launchPort,out long destination,out int cell,out string rationale,Func<long,bool> authorizedPort=null)
        {
            launchPort=destination=0;cell=-1;rationale=null;
            if(s==null||!s.PlayEnabled||!s.GroundRules||s.Winner>=0||owner<0||owner>=s.Factions.Count||
                s.Worlds.Count<2||missionCost<=0||missionCost>long.MaxValue-1000000000||s.Expeditions==null||
                s.Expeditions.Exists(r=>r.Owner==owner&&GalaxyExpeditions.Open(r)))return false;
            var faction=s.Factions[owner];
            if(faction.Player||faction.Defeated||!GalaxyOperations.CanPay(faction,missionCost))return false;
            var origins=Origins(s,owner,authorizedPort);
            if(origins.Count==0)return false;

            // Roll once per destination, not once per candidate cell; a large
            // pool of nearly identical neutral sectors cannot buy extra rolls.
            var routes=new List<RouteChoice>();
            foreach(var w in s.Worlds)
            {
                if(GalaxyGroundControl.Grounded(s,w,owner))continue;
                var origin=BestOrigin(s,owner,origins,w,missionCost);
                if(origin==null)continue;
                var cells=LandingCells(s,owner,w);
                if(cells.Count==0)continue;
                origin.Cells=cells;
                origin.Score+=cells[0].Score/3;
                routes.Add(origin);
            }
            if(routes.Count==0)return false;
            routes.Sort((a,b)=>a.World.Id.CompareTo(b.World.Id));
            int best=int.MinValue;
            foreach(var route in routes)best=Math.Max(best,route.Score);
            int total=0;
            foreach(var route in routes)total+=Weight(route.Score,best,36);
            uint roll=GalaxyCampaignRules.RandomKey(s.Seed,faction.NativeId,s.Turn,61421);
            int draw=(int)(roll%(uint)total);
            RouteChoice selected=null;
            foreach(var route in routes)
            {
                draw-=Weight(route.Score,best,36);
                if(draw<0){selected=route;break;}
            }
            if(selected==null)return false;

            int top=selected.Cells[0].Score;total=0;
            foreach(var landing in selected.Cells)total+=Weight(landing.Score,top,24);
            uint pick=GalaxyCampaignRules.RandomKey(s.Seed,selected.World.Id,faction.NativeId,s.Turn*47L+7259);
            draw=(int)(pick%(uint)total);
            Landing result=null;
            foreach(var landing in selected.Cells)
            {
                draw-=Weight(landing.Score,top,24);
                if(draw<0){result=landing;break;}
            }
            if(result==null)return false;
            launchPort=selected.From.Port.Id;destination=selected.World.Id;cell=result.Cell;
            rationale=GalaxyCampaignRules.Profiles[faction.Profile]+" / "+selected.From.World.Name+
                " launch #"+launchPort+" -> "+selected.World.Name+" sector "+(cell+1)+
                " / "+Math.Round(selected.Distance/1000).ToString("N0",CultureInfo.InvariantCulture)+" km"+
                " / "+result.NeutralEdges+" neutral, "+result.ThreatEdges+" hostile adjacent"+
                " / "+selected.OperatingReserve.ToString("N0",CultureInfo.InvariantCulture)+" local reserve after mission";
            return true;
        }

        private static int Weight(int score,int top,int width)
        {
            int value=width+score-top;
            return value<=0?0:value*value;
        }

        private static List<Origin> Origins(GalaxyCampaignSave s,int owner,Func<long,bool> authorizedPort)
        {
            var result=new List<Origin>();
            foreach(var port in s.Operations)
            {
                if(port.Owner!=owner||port.Kind!=(int)InstallationKind.OrbitalPort||port.Paid<=0||
                    port.Disabled||port.Standby||port.OrePending||port.Ready>s.Turn)continue;
                var w=GalaxyCampaignRules.Find(s,port.World);
                if(w==null||port.Home<0||port.Home>=w.Control.Length||w.Control[port.Home]!=owner||
                    !GalaxyProduction.Active(s,w,port)||!ConnectedHQ(s,w,owner,port.Home)||
                    GalaxyProduction.Jobs(s,port.Id,w.Id,owner,port.Home)>=
                        GalaxyProduction.Slots(InstallationKind.OrbitalPort,GalaxyFacilityBalance.Level(port))*2)continue;
                if(authorizedPort!=null&&!authorizedPort(port.Id))continue;

                var row=new Origin{World=w,Port=port};
                foreach(int next in GalaxyCampaignRules.Neighbours(port.Home))
                {
                    if(next<0||w.Control[next]<0)continue;
                    if(w.Control[next]==owner)row.FriendlyEdges++;
                    else if(Hostile(s,owner,w.Control[next]))row.ThreatEdges++;
                }
                bool directSiege=false;
                foreach(var siege in s.Sieges)
                {
                    if(siege.World!=w.Id||siege.Defender!=owner||siege.Updated<s.Turn-1)continue;
                    row.ThreatenedSectors++;
                    if(siege.Cell==port.Home){directSiege=true;break;}
                }
                if(directSiege||row.ThreatEdges>1&&row.FriendlyEdges==0)continue;
                foreach(int held in w.Control)if(held==owner)row.Holding++;
                foreach(var installation in s.Operations)
                    if(installation.World==w.Id&&installation.Owner==owner&&GalaxyOperations.Facility(installation)&&
                        GalaxyFacilityBalance.Active(s,w,installation))
                        row.OperatingCost+=GalaxyFacilityBalance.Upkeep(installation);
                result.Add(row);
            }
            return result;
        }

        // Local "Supplied" can be satisfied by the production facility itself;
        // interplanetary expeditions also need an HQ in its actual friendly chain.
        private static bool ConnectedHQ(GalaxyCampaignSave s,GalaxyWorld w,int owner,int start)
        {
            var eligible=new bool[w.Control.Length];bool found=false;
            foreach(var h in s.Sites)
            {
                if(h.World!=w.Id||h.Owner!=owner||h.Cell<0||h.Cell>=eligible.Length||w.Control[h.Cell]!=owner||
                    !h.Legacy&&(!h.SpawnAuthorized||h.SpawnCost<=0))continue;
                eligible[h.Cell]=true;found=true;
            }
            if(!found)return false;
            var seen=new bool[eligible.Length];var chain=new Queue<int>();
            chain.Enqueue(start);seen[start]=true;
            while(chain.Count>0)
            {
                int cell=chain.Dequeue();
                if(eligible[cell])return true;
                foreach(int at in GalaxyCampaignRules.Neighbours(cell))
                    if(at>=0&&!seen[at]&&w.Control[at]==owner){seen[at]=true;chain.Enqueue(at);}
            }
            return false;
        }
        private static RouteChoice BestOrigin(GalaxyCampaignSave s,int owner,List<Origin> origins,GalaxyWorld destination,long missionCost)
        {
            RouteChoice choice=null;int profile=s.Factions[owner].Profile;
            foreach(var from in origins)
            {
                if(from.World.Id==destination.Id)continue;
                double travel=Math.Max(0,Vector3D.Distance(from.World.Centre,destination.Centre)-from.World.Radius-destination.Radius);
                if(double.IsNaN(travel)||double.IsInfinity(travel))continue;
                int distanceBand=(int)Math.Min(18,Math.Ceiling(travel/750000.0));
                long cushion=Math.Max(35000,from.OperatingCost*2)+
                    Math.Min(135000,from.ThreatenedSectors*18000L+from.ThreatEdges*12000L)+distanceBand*5000L;
                if(!GalaxyOperations.CanPay(s.Factions[owner],missionCost+cushion))continue;
                int safety=from.FriendlyEdges*6-from.ThreatEdges*12-Math.Min(30,from.ThreatenedSectors*6);
                if(profile==4)safety+=from.FriendlyEdges*3-from.ThreatEdges*5;
                int score=40+safety+Math.Min(12,from.Holding)-distanceBand*(profile==1?3:profile==4?6:5);
                if(choice!=null&&(score<choice.Score||score==choice.Score&&from.Port.Id>=choice.From.Port.Id))continue;
                choice=new RouteChoice{World=destination,From=from,Distance=travel,Score=score,OperatingReserve=cushion};
            }
            return choice;
        }

        private static List<Landing> LandingCells(GalaxyCampaignSave s,int owner,GalaxyWorld w)
        {
            var list=new List<Landing>();int profile=s.Factions[owner].Profile;
            var reserved=new HashSet<int>();
            foreach(var route in s.Expeditions)
                if(route.Destination==w.Id&&GalaxyExpeditions.Open(route))reserved.Add(route.DestinationCell);
            var activeSectors=new bool[w.Control.Length];
            foreach(var facility in s.Operations)
                if(facility.World==w.Id&&GalaxyOperations.Facility(facility))
                    activeSectors[facility.Home]=true;
            var markets=new bool[w.Control.Length];
            foreach(var market in s.Markets)
                if(market.World==w.Id&&market.Cell>=0&&market.Cell<markets.Length)
                    markets[market.Cell]=true;
            int localKnownMarkets=0;
            foreach(var have in markets)if(have)localKnownMarkets++;
            for(int cell=0;cell<w.Control.Length;cell++)
            {
                if(w.Control[cell]>=0||reserved.Contains(cell)||activeSectors[cell]||
                    GalaxyFronts.Site(s,w.Id,cell)!=null||markets[cell])continue;
                var p=new Landing{Cell=cell,Score=24};
                int nearbyMarket=0,neutralApproach=0;
                foreach(int side in GalaxyCampaignRules.Neighbours(cell))
                {
                    if(side<0||side==cell)continue;
                    if(markets[side])nearbyMarket++;
                    int faction=w.Control[side];
                    if(faction<0){p.NeutralEdges++;if(!reserved.Contains(side))neutralApproach++;}
                    else if(Hostile(s,owner,faction))p.ThreatEdges++;
                    else if(s.Diplomacy[owner*s.Factions.Count+faction]>0)p.FriendlyEdges++;
                }
                if(p.ThreatEdges>1&&p.NeutralEdges==0&&p.FriendlyEdges==0)continue;
                p.Score+=p.NeutralEdges*(profile==1?9:5)+p.FriendlyEdges*(profile==3?7:4)-
                    p.ThreatEdges*(profile==4?17:12);
                if(profile==2)p.Score+=neutralApproach*3; // room for later paid production, never imaginary ore
                if(profile==3)p.Score+=nearbyMarket*8+Math.Min(8,localKnownMarkets*2);
                if(profile==4&&p.ThreatEdges==0)p.Score+=8;
                if(profile==5)p.Score+=p.NeutralEdges*2+Math.Min(6,nearbyMarket*3);
                if(w.Influence!=null&&w.Influence[cell]==owner)p.Score+=9;
                // Seeded order avoids favoring low-numbered sectors in the shortlist.
                uint order=GalaxyCampaignRules.RandomKey(s.Seed,w.Id,cell,s.Factions[owner].NativeId);
                p.Score+= (int)(order%5);
                list.Add(p);
            }
            list.Sort((a,b)=>{int score=b.Score.CompareTo(a.Score);return score!=0?score:a.Cell.CompareTo(b.Cell);});
            var workable=new List<Landing>();
            // Bounded strategic spacing probes. The native survey must still
            // find real voxel terrain and a stationary fit for the actual HQ.
            int examined=0;
            foreach(var landing in list)
            {
                if(examined++>=LandingShortlist)break;
                if(PlanningSite(s,w,landing.Cell))workable.Add(landing);
            }
            return workable;
        }
        private static bool PlanningSite(GalaxyCampaignSave s,GalaxyWorld w,int cell)
        {
            var root=TerritorialControl.Centre(cell);
            for(int i=0;i<33&&i<SurfaceSiteSurvey.Count;i++)
            {
                var d=SurfaceSiteSurvey.Direction(root,i,w.Radius);
                var p=w.Centre+d*w.Radius;
                if(TerritorialControl.Region(d)==cell&&GalaxyCampaignRules.Separated(s,w,p)&&
                    GalaxyOperations.FacilityLocationAllowed(s,w,p))return true;
            }
            return false;
        }
        private static bool Hostile(GalaxyCampaignSave s,int a,int b)
        {return a!=b&&b>=0&&s.Diplomacy[a*s.Factions.Count+b]<0;}
    }
}

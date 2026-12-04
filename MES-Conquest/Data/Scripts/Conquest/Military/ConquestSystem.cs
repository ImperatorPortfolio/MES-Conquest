using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    // Asset ownership is separate from jurisdiction. Transfer preserves ID,
    // coordinates, investment and condition; no free annexation.
    internal sealed class ConquestSystem
    {
        private readonly double radius;
        public ConquestSystem(double radius){this.radius=radius;}
        private bool Clear(CampaignState s,CampaignColony c,ForecastFrontier h)
        {foreach(var other in s.Colonies)if(other!=c&&!h.Disjoint(other.PendingHolding??other.Holding,radius,CampaignRules.Clearance))return false;return true;}
        private static bool HasFort(CampaignColony c,Vector3D p)
        {foreach(var a in c.Assets)if(a.Kind==InstallationKind.FrontierFort&&a.Operational&&(a.Direction-p).LengthSquared()<1e-14)return true;return false;}
        private void Revalidate(CampaignState s,CampaignColony c)
        {
            var old=c.Holding;
            if(old.IsEmpty)return;
            if(old.IsCap)
            {
                if(c.Assets.Exists(a=>a.Kind==InstallationKind.Headquarters&&a.Operational&&(a.Direction-old.Centre).LengthSquared()<1e-14))return;
            }
            else
            {
                var points=new List<Vector3D>();foreach(var p in old.Points)if(HasFort(c,p))points.Add(p);
                if(points.Count==old.Points.Length)return;
                c.PendingHolding=null;
                var h=ForecastFrontier.Create(old.Centre,points.ToArray(),radius,CampaignRules.MaxLink);
                if(h!=null&&Clear(s,c,h)){c.Holding=h;return;}
            }
            c.PendingHolding=null;
            var cap=ForecastFrontier.Starter(c.Centre,radius);
            bool enclosed=!old.IsCap;
            if(enclosed)foreach(var n in old.Normals)if(Vector3D.Dot(n,c.Centre)<Math.Sin(cap.Radius/radius)-1e-9){enclosed=false;break;}
            c.Holding=enclosed&&Clear(s,c,cap)?cap:ForecastFrontier.Empty(c.Centre,radius);
        }
        private void Extend(CampaignState s,CampaignColony c,Installation site)
        {
            if(site.Kind!=InstallationKind.FrontierFort||c.Holding.IsCap||c.Holding.IsEmpty||c.Holding.Contains(site.Direction)||c.PendingHolding!=null)return;
            var old=c.Holding;ForecastFrontier best=null;
            for(int i=0;i<old.Points.Length;i++)
            {
                var points=new List<Vector3D>(old.Points);points.Insert(i+1,site.Direction);
                var h=ForecastFrontier.Create(old.Centre,points.ToArray(),radius,CampaignRules.MaxLink);
                if(h!=null&&h.Encloses(old,radius)&&Clear(s,c,h)&&(best==null||h.Area>best.Area))best=h;
            }
            if(best!=null){c.Holding=best;s.Record(CampaignEventKind.FrontierCommissioned,c,area:best.Area,detail:"Captured fort legally extends commissioned frontier");}
        }
        public void Capture(CampaignState s,CampaignColony winner,CampaignColony loser,Installation site,InstallationBattle battle)
        {
            int index=loser.Assets.FindIndex(a=>a.Id==site.Id);
            if(index<0||loser.Assets[index].OwnerId!=loser.Id)throw new InvalidOperationException("Invalid capture target");
            loser.Assets.RemoveAt(index);
            if(loser.PendingHolding!=null&&site.Kind==InstallationKind.FrontierFort)
                foreach(var p in loser.PendingHolding.Points)if((p-site.Direction).LengthSquared()<1e-14){loser.PendingHolding=null;break;}
            var transferred=site.Transfer(winner.Id,InfrastructureCapacity.SupplyDemand(winner,site.Direction,site.Definition,1));
            winner.Assets.Add(transferred);
            MaterialStock stock;
            if(loser.SiteStock.TryGetValue(site.Id,out stock))
            {
                loser.SiteStock.Remove(site.Id);winner.SiteStock.Add(site.Id,stock);
            }
            if(site.Kind==InstallationKind.Mine)
                winner.SurveyedDeposits[ResourceEconomy.Cell(site.Direction)]=site.Direction;
            loser.Knowledge.Put(new Sighting(site.Id,winner.Id,winner.Slot,winner.Tag,site.Name,SightingKind.Installation,site.Level,site.Direction,s.Hour));
            winner.Knowledge.Put(new Sighting(site.Id,winner.Id,winner.Slot,winner.Tag,site.Name,SightingKind.Installation,site.Level,site.Direction,s.Hour));
            s.Record(CampaignEventKind.InstallationCaptured,winner,loser,asset:transferred,subject:battle.Id,location:site.Direction,detail:"Occupation verified; previous projects cancelled; damage retained");
            var war=s.Wars[(int)battle.WarId-1];if(war.Attacker==winner.Id)war.AttackerCaptures++;else war.DefenderCaptures++;s.Wars[(int)battle.WarId-1]=war;
            for(int i=0;i<s.Wars.Count;i++)
            {
                var w=s.Wars[i];if(!w.Active||w.ObjectiveId!=site.Id)continue;
                w.ObjectiveSecuredHour=w.Attacker==winner.Id?s.Hour:0;s.Wars[i]=w;
            }
            TerritorialControl.Capture(s,winner,loser,site);
            if(site.Id!=loser.CapitalId)StrategicFacilities.CapturePersonnel(s,winner,loser,Math.Max(0,battle.DefenseInfantryLost/3));
            var old=loser.Holding;
            if(site.Id==loser.CapitalId)Surrender(s,loser,winner,"Supreme command headquarters captured");
            else Revalidate(s,loser);
            if(old!=loser.Holding)s.Record(CampaignEventKind.FrontierLost,loser,winner,area:loser.Holding.Area,subject:battle.Id,location:site.Direction,detail:"Lost control points; frontier revalidated");
            Extend(s,winner,transferred);
        }
        public void Surrender(CampaignState s,CampaignColony c,CampaignColony victor,string reason)
        {
            if(c.Defeated)return;c.Defeated=true;c.Holding=ForecastFrontier.Empty(c.Centre,radius);c.PendingHolding=null;c.FrontierStatus="Surrendered";
            TerritorialControl.Annex(s,c,victor);
            StrategicFacilities.Release(s,c);
            c.Prospect=new ProspectingOrder();c.Freight.Clear();c.SiteStock.Clear();
            // Mark formations rather than removing them during battle resolution.
            for(int i=0;i<c.Forces.Count;i++){var f=c.Forces[i];f.From=f.To=f.Position(s.Hour,radius);f.Order=FormationOrder.Destroyed;c.Forces[i]=f;}
            foreach(var scout in c.Scouts)s.Record(CampaignEventKind.ScoutLost,c,subject:scout.Id,location:scout.Position,detail:"Faction surrendered");c.Scouts.Clear();
            for(int i=c.Assets.Count-1;i>=0;i--){var a=c.Assets[i];if(a.Garrison>0)s.Decisions.Add(c.Tag+" GARRISON surrendered asset="+a.Id+" infantry="+a.Garrison);if(a.Level==0||a.Id!=c.CapitalId&&a.Kind!=InstallationKind.MilitaryBase)c.Assets.RemoveAt(i);else c.Assets[i]=a.StandDown();}
            int ci=DiplomacySystem.Index(s,c.Id);
            for(int j=0;j<s.Colonies.Count;j++)if(s.WarIds[ci,j]!=0)
            {
                long id=s.WarIds[ci,j];var w=s.Wars[(int)id-1];w.EndHour=s.Hour;w.Winner=s.Colonies[j].Id;w.Outcome="Surrender";s.Wars[(int)id-1]=w;
                s.WarIds[ci,j]=s.WarIds[j,ci]=0;s.Relations[ci,j]=s.Relations[j,ci]=0;
                s.Record(CampaignEventKind.WarConcluded,s.Colonies[j],c,subject:id,location:c.Centre,detail:"Opponent surrendered");
            }
            s.Record(CampaignEventKind.FactionSurrendered,c,victor,location:c.Centre,detail:reason);
        }
        public void ResolveCommandCollapse(CampaignState s)
        {
            foreach(var c in s.Colonies)
            {
                if(c.Defeated)continue;
                var capital=c.Assets.Find(a=>a.Id==c.CapitalId);
                if(capital==null||capital.Integrity>0){c.CommandDisabledHours=0;c.CommandBreachBy=0;continue;}
                if(c.CommandBreachBy==0)continue;
                c.CommandDisabledHours++;
                if(c.CommandDisabledHours<24||c.Credits>c.Doctrine.Reserve||c.Freight.Count>0)continue;
                int victim=DiplomacySystem.Index(s,c.Id),enemy=DiplomacySystem.Index(s,c.CommandBreachBy);
                if(enemy<0||s.Colonies[enemy].Defeated||s.WarIds[victim,enemy]==0)continue;
                int relief=capital.Garrison;
                foreach(var f in c.Forces)
                    if(f.Strength>0&&f.Order!=FormationOrder.Destroyed&&f.Order!=FormationOrder.Training&&
                        ForecastFrontier.Distance(f.Position(s.Hour,radius),capital.Direction,radius)<=18000)
                        relief+=f.Strength;
                if(relief>=16)continue;
                Surrender(s,c,s.Colonies[enemy],"Capital breached for 24 hours with no funds, supply or relief force");
            }
        }

        public void Reconcile(CampaignState s,ForceSystem forces,DiplomacySystem diplomacy)
        {
            for(int actor=0;actor<s.Colonies.Count;actor++)
            {
                var c=s.Colonies[actor];if(c.Defeated)continue;
                var own=new Dictionary<long,Installation>();var committed=new Dictionary<long,int>();foreach(var a in c.Assets)own.Add(a.Id,a);
                foreach(var f in c.Forces){Installation home;int count;if(f.Order==FormationOrder.Destroyed||f.Strength<=0||!own.TryGetValue(f.HomeId,out home)||ForceSystem.Support(home)==0)continue;committed.TryGetValue(f.HomeId,out count);committed[f.HomeId]=count+1;}
                for(int i=0;i<c.Forces.Count;i++)
                {
                    var f=c.Forces[i];if(f.Order==FormationOrder.Destroyed||f.Strength<=0)continue;
                    Installation home;
                    if(!own.TryGetValue(f.HomeId,out home)||ForceSystem.Support(home)==0)
                    {
                        Vector3D position=f.Position(s.Hour,radius);Installation replacement=null;double best=double.PositiveInfinity;
                        int enemy=DiplomacySystem.Index(s,f.MissionFaction);
                        if(enemy<0)for(int j=0;j<s.Colonies.Count;j++)if(j!=actor&&s.Colonies[j].Holding.Contains(position)){enemy=j;break;}
                        if(f.Order!=FormationOrder.Training)foreach(var a in c.Assets)
                        {
                            int used;committed.TryGetValue(a.Id,out used);if(used>=ForceSystem.Support(a)||a.Integrity==0)continue;
                            double distance=ForecastFrontier.Distance(position,a.Direction,radius);
                            if(DiplomacySystem.TravelHours(position,a.Direction,radius)>f.Supply||!diplomacy.RouteAllowed(s,actor,enemy,position,a.Direction))continue;
                            if(replacement==null||distance<best||distance==best&&a.Id<replacement.Id){replacement=a;best=distance;}
                        }
                        if(replacement==null){f.From=f.To=position;f.Order=FormationOrder.Destroyed;c.Forces[i]=f;continue;}
                        int count;committed.TryGetValue(replacement.Id,out count);committed[replacement.Id]=count+1;
                        f.HomeId=replacement.Id;f.Home=replacement.Direction;f.TargetId=0;f.MissionWar=0;f.MissionFaction=0;f.BattleId=0;
                        forces.Travel(ref f,f.Home,s.Hour,FormationOrder.Return);c.Forces[i]=f;
                        s.Record(CampaignEventKind.FormationRebased,c,asset:replacement,force:f,location:position,detail:"Supporting base lost; existing formation withdraws to available base");continue;
                    }
                    if(f.MissionWar==0&&(f.Order==FormationOrder.Patrol||f.Order==FormationOrder.Reinforce||f.Order==FormationOrder.Investigate)&&(!c.Holding.Contains(f.Home)||!c.Holding.Contains(f.To)))
                    {f.TargetId=0;forces.Travel(ref f,f.Home,s.Hour,FormationOrder.Return);c.Forces[i]=f;continue;}
                    Installation target;
                    if(f.TargetId!=0&&f.MissionFaction==0&&f.BattleId==0&&(!own.TryGetValue(f.TargetId,out target)||!target.Operational))
                    {f.TargetId=0;forces.Travel(ref f,f.Home,s.Hour,FormationOrder.Return);c.Forces[i]=f;}
                }
            }
        }
    }
}

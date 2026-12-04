using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    internal enum BattlePhase { Engaged, Occupying, Captured, Repelled, Withdrawn }
    internal struct InstallationBattle
    {
        public long Id,WarId,Attacker,Defender,AssetId;
        public string AssetName;
        public Vector3D Direction;
        public int Started,Ended,EngagementHours,OccupationHours,Integrity,AttackStrength,DefenseStrength,AttackInfantryLost,AttackRoversLost,DefenseInfantryLost,DefenseRoversLost,Attackers,Defenders,AttackSupply,DefenseSupply;
        public BattlePhase Phase;
        public bool Active {get{return Ended==0;}}
        public string AuditLine()
        {return "battle="+Id+" war="+WarId+" attacker="+Attacker+" defender="+Defender+" asset="+AssetId+" phase="+Phase+" started="+Started+" ended="+Ended+" engagement="+EngagementHours+" occupation="+OccupationHours+" integrity="+Integrity+" attackStrength="+AttackStrength+" defenseStrength="+DefenseStrength+" attackers="+Attackers+" defenders="+Defenders+" supplyA="+AttackSupply+" supplyD="+DefenseSupply+" lossesA="+AttackInfantryLost+","+AttackRoversLost+" lossesD="+DefenseInfantryLost+","+DefenseRoversLost;}
    }
    // One active siege per installation. Arrivals join after movement; the
    // first engagement is the following hour. This resolver owns all losses.
    internal sealed class BattleSystem
    {
        public const int MinimumEngagement=2,OccupationHours=2,MinimumGarrison=2;
        private readonly double radius;
        private readonly ConquestSystem conquest;
        public BattleSystem(double radius){this.radius=radius;conquest=new ConquestSystem(radius);reconIndex=new SphericalIndex<ReconTarget>(radius,ReconEngagementRange);}
        public const double ReconEngagementRange=250;
        private struct ReconTarget {public CampaignColony Colony;public ReconScout Scout;}
        private readonly SphericalIndex<ReconTarget> reconIndex;
        private readonly List<ReconTarget> reconHits=new List<ReconTarget>();
        private readonly HashSet<long> engagedRecon=new HashSet<long>();
        // Endpoint contact only: no fictitious kills from sweeping a historical route.
        private void EngageRecon(CampaignState s,DiplomacySystem diplomacy)
        {
            reconIndex.Clear();engagedRecon.Clear();bool any=false;
            foreach(var c in s.Colonies)if(!c.Defeated)foreach(var scout in c.Scouts)if(scout.Active&&scout.Remaining==0)
            {reconIndex.Add(scout.Position,new ReconTarget{Colony=c,Scout=scout});any=true;}
            if(!any)return;
            for(int actor=0;actor<s.Colonies.Count;actor++)
            {
                var c=s.Colonies[actor];if(c.Defeated)continue;
                bool atWar=false;for(int j=0;j<s.Colonies.Count;j++)if(s.WarIds[actor,j]!=0){atWar=true;break;}
                if(!atWar)continue;
                for(int i=0;i<c.Forces.Count;i++)
                {
                    var f=c.Forces[i];if(f.Order!=FormationOrder.Patrol&&f.Order!=FormationOrder.Guard&&f.Order!=FormationOrder.Investigate&&f.Order!=FormationOrder.Reinforce&&f.Order!=FormationOrder.Expedition)continue;
                    int reserved=Math.Max(0,f.ArrivalHour-s.Hour)+DiplomacySystem.TravelHours(f.To,f.Home,radius)+(f.Order==FormationOrder.Expedition?4:f.Order==FormationOrder.Patrol||f.Order==FormationOrder.Reinforce?2:0);
                    if(f.Supply<=reserved||f.Strength<=0)continue;
                    var position=f.Position(s.Hour,radius);reconIndex.Query(position,reconHits);
                    ReconTarget chosen=new ReconTarget();double best=double.PositiveInfinity;int enemy=-1;
                    foreach(var hit in reconHits)
                    {
                        if(hit.Colony==c||engagedRecon.Contains(hit.Scout.Id)||hit.Scout.Integrity<=0)continue;
                        int j=DiplomacySystem.Index(s,hit.Colony.Id);if(j<0||s.WarIds[actor,j]==0)continue;
                        if(!diplomacy.RouteAllowed(s,actor,j,position,hit.Scout.Position))continue;
                        var sight=c.Knowledge.Find(hit.Scout.Id);
                        if(sight==null||sight.Hour!=s.Hour||sight.OwnerId!=hit.Colony.Id||sight.Kind!=SightingKind.Scout)continue;
                        double distance=(position-hit.Scout.Position).LengthSquared();
                        if(chosen.Scout==null||distance<best||distance==best&&hit.Scout.Id<chosen.Scout.Id){chosen=hit;best=distance;enemy=j;}
                    }
                    if(chosen.Scout==null)continue;
                    var target=chosen.Scout;engagedRecon.Add(target.Id);f.Supply--;c.Forces[i]=f;
                    int damage=Math.Min(target.Integrity,Math.Min(100,10+2*f.Strength));target.Integrity-=damage;target.Returning=true;target.Interrupted=true;
                    DiplomacySystem.NoteOperation(s,s.WarIds[actor,enemy]);
                    s.Record(CampaignEventKind.ReconEngaged,c,chosen.Colony,force:f,subject:target.Id,location:target.Position,detail:"Damage="+damage+" integrity="+target.Integrity+" war="+s.WarIds[actor,enemy]);
                    if(target.Integrity==0)
                    {
                        s.Record(CampaignEventKind.ScoutDestroyed,c,chosen.Colony,force:f,subject:target.Id,location:target.Position,detail:"Vehicle destroyed; crew accounting not yet implemented; no salvage credited");
                        chosen.Colony.Scouts.Remove(target);
                    }
                }
            }
        }
        private struct AssetRef {public int Owner;public Installation Asset;}
        private readonly Dictionary<long,AssetRef> sites=new Dictionary<long,AssetRef>();
        private readonly List<int> attack=new List<int>(),defend=new List<int>();
        private readonly HashSet<int> changed=new HashSet<int>();
        public static bool UnderSiege(CampaignState s,long asset){return s.ActiveBattles.ContainsKey(asset);}
        public static int Defense(InstallationKind kind,int tier)
        {return (kind==InstallationKind.Headquarters||kind==InstallationKind.MilitaryBase?14:kind==InstallationKind.FrontierFort?10:4)*tier;}
        public static void Loss(ref MilitaryFormation f,int power,out int infantry,out int rovers)
        {
            infantry=Math.Min(f.Infantry,Math.Max(0,power)/2);
            int rest=Math.Max(0,power-infantry*2);
            if(power>0&&infantry==0&&f.Infantry>0){infantry=1;rest=0;}
            int vehicleDamage=f.VehicleDamage+rest;
            rovers=Math.Min(f.Rovers,vehicleDamage/8);
            f.Infantry-=infantry;f.Rovers-=rovers;f.VehicleDamage=f.Rovers>0?vehicleDamage%8:0;f.Strength=f.Infantry+8*f.Rovers;
        }
        private void Return(CampaignState s,CampaignColony c,int i,ForceSystem forces)
        {
            var f=c.Forces[i];if(f.Order==FormationOrder.Destroyed||f.Strength<=0){f.Order=FormationOrder.Destroyed;c.Forces[i]=f;return;}
            f.BattleId=0;forces.Travel(ref f,f.Home,s.Hour,FormationOrder.Return);c.Forces[i]=f;
        }
        private void End(CampaignState s,ref InstallationBattle b,BattlePhase phase,CampaignColony a,CampaignColony d,ForceSystem forces)
        {
            b.Phase=phase;b.Ended=s.Hour;s.ActiveBattles.Remove(b.AssetId);
            foreach(int i in attack)Return(s,a,i,forces);
            foreach(int i in defend)Return(s,d,i,forces);
            s.Record(phase==BattlePhase.Captured?CampaignEventKind.BattleWon:CampaignEventKind.BattleEnded,a,d,subject:b.Id,location:b.Direction,detail:b.AuditLine());
        }
        public void Advance(CampaignState s,ForceSystem forces,DiplomacySystem diplomacy)
        {
            changed.Clear();EngageRecon(s,diplomacy);
            bool arrivals=false,losses=false,changedOwnership=false;
            foreach(var c in s.Colonies)foreach(var f in c.Forces){arrivals|=f.Order==FormationOrder.ExpeditionGuard;losses|=f.Order==FormationOrder.Destroyed||f.Strength<=0;}
            conquest.ResolveCommandCollapse(s);
            foreach(var c in s.Colonies)if(c.Defeated&&c.Forces.Count>0){losses=true;break;}
            if(s.ActiveBattles.Count==0&&!arrivals&&!losses)return;
            sites.Clear();
            for(int i=0;i<s.Colonies.Count;i++)foreach(var a in s.Colonies[i].Assets)sites.Add(a.Id,new AssetRef{Owner=i,Asset=a});
            for(int i=0;i<s.Colonies.Count;i++)
            {
                var c=s.Colonies[i];if(c.Defeated)continue;
                for(int k=0;k<c.Forces.Count;k++)
                {
                    var f=c.Forces[k];if(f.Order!=FormationOrder.ExpeditionGuard||f.BattleId!=0)continue;
                    AssetRef target;int j=DiplomacySystem.Index(s,f.MissionFaction);
                    if(j<0||s.WarIds[i,j]!=f.MissionWar||s.Colonies[j].Defeated||!sites.TryGetValue(f.TargetId,out target)||target.Owner!=j||!target.Asset.Operational||
                        ForecastFrontier.Distance(f.To,target.Asset.Direction,radius)>1||f.Supply<=DiplomacySystem.TravelHours(f.To,f.Home,radius))
                    {Return(s,c,k,forces);s.Record(CampaignEventKind.ExpeditionRecalled,c,j<0?null:s.Colonies[j],force:f,location:f.To,detail:"Objective unavailable or insufficient siege supply");continue;}
                    int bi;
                    if(!s.ActiveBattles.TryGetValue(f.TargetId,out bi))
                    {
                        if(f.Supply<DiplomacySystem.TravelHours(f.To,f.Home,radius)+MinimumEngagement+OccupationHours){Return(s,c,k,forces);continue;}
                        var b=new InstallationBattle{Id=s.Battles.Count+1,WarId=f.MissionWar,Attacker=c.Id,Defender=s.Colonies[j].Id,AssetId=target.Asset.Id,AssetName=target.Asset.Name,Direction=target.Asset.Direction,Started=s.Hour,Integrity=target.Asset.Integrity,Phase=BattlePhase.Engaged};
                        bi=s.Battles.Count;s.Battles.Add(b);s.ActiveBattles.Add(b.AssetId,bi);
                        s.Record(CampaignEventKind.BattleStarted,c,s.Colonies[j],asset:target.Asset,force:f,subject:b.Id,location:b.Direction,detail:"Assault reached installation");
                    }
                    var existing=s.Battles[bi];
                    if(existing.Attacker!=c.Id||existing.WarId!=f.MissionWar){Return(s,c,k,forces);continue;}
                    f.BattleId=existing.Id;f.Order=FormationOrder.Battle;f.ArrivalHour=s.Hour;c.Forces[k]=f;
                    s.Record(CampaignEventKind.BattleJoined,c,s.Colonies[j],force:f,subject:existing.Id,location:existing.Direction,detail:"Assault formation arrived");
                }
            }
            var indices=new List<int>();foreach(var pair in s.ActiveBattles)indices.Add(pair.Value);indices.Sort();
            foreach(int bi in indices)
            {
                changed.Add(bi);
                var b=s.Battles[bi];int ai=DiplomacySystem.Index(s,b.Attacker),di=DiplomacySystem.Index(s,b.Defender);
                var a=s.Colonies[ai];var d=s.Colonies[di];attack.Clear();defend.Clear();
                for(int i=0;i<a.Forces.Count;i++)if(a.Forces[i].BattleId==b.Id&&a.Forces[i].Order==FormationOrder.Battle)attack.Add(i);
                for(int i=0;i<d.Forces.Count;i++)if(d.Forces[i].BattleId==b.Id&&d.Forces[i].Order==FormationOrder.Battle)defend.Add(i);
                AssetRef target;
                if(s.WarIds[ai,di]!=b.WarId||!sites.TryGetValue(b.AssetId,out target)||target.Owner!=di||d.Defeated||a.Defeated)
                {End(s,ref b,BattlePhase.Withdrawn,a,d,forces);s.Battles[bi]=b;continue;}
                var site=target.Asset;
                for(int i=0;i<d.Forces.Count;i++)
                {
                    var f=d.Forces[i];if(f.BattleId!=0||f.Order==FormationOrder.Training||f.Order==FormationOrder.Destroyed||f.Order==FormationOrder.Return||f.MissionWar!=0)continue;
                    if(ForecastFrontier.Distance(f.Position(s.Hour,radius),site.Direction,radius)>1||f.Supply<=DiplomacySystem.TravelHours(site.Direction,f.Home,radius))continue;
                    f.From=f.To=site.Direction;f.BattleId=b.Id;f.Order=FormationOrder.Battle;f.ArrivalHour=s.Hour;f.TargetId=site.Id;f.MissionFaction=0;d.Forces[i]=f;defend.Add(i);
                    s.Record(CampaignEventKind.BattleJoined,d,a,force:f,subject:b.Id,location:b.Direction,detail:"Defensive formation arrived");
                }
                // Reserve return supplies before engaging; no negative supply.
                for(int i=attack.Count-1;i>=0;i--){var f=a.Forces[attack[i]];if(f.Supply<=DiplomacySystem.TravelHours(f.To,f.Home,radius)||f.Strength<=0){Return(s,a,attack[i],forces);attack.RemoveAt(i);}}
                for(int i=defend.Count-1;i>=0;i--){var f=d.Forces[defend[i]];if(f.Supply<=DiplomacySystem.TravelHours(f.To,f.Home,radius)||f.Strength<=0){Return(s,d,defend[i],forces);defend.RemoveAt(i);}}
                int ap=0,dp=0;foreach(int i in attack)ap+=a.Forces[i].Strength;foreach(int i in defend)dp+=d.Forces[i].Strength;
                b.AttackStrength=ap;b.DefenseStrength=dp+site.Garrison+Defense(site.Kind,site.Level)*site.Integrity/100;b.Attackers=attack.Count;b.Defenders=defend.Count;b.Integrity=site.Integrity;
                b.AttackSupply=0;b.DefenseSupply=0;foreach(int i in attack)b.AttackSupply+=a.Forces[i].Supply;foreach(int i in defend)b.DefenseSupply+=d.Forces[i].Supply;
                if(ap<=0){End(s,ref b,BattlePhase.Repelled,a,d,forces);s.Battles[bi]=b;continue;}
                if(s.Hour==b.Started){s.Battles[bi]=b;continue;}
                int incoming=Math.Max(0,b.DefenseStrength),attackLoss=incoming==0?0:Math.Max(1,incoming/Math.Max(1,attack.Count*4));
                int defenseLoss=Math.Max(1,ap/Math.Max(1,defend.Count*4));
                foreach(int i in attack){var f=a.Forces[i];int il,rl;Loss(ref f,attackLoss,out il,out rl);f.Supply--;a.Forces[i]=f;b.AttackInfantryLost+=il;b.AttackRoversLost+=rl;a.Wounded=Math.Min(24,a.Wounded+il/2);}
                foreach(int i in defend){var f=d.Forces[i];int il,rl;Loss(ref f,defenseLoss,out il,out rl);f.Supply--;d.Forces[i]=f;b.DefenseInfantryLost+=il;b.DefenseRoversLost+=rl;d.Wounded=Math.Min(24,d.Wounded+il/2);}
                int garrisonLoss=Math.Min(site.Garrison,Math.Max(1,ap/4));
                if(garrisonLoss>0){site=site.WithGarrison(site.Garrison-garrisonLoss);d.Assets[d.Assets.FindIndex(x=>x.Id==site.Id)]=site;b.DefenseInfantryLost+=garrisonLoss;}
                int surviving=0,defenders=site.Garrison,occupationDetachment=0;
                foreach(int i in attack)
                {
                    var f=a.Forces[i];
                    surviving+=f.Strength;occupationDetachment+=f.Infantry/2;
                }foreach(int i in defend)defenders+=d.Forces[i].Strength;
                if(b.Phase==BattlePhase.Engaged)
                {
                    b.EngagementHours++;
                    int damage=Math.Max(1,Math.Min(50,ap*65/Math.Max(1,ap+incoming)));
                    site=site.WithIntegrity(Math.Max(0,site.Integrity-damage));d.Assets[d.Assets.FindIndex(x=>x.Id==site.Id)]=site;
                    b.Integrity=site.Integrity;
                    if(site.Id==d.CapitalId&&site.Integrity==0&&d.CommandBreachBy==0)d.CommandBreachBy=a.Id;
                    if(site.Integrity==0&&defenders==0&&occupationDetachment>=MinimumGarrison&&b.EngagementHours>=MinimumEngagement)
                    {b.Phase=BattlePhase.Occupying;b.OccupationHours=0;s.Record(CampaignEventKind.OccupationStarted,a,d,asset:site,subject:b.Id,location:b.Direction,detail:"Defenses disabled; secure site");}
                }
                else if(dp>0||garrisonLoss>0||occupationDetachment<MinimumGarrison){b.Phase=BattlePhase.Engaged;b.OccupationHours=0;}
                else if(surviving>0)b.OccupationHours++;
                DiplomacySystem.NoteOperation(s,b.WarId);
                b.AttackStrength=surviving;b.DefenseStrength=defenders+Defense(site.Kind,site.Level)*site.Integrity/100;
                b.AttackSupply=0;b.DefenseSupply=0;foreach(int i in attack)b.AttackSupply+=a.Forces[i].Supply;foreach(int i in defend)b.DefenseSupply+=d.Forces[i].Supply;
                s.Record(CampaignEventKind.BattleProgress,a,d,asset:site,subject:b.Id,location:b.Direction,detail:b.AuditLine());
                s.Decisions.Add("BATTLE "+b.AuditLine());
                if(surviving==0)End(s,ref b,BattlePhase.Repelled,a,d,forces);
                else if(b.Phase==BattlePhase.Occupying&&b.OccupationHours>=OccupationHours)
                {
                    // Leave a real occupation detachment, not a free generated garrison.
                    int garrison=0;
                    foreach(int i in attack)
                    {
                        var f=a.Forces[i];int available=Math.Min(f.Infantry/2,16-garrison);
                        if(available<=0)continue;f.Infantry-=available;f.Strength=f.Infantry+8*f.Rovers;a.Forces[i]=f;garrison+=available;
                    }
                    site=site.WithGarrison(garrison);
                    b.AttackStrength-=garrison;
                    s.Decisions.Add(a.Tag+" OCCUPATION asset="+site.Id+" infantryTransferred="+garrison);
                    End(s,ref b,BattlePhase.Captured,a,d,forces);
                    conquest.Capture(s,a,d,site,b);changedOwnership=true;
                }
                s.Battles[bi]=b;
            }
            if(changedOwnership)conquest.Reconcile(s,forces,diplomacy);
            // Retire ended war battles even if another simultaneous capture
            // caused surrender after this battle was processed.
            indices.Clear();foreach(var pair in s.ActiveBattles)indices.Add(pair.Value);
            indices.Sort();foreach(int bi in indices)
            {
                var b=s.Battles[bi];int ai=DiplomacySystem.Index(s,b.Attacker),di=DiplomacySystem.Index(s,b.Defender);
                if(s.WarIds[ai,di]==b.WarId)continue;
                changed.Add(bi);
                var a=s.Colonies[ai];var d=s.Colonies[di];attack.Clear();defend.Clear();
                for(int i=0;i<a.Forces.Count;i++)if(a.Forces[i].BattleId==b.Id)attack.Add(i);
                for(int i=0;i<d.Forces.Count;i++)if(d.Forces[i].BattleId==b.Id)defend.Add(i);
                End(s,ref b,BattlePhase.Withdrawn,a,d,forces);s.Battles[bi]=b;
            }
            foreach(var c in s.Colonies)
                for(int i=c.Forces.Count-1;i>=0;i--)if(c.Forces[i].Strength<=0||c.Forces[i].Order==FormationOrder.Destroyed)
                {var f=c.Forces[i];s.Record(CampaignEventKind.FormationLost,c,force:f,subject:f.BattleId,location:f.To,detail:"Formation destroyed or surrendered");c.Forces.RemoveAt(i);}
        }
        public void Insolvent(CampaignState s,CampaignColony c){conquest.Surrender(s,c,null,"Unable to sustain operating obligations");}
        public void Validate(CampaignState s)
        {
            foreach(var pair in s.ActiveBattles)
            {
                if(pair.Value<0||pair.Value>=s.Battles.Count||s.Battles[pair.Value].AssetId!=pair.Key||!s.Battles[pair.Value].Active)throw new InvalidOperationException("Invalid active siege index");
                changed.Add(pair.Value);
            }
            foreach(int i in changed)
            {
                var b=s.Battles[i];int id;
                if(b.Id!=i+1||b.Started>s.Hour||b.Ended>s.Hour||b.Integrity<0||b.Integrity>100||b.OccupationHours<0||b.Active!=(s.ActiveBattles.TryGetValue(b.AssetId,out id)&&id==i)||b.Phase==BattlePhase.Captured&&(b.EngagementHours<MinimumEngagement||b.OccupationHours<OccupationHours))
                    throw new InvalidOperationException("Invalid battle "+b.Id);
            }
            foreach(var c in s.Colonies)foreach(var f in c.Forces)
                if(f.BattleId!=0&&(f.BattleId>s.Battles.Count||!s.Battles[(int)f.BattleId-1].Active||f.Order!=FormationOrder.Battle))
                    throw new InvalidOperationException("Invalid battle participant "+f.Id);
        }
    }
}

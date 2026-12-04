using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRageMath;

namespace Conquest
{
    // Isolated strategic forecast. No grid, bank, faction diplomacy or campaign-save writes.
    // History owns immutable completed snapshots; only a newly copied round may be modified.
    internal sealed class PoliticalSimulation
    {
        private readonly CampaignData live;
        private readonly SphericalTerritories geometry;
        private readonly FactionRegistry factions;
        private readonly Func<bool> canAdmin;
        private readonly Action<string> log;
        private readonly CampaignEngine engine;
        private readonly List<CampaignState> history=new List<CampaignState>();
        private int cursor;
        private readonly List<CampaignTiming> timings=new List<CampaignTiming>();
        private double totalMs;
        public double AverageStepMs {get{return Latest>0?totalMs/Latest:0;}}
        public double PeakStepMs {get;private set;}
        public CampaignTiming LastTiming {get{return timings.Count>0?timings[timings.Count-1]:new CampaignTiming();}}
        public long DecisionChars {get;private set;}
        public long AssetReferences {get;private set;}
        public long ScoutRecords {get;private set;}
        public long ForceRecords {get;private set;}
        public int OwnershipRevision {get;private set;}
        public int Revision {get;private set;}
        public string LastFailure {get;private set;}
        public bool Started {get{return history.Count>0;}}
        public int Round {get{return cursor;}}
        public int Latest {get{return history.Count-1;}}
        public CampaignState Current {get{return Started?history[cursor]:null;}}
        public CampaignState At(int hour){return Authorized&&hour>=0&&hour<history.Count?history[hour]:null;}
        public bool Authorized {get{return canAdmin()&&live.Starter;}}
        public bool CanAdvance {get{return Authorized&&Started&&(cursor<Latest||Latest<CampaignRules.MaxHistoryHours);}}
        public bool CanBack {get{return Authorized&&cursor>0;}}

        public PoliticalSimulation(CampaignData live,SphericalTerritories geometry,FactionRegistry factions,Func<bool> canAdmin,Action<string> log)
        {this.live=live;this.geometry=geometry;this.factions=factions;this.canAdmin=canAdmin;this.log=log;engine=new CampaignEngine(live.Radius,new Vector3D(live.CentreX,live.CentreY,live.CentreZ));}

        public bool Reset()
        {
            if(!Authorized)return false;
            var initial=new CampaignState(0,live.PlanetId,live.Radius);
            for(int i=0;i<live.Territories.Count;i++)
            {
                var record=live.Territories[i];
                if(!geometry.Claimed(i)||factions.Relationship(record)==Relation.Missing)continue;
                Vector3D d=geometry.Centre(i),axis=Math.Abs(d.Y)<.9?Vector3D.Up:Vector3D.Right;
                Vector3D u=Vector3D.Normalize(Vector3D.Cross(d,axis));
                var colony=new CampaignColony{PlanetRadius=live.Radius,Slot=i,Id=record.FactionId,Tag=record.AssignedTag,Name=factions.Label(record),
                    Type=factions.Details(record),Centre=d,U=u,V=Vector3D.Cross(d,u),
                    Holding=ForecastFrontier.Starter(d,live.Radius)};
                colony.CapitalId=initial.NextAssetId;
                colony.Assets.Add(new Installation(initial.NextAssetId++,colony.Id,InstallationKind.Headquarters,d,record.Headquarters(),1,1,0,0,0));
                initial.Colonies.Add(colony);
            }
            int n=initial.Colonies.Count;
            if(n==0)return false;
            foreach(var c in initial.Colonies)
            {
                c.Doctrine=new FactionDoctrine(c.Type,c.Tag,c.Id,initial.Seed);
                TreasuryLedger.Post(initial,c,CampaignTransactionKind.OpeningGrant,CampaignRules.StartingCredits);
            }
            TreasuryLedger.Validate(null,initial);
            initial.Relations=new int[n,n];initial.TruceUntil=new int[n,n];initial.WarIds=new long[n,n];initial.Grievances=new BorderGrievance[n,n];
            var native=MyAPIGateway.Session.Factions;
            for(int i=0;i<n;i++)for(int j=i+1;j<n;j++)
            {
                string relation=native.GetRelationBetweenFactions(initial.Colonies[i].Id,initial.Colonies[j].Id).ToString();
                int value=relation=="Enemies"?-1:relation=="Friends"?1:0;
                initial.Relations[i,j]=initial.Relations[j,i]=value;
            }
            foreach(var c in initial.Colonies)
                initial.Decisions.Add(c.Tag+" id="+c.Id+" type="+c.Type+" HQ="+Coordinates(c.Centre)+" treasury="+c.Credits+" doctrine="+c.Doctrine.Name+" economyFirst="+c.Doctrine.EconomyFirst+" reserve="+c.Doctrine.Reserve+" reconSupport="+new InfrastructureCapacity(c).Scouts+" bearing="+CampaignRules.Number(c.Doctrine.Bearing)+" expansionStep="+CampaignRules.Number(c.Doctrine.ExpansionStep));
            for(int i=0;i<n;i++)for(int j=i+1;j<n;j++)
                initial.Decisions.Add("INITIAL DIPLOMACY "+initial.Colonies[i].Tag+"/"+initial.Colonies[j].Tag+" relation="+initial.Relations[i,j]);
            initial.Record(CampaignEventKind.Initialized,count:n);
            history.Clear();history.Add(initial);timings.Clear();timings.Add(new CampaignTiming());
            totalMs=PeakStepMs=0;DecisionChars=AssetReferences=ScoutRecords=ForceRecords=0;CountHistory(initial);
            cursor=0;Revision++;OwnershipRevision++;LastFailure=null;
            log("FORECAST RESET | factions="+n);
            return true;
        }

        private void CountHistory(CampaignState state)
        {
            foreach(string line in state.Decisions)DecisionChars+=line.Length;
            foreach(var c in state.Colonies){AssetReferences+=c.Assets.Count;ScoutRecords+=c.Scouts.Count;ForceRecords+=c.Forces.Count;}
        }
        private void MoveCursor(int next)
        {
            var before=Current;var after=history[next];
            for(int i=0;i<before.Colonies.Count;i++)if(before.Colonies[i].Holding!=after.Colonies[i].Holding){OwnershipRevision++;break;}
            cursor=next;Revision++;
        }
        public bool Back()
        {if(!CanBack)return false;MoveCursor(cursor-1);LastFailure=null;return true;}

        public bool Forward()
        {
            LastFailure=null;
            if(!CanAdvance)return false;
            if(cursor<Latest){MoveCursor(cursor+1);return true;}
            CampaignState next;CampaignTiming timing;
            try{next=engine.Advance(Current,out timing);}
            catch(Exception ex)
            {
                LastFailure="Forecast step rejected; see game log.";
                log("FORECAST TRANSACTION REJECTED hour="+(cursor+1)+" | "+ex);
                return false;
            }
            history.Add(next);MoveCursor(cursor+1);timings.Add(timing);CountHistory(next);
            totalMs+=timing.TotalMs;PeakStepMs=Math.Max(PeakStepMs,timing.TotalMs);
            log("FORECAST hour="+next.Hour+" events="+next.Events.Count+" "+timing.AuditLine());
            return true;
        }

        public int Classify(Vector3D direction)
        {
            if(!Started||direction.LengthSquared()<=0)return -1;
            Vector3D d=Vector3D.Normalize(direction);
            foreach(var c in Current.Colonies)if(c.Holding.Contains(d))return c.Slot;
            return -1;
        }
        public double Area(CampaignColony c){return c.Holding.Area;}
        private static string Coordinates(Vector3D d){return CampaignRules.Number(d.X)+","+CampaignRules.Number(d.Y)+","+CampaignRules.Number(d.Z);}
        // Export on explicit request only. Stream lines instead of building one giant clipboard string.
        public string ExportIndustry()
        {
            if(!Authorized)return "Admin access required.";
            try{return NativeIndustryCatalogue.Export(live);}
            catch(Exception ex){log("INDUSTRY CATALOGUE FAILED "+ex);return "Industry export failed; see game log.";}
        }
        public string ExportAudit()
        {
            if(!Authorized||!Started)return "No authorized forecast to export.";
            const string file="ConquestDecisionAudit.txt";
            try
            {
                using(var writer=MyAPIGateway.Utilities.WriteFileInLocalStorage(file,typeof(PoliticalSimulation)))
                {
                    writer.WriteLine("MES CONQUEST FORECAST AUDIT v10 | live world unchanged");
                    writer.WriteLine("planet="+live.PlanetId+" seed="+Current.Seed+" radiusM="+CampaignRules.Number(live.Radius)+" viewedRound="+cursor+" latestRound="+Latest);
                    writer.WriteLine("rules: treasury="+CampaignRules.StartingCredits+" clearance="+CampaignRules.Clearance+" maxLink="+CampaignRules.MaxLink+" no category caps; virtual sites on reference sphere");
                    foreach(var d in AssetCatalogue.Entries)writer.WriteLine("CATALOGUE "+d.Kind+" cost="+d.Cost+" income="+d.Income+" upkeep="+d.Upkeep+" hours="+d.Hours+" admin="+d.Admin+" supply="+d.Supply+" security="+d.Security+" output="+d.AdminOutput+","+d.SupplyOutput+","+d.SecurityOutput+","+d.WorkOutput);
                    foreach(var c in history[0].Colonies)foreach(var a in c.Assets)writer.WriteLine("INITIAL "+a.AuditLine());
                    writer.WriteLine("recon: scoutCost=75000 scoutUpkeep=2000 speedMPerHour=20000 sensorM=5000 sampleM=2500 sectors=48 maxOutboundM=100000 refreshHours="+ReconnaissanceSystem.RefreshHours+" planningHorizon=48/96 hours; procurement based on outstanding survey work");
                    writer.WriteLine("reconCombat: endpoint rangeM="+BattleSystem.ReconEngagementRange+" formal war only; persistent vehicle integrity and paid transitional SC repair; no prospectors/material production yet");
                    writer.WriteLine("PROFILE avgStepMs="+CampaignRules.Number(AverageStepMs)+" peakStepMs="+CampaignRules.Number(PeakStepMs)+" retainedDecisionChars="+DecisionChars+" retainedAssetReferences="+AssetReferences+" retainedScoutRecords="+ScoutRecords+" retainedForceRecords="+ForceRecords+" (counts, not measured heap bytes)");
                    writer.WriteLine("forces: trainingHours=3 speedMPerHour=12000 enduranceHours="+MilitaryFormation.Endurance+" guardHours=2 infantryCost=10000 roverCost=75000 supportPerMilitaryBaseTier=2 productionPerTier=1");
                    writer.WriteLine("intelligence: grid=64x32 sensorM=5000 freshHours=24 staticRefreshHours=6; sites, scouts and formations have globally unique IDs; knowledge is last recorded, not live truth");
                    writer.WriteLine("diplomacy: mobilizationSC="+DiplomacySystem.Mobilization+" expeditionSupplySC="+DiplomacySystem.SortieCost+" grievanceDecay=1/12h escalation=24 peaceQuiet=24h truce=72h; no forced war timer");
                    writer.WriteLine("battle: minimumEngagementHours="+BattleSystem.MinimumEngagement+" occupationHours="+BattleSystem.OccupationHours+"; persistent integrity, paid repair, actual formation losses and verified capture");
                    writer.WriteLine("geography: surface HQ separation="+CampaignRules.HeadquartersSpacing+" military="+CampaignRules.MilitaryBaseSpacing+" mine="+CampaignRules.MineSpacing+" fort="+CampaignRules.FortSpacing+" site="+CampaignRules.SiteSpacing+"; supreme command ID immutable; regional HQ upgrades capped at II; ore-backed production pending");
                    writer.WriteLine("Individual virtual installations, paid scouts, aggregate ground formations, surveyed territory cells and last-known object sightings implemented; formal wars, diplomatic access, scout warnings and military expeditions implemented. Multi-hour installation battles, occupation, capture, paid repairs, frontier loss and surrender implemented. Native world unchanged; no artificial war timer. Seed determines doctrine and exploration bearings.");
                    for(int i=0;i<history.Count;i++)
                    {
                        writer.WriteLine("=== ROUND "+i+" ===");
                        writer.WriteLine("PERF "+timings[i].AuditLine());
                        foreach(var e in history[i].Events)writer.WriteLine("EVENT "+e.AuditLine());
                        foreach(var t in history[i].Transactions)writer.WriteLine("LEDGER "+t.AuditLine());
                        foreach(string line in history[i].Decisions)writer.WriteLine("AI "+line);
                    }
                    writer.WriteLine("=== FINAL DIPLOMACY ===");
                    var last=history[Latest];
                    foreach(var war in last.Wars)writer.WriteLine("FINAL WAR "+war.AuditLine());
                    for(int a=0;a<last.Colonies.Count;a++)for(int b=0;b<last.Colonies.Count;b++)if(a!=b)
                    {var g=last.Grievances[a,b];writer.WriteLine("FINAL RELATION "+last.Colonies[a].Tag+"/"+last.Colonies[b].Tag+" attitude="+last.Relations[a,b]+" war="+last.WarIds[a,b]+" truce="+last.TruceUntil[a,b]+" incidents="+g.Count+" pressure="+g.At(last.Hour)+" lastIncident="+g.LastHour);}
                    writer.WriteLine("=== FINAL BATTLES ===");
                    foreach(var b in last.Battles)writer.WriteLine("FINAL BATTLE "+b.AuditLine());
                    foreach(var c in last.Colonies)
                    {
                        writer.WriteLine("FINAL FACTION "+c.Tag+" capital="+c.CapitalId+" defeated="+c.Defeated+" cash="+c.Credits+" areaKm2="+CampaignRules.Number(c.Holding.Area));
                        foreach(var a in c.Assets)writer.WriteLine("FINAL ASSET "+a.AuditLine());
                    }
                    writer.WriteLine("=== FINAL STRATEGIC INTELLIGENCE ===");
                    foreach(var c in history[Latest].Colonies)
                    {
                        foreach(var scout in c.Scouts)writer.WriteLine("FINAL SCOUT "+c.Tag+" id="+scout.Id+" serial="+scout.Serial+" integrity="+scout.Integrity+" active="+scout.Active+" returning="+scout.Returning+" position="+Coordinates(scout.Position));
                        foreach(var f in c.Forces)writer.WriteLine("FINAL FORCE "+c.Tag+" "+f.AuditLine(Latest,live.Radius));
                        foreach(var contact in c.Contacts)writer.WriteLine("FINAL CONTACT "+c.Tag+" faction="+contact.FactionId+" seen="+contact.Hour+" direction="+Coordinates(contact.Position));
                        foreach(var s in c.Knowledge.Observations())writer.WriteLine("FINAL SIGHT "+c.Tag+" id="+s.Id+" owner="+s.Tag+" kind="+s.Kind+" levelOrStrength="+s.Level+" seen="+s.Hour+" direction="+Coordinates(s.Direction));
                    }
                }
                log("FORECAST AUDIT EXPORTED "+file+" rounds=0.."+Latest);
                return "Exported "+file+" (0-"+Latest+")";
            }
            catch(Exception ex){log("FORECAST AUDIT EXPORT FAILED "+ex);return "Export failed; see game log.";}
        }
    }
}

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
        public readonly bool IsLive;
        private LiveCampaignJournal journal;
        private Action persistFront;
        private Func<bool> frontCanCommit,frontCommit;
        private int restoreTarget=-1;
        private bool restoreBlocked;
        public bool Restoring {get{return restoreTarget>=0;}}
        public bool Available {get{return IsLive&&Started&&!Restoring&&!restoreBlocked;}}
        private readonly List<CampaignState> history=new List<CampaignState>();
        private int cursor;
        private readonly Random decisionEntropy=new Random();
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
        public bool AtLiveEdge {get{return Started&&cursor==Latest;}}
        public CampaignState Committed {get{return Started?history[Latest]:null;}}
        public CampaignState Current {get{return Started?history[cursor]:null;}}
        public CampaignState At(int hour){return Authorized&&hour>=0&&hour<history.Count?history[hour]:null;}
        public bool Authorized {get{return canAdmin()&&live.Starter;}}
        public bool CanAdvance {get{return Authorized&&Started&&!Restoring&&!restoreBlocked&&(cursor<Latest||Latest<CampaignRules.MaxHistoryHours&&(frontCanCommit==null||frontCanCommit()));}}
        public bool CanBack {get{return Authorized&&Started&&!Restoring&&!restoreBlocked&&cursor>0;}}
        public bool ReturnToLive()
        {if(!Started||Restoring||cursor==Latest)return false;MoveCursor(Latest);return true;}

        internal static bool RosterReady(CampaignData data)
        {
            if(data==null||!data.Starter)return false;
            int eligible=0;
            foreach(var record in data.Territories)
            {
                if(record.FactionId==0)continue;
                if(!record.HqCommissioned||record.HqBlocked)return false;
                eligible++;
            }
            return eligible>=2;
        }

        public bool TryStartLive()
        {
            if(!IsLive||Started||Restoring||restoreBlocked||!RosterReady(live))return false;
            try{return Start();}
            catch(Exception e){AbortRestore(e);return false;}
        }

        public PoliticalSimulation(CampaignData live,SphericalTerritories geometry,FactionRegistry factions,Func<bool> canAdmin,Action<string> log,bool isLive=false)
        {IsLive=isLive;this.live=live;this.geometry=geometry;this.factions=factions;this.canAdmin=canAdmin;this.log=log;engine=new CampaignEngine(live.Radius,new Vector3D(live.CentreX,live.CentreY,live.CentreZ));}

        public bool Reset()
        {return Authorized&&!IsLive&&!Restoring&&!restoreBlocked&&Start();}

        private bool Start()
        {
            // Restart preserves the scenario but gives the AI an independent sequence.
            long decisionSeed;
            do{decisionSeed=((long)decisionEntropy.Next(1,int.MaxValue)<<32)|(uint)decisionEntropy.Next();}
            while(Started&&decisionSeed==Current.DecisionSeed);
            var initial=new CampaignState(0,live.PlanetId,live.Radius,decisionSeed:decisionSeed);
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
            if(n<(IsLive?2:1))return false;
            if(IsLive)foreach(var row in live.Territories)
                if(row.FactionId!=0&&!initial.Colonies.Exists(c=>c.Id==row.FactionId))return false;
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
            TerritorialControl.Initialize(initial);
            if(IsLive)
            {
                var nextJournal=new LiveCampaignJournal{Planet=live.PlanetId,DecisionSeed=initial.DecisionSeed};
                foreach(var c in initial.Colonies)
                    nextJournal.Participants.Add(new LiveCampaignParticipant{Faction=c.Id,Slot=c.Slot,Tag=c.Tag,Name=c.Name,Type=c.Type,Direction=c.Centre,Headquarters=c.Assets[0].Position});
                for(int i=0;i<n;i++)for(int j=0;j<n;j++)nextJournal.Relations.Add(initial.Relations[i,j]);
                LiveCampaignStore.Validate(nextJournal,live);
                LiveCampaignStore.Write(nextJournal);journal=nextJournal;
            }
            InstallInitial(initial);return true;
        }

        private void InstallInitial(CampaignState initial)
        {
            history.Clear();history.Add(initial);timings.Clear();timings.Add(new CampaignTiming());
            totalMs=PeakStepMs=0;DecisionChars=AssetReferences=ScoutRecords=ForceRecords=0;CountHistory(initial);
            cursor=0;Revision++;OwnershipRevision++;LastFailure=null;
            log((IsLive?"LIVE":"FORECAST")+" INITIAL | factions="+initial.Colonies.Count+" decisionSeed="+initial.DecisionSeed);
        }

        internal void BeginSystemFront(LiveCampaignJournal source,Action persist,Func<bool> canCommit,Func<bool> commit)
        {
            journal=source;persistFront=persist;frontCanCommit=canCommit;frontCommit=commit;
            InstallInitial(LiveCampaignStore.Initial(journal,live));
            restoreTarget=journal.Round>0?journal.Round:-1;
        }

        public void BeginRestore()
        {
            if(!IsLive||Started||restoreBlocked)return;
            try
            {
                journal=LiveCampaignStore.Read(live);if(journal==null)return;
                InstallInitial(LiveCampaignStore.Initial(journal,live));
                restoreTarget=journal.Round>0?journal.Round:-1;
            }
            catch(Exception ex){AbortRestore(ex);}
        }

        public void RestoreStep()
        {
            if(!Restoring)return;
            try
            {
                CampaignTiming timing;
                var after=engine.Advance(Current,out timing);
                Append(after,timing);
                if(Latest==restoreTarget){restoreTarget=-1;log("LIVE campaign restored at turn "+Latest);}
            }
            catch(Exception ex){AbortRestore(ex);}
        }

        private void AbortRestore(Exception e)
        {
            restoreTarget=-1;restoreBlocked=true;LastFailure="Live campaign could not be restored; the saved journal was left unchanged.";
            log("LIVE RESTORE FAILED "+e);
        }

        private void CountHistory(CampaignState state)
        {
            foreach(string line in state.Decisions)DecisionChars+=line.Length;
            foreach(var c in state.Colonies){AssetReferences+=c.Assets.Count;ScoutRecords+=c.Scouts.Count;ForceRecords+=c.Forces.Count;}
        }
        private void MoveCursor(int next)
        {
            var before=Current;var after=history[next];
            for(int i=0;i<before.Control.Length;i++)if(before.Control[i]!=after.Control[i]){OwnershipRevision++;break;}
            cursor=next;Revision++;
        }
        public bool Back()
        {if(!CanBack)return false;MoveCursor(cursor-1);LastFailure=null;return true;}

        public bool Forward()
        {
            LastFailure=null;
            if(!CanAdvance)return false;
            if(cursor<Latest){MoveCursor(cursor+1);return true;}
            return frontCommit==null?AdvanceClock(!IsLive):frontCommit();
        }

        internal bool AdvanceClock(bool forecast=false)
        {
            if((!Available&&!(forecast&&!IsLive&&Started))||Latest>=CampaignRules.MaxHistoryHours)return false;
            var before=Committed;
            bool follow=AtLiveEdge;
            CampaignState next;CampaignTiming timing;
            try
            {
                next=engine.Advance(before,out timing);
                if(IsLive)
                {
                    journal.Round=next.Hour;
                    try{if(persistFront==null)LiveCampaignStore.Write(journal);else persistFront();}
                    catch{journal.Round=before.Hour;throw;}
                }
            }
            catch(Exception ex)
            {
                LastFailure="Campaign advance failed; see game log.";
                log("FORECAST TRANSACTION REJECTED hour="+(cursor+1)+" | "+ex);
                return false;
            }
            Append(next,timing,follow);return true;
        }

        private void Append(CampaignState next,CampaignTiming timing,bool follow=true)
        {
            history.Add(next);if(follow)MoveCursor(Latest);timings.Add(timing);CountHistory(next);
            totalMs+=timing.TotalMs;PeakStepMs=Math.Max(PeakStepMs,timing.TotalMs);
            if(!Restoring)log((IsLive?"LIVE":"FORECAST")+" hour="+next.Hour+" events="+next.Events.Count+" "+timing.AuditLine());
        }

        public int Classify(Vector3D direction)
        {
            if(!Started||direction.LengthSquared()<=0)return -1;
            return TerritorialControl.Owner(Current,Vector3D.Normalize(direction));
        }
        public double Area(CampaignColony c){return Started?TerritorialControl.Area(Current,c.Slot):0;}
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
            string file=IsLive?"ConquestLiveDecisionAudit.txt":"ConquestDecisionAudit.txt";
            try
            {
                using(var writer=MyAPIGateway.Utilities.WriteFileInLocalStorage(file,typeof(PoliticalSimulation)))
                {
                    writer.WriteLine(IsLive?"MES CONQUEST LIVE JOURNAL AUDIT v1":"MES CONQUEST FORECAST AUDIT v15 | live world unchanged");
                    writer.WriteLine("planet="+live.PlanetId+" seed="+Current.Seed+" decisionSeed="+Current.DecisionSeed+" radiusM="+CampaignRules.Number(live.Radius)+" viewedRound="+cursor+" latestRound="+Latest);
                    writer.WriteLine("rules: treasury="+CampaignRules.StartingCredits+" clearance="+CampaignRules.Clearance+" maxLink="+CampaignRules.MaxLink+" planned-site cap="+CampaignRules.MaxPlannedSites+"; virtual sites on reference sphere");
                    foreach(var d in AssetCatalogue.Entries)writer.WriteLine("CATALOGUE "+d.Kind+" cost="+d.Cost+" income="+d.Income+" upkeep="+d.Upkeep+" hours="+d.Hours+" admin="+d.Admin+" supply="+d.Supply+" security="+d.Security+" output="+d.AdminOutput+","+d.SupplyOutput+","+d.SecurityOutput+","+d.WorkOutput);
                    foreach(var c in history[0].Colonies)foreach(var a in c.Assets)writer.WriteLine("INITIAL "+a.AuditLine());
                    writer.WriteLine("recon: scoutCost=75000 scoutUpkeep=2000 speedMPerHour=20000 sensorM=5000 sampleM=2500 sectors=48 maxOutboundM=100000 refreshHours="+ReconnaissanceSystem.RefreshHours+" planningHorizon=48/96 hours; procurement based on outstanding survey work");
                    writer.WriteLine("reconCombat: endpoint rangeM="+BattleSystem.ReconEngagementRange+" formal war only; persistent scout damage; paid prospector missions share support; repairs consume components");
                    writer.WriteLine("PROFILE avgStepMs="+CampaignRules.Number(AverageStepMs)+" peakStepMs="+CampaignRules.Number(PeakStepMs)+" retainedDecisionChars="+DecisionChars+" retainedAssetReferences="+AssetReferences+" retainedScoutRecords="+ScoutRecords+" retainedForceRecords="+ForceRecords+" (counts, not measured heap bytes)");
                    writer.WriteLine("forces: trainingHours=3 speedMPerHour="+CampaignRules.Number(MilitaryFormation.Speed)+" enduranceHours="+MilitaryFormation.Endurance+" guardHours=2 infantryCost=10000 roverCost=75000 supportPerMilitaryBaseTier=2 productionPerTier=1");
                    writer.WriteLine("intelligence: grid=64x32 sensorM=5000 freshHours=24 staticRefreshHours=6; sites, scouts and formations have globally unique IDs; knowledge is last recorded, not live truth");
                    writer.WriteLine("diplomacy: mobilizationSC="+DiplomacySystem.Mobilization+" expeditionSupplySC="+DiplomacySystem.SortieCost+" grievanceDecay=1/12h escalation=24 peaceQuiet=24h truce=72h; no forced war timer");
                    writer.WriteLine("battle: minimumEngagementHours="+BattleSystem.MinimumEngagement+" occupationHours="+BattleSystem.OccupationHours+"; persistent integrity, paid repair, actual formation losses and verified capture");
                    writer.WriteLine("geography: surface HQ separation="+CampaignRules.HeadquartersSpacing+" military="+CampaignRules.MilitaryBaseSpacing+" mine="+CampaignRules.MineSpacing+" fort="+CampaignRules.FortSpacing+" site="+CampaignRules.SiteSpacing+"; supreme command ID immutable; regional HQ upgrades capped at II; finite strategic ore; site stockpiles and timed ore/ingot/component freight (no native inventory writes)");
                    writer.WriteLine("Individual virtual installations, paid scouts, aggregate ground formations, surveyed territory cells and last-known object sightings implemented; formal wars, diplomatic access, scout warnings and military expeditions implemented. Multi-hour installation battles, occupation, capture, paid repairs, frontier loss and surrender implemented. Native world unchanged; no artificial war timer or victory deadline. Scenario seed determines doctrine and exploration bearings; decisionSeed controls weighted AI rolls.");
                    for(int i=0;i<history.Count;i++)
                    {
                        writer.WriteLine("=== ROUND "+i+" ===");
                        writer.WriteLine("PERF "+timings[i].AuditLine());
                        foreach(var e in history[i].Events)writer.WriteLine("EVENT "+e.AuditLine());
                        foreach(var t in history[i].Transactions)writer.WriteLine("LEDGER "+t.AuditLine());
                        foreach(string line in history[i].Decisions)writer.WriteLine("AI "+line);
                    }
                    foreach(var c in history[Latest].Colonies)writer.WriteLine("FINAL FACILITIES "+c.Tag+" "+StrategicFacilities.Summary(c));
                writer.WriteLine("=== FINAL DIPLOMACY ===");
                    var last=history[Latest];
                    foreach(var war in last.Wars)writer.WriteLine("FINAL WAR "+war.AuditLine());
                    for(int a=0;a<last.Colonies.Count;a++)for(int b=0;b<last.Colonies.Count;b++)if(a!=b)
                    {var g=last.Grievances[a,b];writer.WriteLine("FINAL RELATION "+last.Colonies[a].Tag+"/"+last.Colonies[b].Tag+" attitude="+last.Relations[a,b]+" war="+last.WarIds[a,b]+" truce="+last.TruceUntil[a,b]+" incidents="+g.Count+" pressure="+g.At(last.Hour)+" lastIncident="+g.LastHour);}
                    writer.WriteLine("FINAL PLANET winner="+last.StrategicWinner+" sectors="+last.Control.Length);
                    for(int i=0;i<last.Control.Length;i++)writer.WriteLine("FINAL REGION id="+(i+1)+" ownerSlot="+last.Control[i]);
                    writer.WriteLine("=== FINAL BATTLES ===");
                    foreach(var b in last.Battles)writer.WriteLine("FINAL BATTLE "+b.AuditLine());
                    foreach(var c in last.Colonies)
                    {
                        writer.WriteLine("FINAL FACTION "+c.Tag+" capital="+c.CapitalId+" defeated="+c.Defeated+" cash="+c.Credits+" ore="+c.Ore+" ingots="+c.Ingots+" components="+c.Components+" freight="+c.Freight.Count+" areaKm2="+CampaignRules.Number(TerritorialControl.Area(last,c.Slot))+" regions="+TerritorialControl.Regions(last,c.Slot));
                        foreach(var a in c.Assets)
                        {
                            writer.WriteLine("FINAL ASSET "+a.AuditLine());
                            MaterialStock stock;
                            if(c.SiteStock.TryGetValue(a.Id,out stock))
                                writer.WriteLine("FINAL STOCK "+c.Tag+" site="+a.Id+" ore="+stock.Ore+" ingots="+stock.Ingots+" components="+stock.Components);
                        }
                        foreach(var trip in c.Freight)
                            writer.WriteLine("FINAL FREIGHT "+c.Tag+" id="+trip.Id+" origin="+trip.Source+" destination="+trip.Destination+
                                " material="+trip.Cargo+" quantity="+trip.Units+" departure="+trip.Departure+" arrival="+trip.Arrival+" escort="+trip.Escort);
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

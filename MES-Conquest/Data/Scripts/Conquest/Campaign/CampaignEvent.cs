using System;
using System.Globalization;
using VRageMath;

namespace Conquest
{
    internal enum CampaignEventKind
    {
        Initialized, Income, InstallationOrdered, InstallationCommissioned, InstallationUpgradeOrdered, InstallationUpgraded, InstallationRetired, FrontierOrdered, FrontierRelocationOrdered,
        FrontierCommissioned, FrontierBlocked, TestHostility, TestPeace, TestFriendly, ScoutOrdered, ScoutCommissioned, ScoutDeparted, ScoutReturned, ContactDiscovered, ObjectDiscovered, FormationOrdered, FormationCommissioned, FormationDeployed, FormationArrived, FormationReturning, FormationReturned, BorderIncident, ScoutChallenged, ScoutIntercepted, AccessAgreed, WarDeclared, PeaceAgreed, PursuitOrdered, InvestigationArrived, ExpeditionOrdered, ExpeditionArrived, ExpeditionRecalled, PursuitRedirected, PursuitEnded, BattleStarted, BattleJoined, BattleProgress, OccupationStarted, BattleWon, BattleEnded, InstallationCaptured, FrontierLost, FormationLost, ScoutLost, CommandRelocated, FactionSurrendered, WarConcluded, ReinforcementOrdered, InstallationRepaired, FormationRebased, ReconEngaged, ScoutDestroyed, ScoutRecalled, ScoutRepaired
    }
    internal enum CampaignEventCategory { System, Economy, Construction, Territory, Diplomacy, Intelligence, Military, Battle }
    internal enum CampaignEventSeverity { Routine, Significant, Critical }

    // Stable IDs are unique inside a timeline, and do not change on rewind/replay.
    // Installation events retain the immutable asset snapshot and its exact strategic position.
    internal sealed class CampaignEvent
    {
        public readonly int Hour,Sequence,ActorSlot,TargetSlot,Count;
        public readonly long ActorId,TargetId,Amount,SubjectId;
        public readonly string ActorTag,TargetTag;
        public readonly Vector3D ActorHqDirection;
        public readonly double Area;
        public readonly Installation Asset;
        public readonly MilitaryFormation? Force;
        public readonly Sighting Sight;
        public readonly Vector3D? Location;
        public readonly string Detail;
        public readonly CampaignEventKind Kind;
        public string Id {get{return Hour.ToString(CultureInfo.InvariantCulture)+":"+Sequence.ToString(CultureInfo.InvariantCulture);}}
        public CampaignEvent(int hour,int sequence,CampaignEventKind kind,CampaignColony actor,CampaignColony target,int count,long amount,double area,Installation asset,MilitaryFormation? force,Sighting sight,long subject,Vector3D? location,string detail)
        {
            Asset=asset;Force=force;Sight=sight;SubjectId=subject;Location=location;Detail=detail;
            Hour=hour;Sequence=sequence;Kind=kind;Count=count;Amount=amount;Area=area;
            ActorId=actor==null?0:actor.Id;ActorSlot=actor==null?-1:actor.Slot;ActorTag=actor==null?"":actor.Tag;
            TargetId=target==null?0:target.Id;TargetSlot=target==null?-1:target.Slot;TargetTag=target==null?"":target.Tag;
            ActorHqDirection=actor==null?Vector3D.Zero:actor.Centre;
        }
        public CampaignEventCategory Category
        {
            get
            {
                switch(Kind)
                {
                    case CampaignEventKind.Initialized:return CampaignEventCategory.System;
                    case CampaignEventKind.ScoutOrdered:case CampaignEventKind.ScoutCommissioned:case CampaignEventKind.ScoutDeparted:case CampaignEventKind.ScoutReturned:return CampaignEventCategory.Intelligence;
                    case CampaignEventKind.ContactDiscovered:case CampaignEventKind.ObjectDiscovered:return CampaignEventCategory.Intelligence;
                    case CampaignEventKind.FormationOrdered:case CampaignEventKind.FormationCommissioned:case CampaignEventKind.FormationDeployed:case CampaignEventKind.FormationArrived:case CampaignEventKind.FormationReturning:case CampaignEventKind.FormationReturned:return CampaignEventCategory.Military;
                    case CampaignEventKind.BorderIncident:case CampaignEventKind.ScoutChallenged:case CampaignEventKind.ScoutIntercepted:case CampaignEventKind.AccessAgreed:case CampaignEventKind.WarDeclared:case CampaignEventKind.PeaceAgreed:return CampaignEventCategory.Diplomacy;
                    case CampaignEventKind.PursuitRedirected:case CampaignEventKind.PursuitEnded:case CampaignEventKind.PursuitOrdered:case CampaignEventKind.InvestigationArrived:case CampaignEventKind.ExpeditionOrdered:case CampaignEventKind.ExpeditionArrived:case CampaignEventKind.ExpeditionRecalled:return CampaignEventCategory.Military;
                    case CampaignEventKind.BattleStarted:case CampaignEventKind.BattleJoined:case CampaignEventKind.BattleProgress:case CampaignEventKind.OccupationStarted:case CampaignEventKind.BattleWon:case CampaignEventKind.BattleEnded:case CampaignEventKind.InstallationCaptured:case CampaignEventKind.ReinforcementOrdered:return CampaignEventCategory.Battle;
                    case CampaignEventKind.FormationLost:case CampaignEventKind.FormationRebased:return CampaignEventCategory.Military;
                    case CampaignEventKind.ScoutLost:case CampaignEventKind.ScoutRecalled:case CampaignEventKind.ScoutRepaired:return CampaignEventCategory.Intelligence;
                    case CampaignEventKind.ReconEngaged:case CampaignEventKind.ScoutDestroyed:return CampaignEventCategory.Military;
                    case CampaignEventKind.FactionSurrendered:case CampaignEventKind.WarConcluded:return CampaignEventCategory.Diplomacy;
                    case CampaignEventKind.InstallationRepaired:case CampaignEventKind.CommandRelocated:return CampaignEventCategory.Construction;
                    case CampaignEventKind.Income:return CampaignEventCategory.Economy;
                    case CampaignEventKind.InstallationOrdered:case CampaignEventKind.InstallationCommissioned:case CampaignEventKind.InstallationUpgradeOrdered:case CampaignEventKind.InstallationUpgraded:case CampaignEventKind.InstallationRetired:return CampaignEventCategory.Construction;
                    case CampaignEventKind.TestHostility:case CampaignEventKind.TestPeace:case CampaignEventKind.TestFriendly:return CampaignEventCategory.Diplomacy;
                    default:return CampaignEventCategory.Territory;
                }
            }
        }
        public bool VisibleTo(int slot)
        {return slot<0||ActorSlot==slot||TargetSlot==slot&&(Category==CampaignEventCategory.Diplomacy||Category==CampaignEventCategory.Battle&&Kind!=CampaignEventKind.ReinforcementOrdered||Kind==CampaignEventKind.FrontierLost||Kind==CampaignEventKind.ReconEngaged||Kind==CampaignEventKind.ScoutDestroyed);}
        public CampaignEventSeverity Severity
        {
            get
            {
                switch(Kind)
                {
                    case CampaignEventKind.ScoutDestroyed:case CampaignEventKind.BattleWon:case CampaignEventKind.InstallationCaptured:case CampaignEventKind.FactionSurrendered:case CampaignEventKind.WarConcluded:case CampaignEventKind.WarDeclared:case CampaignEventKind.PeaceAgreed:return CampaignEventSeverity.Critical;
                    case CampaignEventKind.BattleStarted:case CampaignEventKind.OccupationStarted:case CampaignEventKind.BattleEnded:case CampaignEventKind.FrontierLost:case CampaignEventKind.FormationLost:case CampaignEventKind.CommandRelocated:case CampaignEventKind.ReinforcementOrdered:case CampaignEventKind.FormationRebased:
                    case CampaignEventKind.BorderIncident:case CampaignEventKind.ScoutIntercepted:case CampaignEventKind.AccessAgreed:case CampaignEventKind.ExpeditionOrdered:case CampaignEventKind.ExpeditionArrived:case CampaignEventKind.ExpeditionRecalled:case CampaignEventKind.PursuitOrdered:
                    case CampaignEventKind.ContactDiscovered:case CampaignEventKind.ObjectDiscovered:case CampaignEventKind.FormationCommissioned:case CampaignEventKind.FormationDeployed:
                    case CampaignEventKind.ReconEngaged:case CampaignEventKind.ScoutRecalled:case CampaignEventKind.ScoutCommissioned:
                    case CampaignEventKind.InstallationCommissioned:case CampaignEventKind.InstallationUpgraded:case CampaignEventKind.FrontierCommissioned:
                    case CampaignEventKind.TestHostility:case CampaignEventKind.TestPeace:case CampaignEventKind.TestFriendly:
                        return CampaignEventSeverity.Significant;
                    default:return CampaignEventSeverity.Routine;
                }
            }
        }
        public string TimeLabel {get{return "Day "+(Hour/24+1)+"  "+(Hour%24).ToString("00",CultureInfo.InvariantCulture)+":00";}}
        public string Message
        {
            get
            {
                switch(Kind)
                {
                    case CampaignEventKind.BorderIncident:return ActorTag+" detected "+TargetTag+"'s scout inside its territory.";
                    case CampaignEventKind.ScoutChallenged:return ActorTag+" warned "+TargetTag+"'s scout to withdraw.";
                    case CampaignEventKind.ScoutIntercepted:return ActorTag+" intercepted "+TargetTag+"'s scout; withdrawal ordered.";
                    case CampaignEventKind.AccessAgreed:return ActorTag+" and "+TargetTag+" agreed mutual access.";
                    case CampaignEventKind.WarDeclared:return ActorTag+" declared war on "+TargetTag+".";
                    case CampaignEventKind.PeaceAgreed:return ActorTag+" and "+TargetTag+" agreed peace.";
                    case CampaignEventKind.PursuitOrdered:return ActorTag+" dispatched "+Force.Value.Name+" to investigate "+TargetTag+"'s scout.";
                    case CampaignEventKind.PursuitRedirected:return ActorTag+" redirected its pursuit using fresh intelligence.";
                    case CampaignEventKind.PursuitEnded:return ActorTag+" ended its pursuit and ordered a return to base.";
                    case CampaignEventKind.InvestigationArrived:return ActorTag+" reached the last reported scout position.";
                    case CampaignEventKind.ExpeditionOrdered:return ActorTag+" dispatched "+Force.Value.Name+" toward "+TargetTag+"'s "+Sight.Name+".";
                    case CampaignEventKind.ExpeditionArrived:return ActorTag+" reached its reported assault objective near "+TargetTag+".";
                    case CampaignEventKind.ExpeditionRecalled:return ActorTag+" recalled "+Force.Value.Name+" from its expedition.";
                    case CampaignEventKind.BattleStarted:return ActorTag+" launched an assault on "+TargetTag+"'s "+Asset.Name+".";
                    case CampaignEventKind.BattleJoined:return ActorTag+"'s "+Force.Value.Name+" joined battle #"+SubjectId+".";
                    case CampaignEventKind.BattleProgress:return "Battle #"+SubjectId+": "+Asset.Name+" integrity "+Asset.Integrity+"%.";
                    case CampaignEventKind.OccupationStarted:return ActorTag+" is securing "+TargetTag+"'s "+Asset.Name+".";
                    case CampaignEventKind.BattleWon:return ActorTag+" won battle #"+SubjectId+" after securing its objective.";
                    case CampaignEventKind.BattleEnded:return "Battle #"+SubjectId+" ended without a capture.";
                    case CampaignEventKind.InstallationCaptured:return ActorTag+" has captured "+TargetTag+"'s "+Asset.Name+".";
                    case CampaignEventKind.FrontierLost:return ActorTag+" lost frontier control; remaining area "+Area.ToString("N1",CultureInfo.InvariantCulture)+" km2.";
                    case CampaignEventKind.FormationRebased:return ActorTag+" withdrew "+Force.Value.Name+" to "+Asset.Name+" after losing its base.";
                    case CampaignEventKind.FormationLost:return ActorTag+" lost "+Force.Value.Name+".";
                    case CampaignEventKind.ReconEngaged:return ActorTag+" engaged "+TargetTag+"'s reconnaissance vehicle "+SubjectId+".";
                    case CampaignEventKind.ScoutDestroyed:return ActorTag+" destroyed "+TargetTag+"'s reconnaissance vehicle "+SubjectId+".";
                    case CampaignEventKind.ScoutRecalled:return ActorTag+" recalled reconnaissance vehicle "+SubjectId+" after losing support capacity.";
                    case CampaignEventKind.ScoutRepaired:return ActorTag+" repaired reconnaissance vehicle "+SubjectId+".";
                    case CampaignEventKind.ScoutLost:return ActorTag+" lost reconnaissance asset "+SubjectId+".";
                    case CampaignEventKind.CommandRelocated:return ActorTag+" transferred command to "+Asset.Name+".";
                    case CampaignEventKind.FactionSurrendered:return ActorTag+" surrendered.";
                    case CampaignEventKind.WarConcluded:return ActorTag+"'s war against "+TargetTag+" ended in surrender.";
                    case CampaignEventKind.ReinforcementOrdered:return ActorTag+" dispatched "+Force.Value.Name+" to reinforce battle #"+SubjectId+".";
                    case CampaignEventKind.InstallationRepaired:return ActorTag+" repaired "+Asset.Name+" to "+Asset.Integrity+"% integrity.";
                    case CampaignEventKind.ContactDiscovered:return ActorTag+" has discovered "+TargetTag+".";
                    case CampaignEventKind.ObjectDiscovered:return ActorTag+" has sighted "+TargetTag+"'s "+Sight.Name+".";
                    case CampaignEventKind.FormationOrdered:return ActorTag+" has recruited "+Force.Value.Name+" (training).";
                    case CampaignEventKind.FormationCommissioned:return ActorTag+" has commissioned "+Force.Value.Name+".";
                    case CampaignEventKind.FormationDeployed:return ActorTag+" has deployed "+Force.Value.Name+" to patrol "+Asset.Name+".";
                    case CampaignEventKind.FormationArrived:return ActorTag+"'s "+Force.Value.Name+" has reached its assigned site.";
                    case CampaignEventKind.FormationReturning:return ActorTag+"'s "+Force.Value.Name+" is returning to base.";
                    case CampaignEventKind.FormationReturned:return ActorTag+"'s "+Force.Value.Name+" has returned to base and resupplied.";
                    case CampaignEventKind.ScoutOrdered:return ActorTag+" has ordered a scout rover.";
                    case CampaignEventKind.ScoutCommissioned:return ActorTag+" has commissioned a scout rover.";
                    case CampaignEventKind.ScoutDeparted:return ActorTag+" has dispatched reconnaissance patrol "+Count+".";
                    case CampaignEventKind.ScoutReturned:return ActorTag+" reconnaissance patrol "+Count+" has returned to HQ"+(Detail!=null&&Detail.StartsWith("Survey curtailed",StringComparison.Ordinal)?" after curtailing its survey.":".");
                    case CampaignEventKind.Initialized:return "Campaign initialized with "+Count+" headquarters.";
                    case CampaignEventKind.Income:return ActorTag+" received "+CampaignRules.Money(Amount)+" net income.";
                    case CampaignEventKind.InstallationOrdered:return ActorTag+" has ordered "+Asset.Name+".";
                    case CampaignEventKind.InstallationCommissioned:return ActorTag+" has commissioned "+Asset.Name+".";
                    case CampaignEventKind.InstallationUpgradeOrdered:return ActorTag+" is upgrading "+Asset.Name+" to Level "+Tier(Asset.TargetLevel)+".";
                    case CampaignEventKind.InstallationUpgraded:return ActorTag+" has upgraded "+Asset.Name+" to Level "+Tier(Asset.Level)+".";
                    case CampaignEventKind.InstallationRetired:return ActorTag+" has retired "+Asset.Name+".";
                    case CampaignEventKind.FrontierOrdered:return ActorTag+" has ordered "+Count+" frontier forts.";
                    case CampaignEventKind.FrontierRelocationOrdered:return ActorTag+" has initiated a frontier relocation.";
                    case CampaignEventKind.FrontierCommissioned:return ActorTag+" has expanded its frontier to "+Area.ToString("N1",CultureInfo.InvariantCulture)+" km2.";
                    case CampaignEventKind.FrontierBlocked:return ActorTag+" cannot find a valid frontier extension.";
                    case CampaignEventKind.TestHostility:return ActorTag+" / "+TargetTag+" — simulated hostility.";
                    case CampaignEventKind.TestPeace:return ActorTag+" / "+TargetTag+" — simulated neutrality.";
                    case CampaignEventKind.TestFriendly:return ActorTag+" / "+TargetTag+" — simulated friendly relations.";
                    default:throw new InvalidOperationException("Unknown campaign event.");
                }
            }
        }
        private static string Tier(int level){return level==1?"I":level==2?"II":level==3?"III":"IV";}
        private static string Coordinates(Vector3D d){return CampaignRules.Number(d.X)+","+CampaignRules.Number(d.Y)+","+CampaignRules.Number(d.Z);}
        private string LedgerId(CampaignTransactionKind kind){return TreasuryLedger.TransactionId(Hour,ActorId,kind,Asset==null?0:Asset.Id);}
        public string AuditLine()
        {
            string focus=ActorSlot<0?"none":CampaignRules.Number(ActorHqDirection.X)+","+CampaignRules.Number(ActorHqDirection.Y)+","+CampaignRules.Number(ActorHqDirection.Z);
            string ledger="";
            switch(Kind)
            {
                case CampaignEventKind.Income:ledger=LedgerId(CampaignTransactionKind.Income)+","+LedgerId(CampaignTransactionKind.Upkeep);break;
                case CampaignEventKind.WarDeclared:ledger=TreasuryLedger.TransactionId(Hour,ActorId,CampaignTransactionKind.WarMobilization,SubjectId);break;
                case CampaignEventKind.ExpeditionOrdered:ledger=TreasuryLedger.TransactionId(Hour,ActorId,CampaignTransactionKind.ExpeditionSupply,Force.Value.Id);break;
                case CampaignEventKind.FormationOrdered:ledger=TreasuryLedger.TransactionId(Hour,ActorId,CampaignTransactionKind.FormationRecruitment,Force.Value.Id);break;
                case CampaignEventKind.ScoutRepaired:ledger=TreasuryLedger.TransactionId(Hour,ActorId,CampaignTransactionKind.ScoutRepair,SubjectId);break;
                case CampaignEventKind.ScoutOrdered:ledger=TreasuryLedger.TransactionId(Hour,ActorId,CampaignTransactionKind.ScoutConstruction,SubjectId);break;
                case CampaignEventKind.InstallationOrdered:ledger=LedgerId(CampaignTransactionKind.InstallationConstruction);break;
                case CampaignEventKind.InstallationUpgradeOrdered:ledger=LedgerId(CampaignTransactionKind.InstallationUpgrade);break;
                case CampaignEventKind.InstallationRepaired:ledger=LedgerId(CampaignTransactionKind.InstallationRepair);break;
                case CampaignEventKind.InstallationRetired:ledger=LedgerId(CampaignTransactionKind.Salvage);break;
            }
            return "id="+Id+" hour="+Hour+" kind="+Kind+" severity="+Severity+" actor="+ActorId+" target="+TargetId+
                " count="+Count+" amount="+Amount+" areaKm2="+CampaignRules.Number(Area)+" subject="+SubjectId+" actorHqDirection="+focus+(Location.HasValue?" location="+Coordinates(Location.Value):"")+(Detail==null?"":" reason="+Detail)+
                " ledger="+(ledger.Length==0?"none":ledger)+(Asset==null?"":" "+Asset.AuditLine())+(Force.HasValue?" force="+Force.Value.Id+" battle="+Force.Value.BattleId+" missionWar="+Force.Value.MissionWar+" missionFaction="+Force.Value.MissionFaction+" order="+Force.Value.Order+" home="+Force.Value.HomeId+" targetAsset="+Force.Value.TargetId+" infantry="+Force.Value.Infantry+" rovers="+Force.Value.Rovers+" strength="+Force.Value.Strength+" supply="+Force.Value.Supply+" ready="+Force.Value.ReadyHour+" departure="+Force.Value.DepartureHour+" arrival="+Force.Value.ArrivalHour+" from="+Coordinates(Force.Value.From)+" to="+Coordinates(Force.Value.To):"")+(Sight==null?"":" sight="+Sight.Id+" observedKind="+Sight.Kind+" observedLevel="+Sight.Level+" observedOwner="+Sight.OwnerId+" observedDirection="+CampaignRules.Number(Sight.Direction.X)+","+CampaignRules.Number(Sight.Direction.Y)+","+CampaignRules.Number(Sight.Direction.Z))+" | "+Message;
        }
    }
}

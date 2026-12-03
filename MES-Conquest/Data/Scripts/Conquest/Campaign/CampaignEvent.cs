using System;
using System.Globalization;
using VRageMath;

namespace Conquest
{
    internal enum CampaignEventKind
    {
        Initialized, Income, InstallationOrdered, InstallationCommissioned, InstallationUpgradeOrdered, InstallationUpgraded, InstallationRetired, FrontierOrdered, FrontierRelocationOrdered,
        FrontierCommissioned, FrontierBlocked, TestHostility, TestPeace, TestFriendly, ScoutOrdered, ScoutCommissioned, ScoutDeparted, ScoutContact, ScoutReturned
    }
    internal enum CampaignEventCategory { System, Economy, Construction, Territory, Diplomacy, Intelligence }
    internal enum CampaignEventSeverity { Routine, Significant, Critical }

    // Stable IDs are unique inside a timeline, and do not change on rewind/replay.
    // Installation events retain the immutable asset snapshot and its exact strategic position.
    internal sealed class CampaignEvent
    {
        public readonly int Hour,Sequence,ActorSlot,TargetSlot,Count;
        public readonly long ActorId,TargetId,Amount;
        public readonly string ActorTag,TargetTag;
        public readonly Vector3D ActorHqDirection;
        public readonly double Area;
        public readonly Installation Asset;
        public readonly CampaignEventKind Kind;
        public string Id {get{return Hour.ToString(CultureInfo.InvariantCulture)+":"+Sequence.ToString(CultureInfo.InvariantCulture);}}
        public CampaignEvent(int hour,int sequence,CampaignEventKind kind,CampaignColony actor,CampaignColony target,int count,long amount,double area,Installation asset)
        {
            Asset=asset;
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
                    case CampaignEventKind.ScoutOrdered:case CampaignEventKind.ScoutCommissioned:case CampaignEventKind.ScoutDeparted:case CampaignEventKind.ScoutContact:case CampaignEventKind.ScoutReturned:return CampaignEventCategory.Intelligence;
                    case CampaignEventKind.Income:return CampaignEventCategory.Economy;
                    case CampaignEventKind.InstallationOrdered:case CampaignEventKind.InstallationCommissioned:case CampaignEventKind.InstallationUpgradeOrdered:case CampaignEventKind.InstallationUpgraded:case CampaignEventKind.InstallationRetired:return CampaignEventCategory.Construction;
                    case CampaignEventKind.TestHostility:case CampaignEventKind.TestPeace:case CampaignEventKind.TestFriendly:return CampaignEventCategory.Diplomacy;
                    default:return CampaignEventCategory.Territory;
                }
            }
        }
        public CampaignEventSeverity Severity
        {
            get
            {
                switch(Kind)
                {
                    case CampaignEventKind.ScoutContact:case CampaignEventKind.ScoutCommissioned:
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
                    case CampaignEventKind.ScoutOrdered:return ActorTag+" has ordered a scout rover.";
                    case CampaignEventKind.ScoutCommissioned:return ActorTag+" has commissioned a scout rover.";
                    case CampaignEventKind.ScoutDeparted:return ActorTag+" has dispatched reconnaissance patrol "+Count+".";
                    case CampaignEventKind.ScoutContact:return ActorTag+" scouts have discovered "+TargetTag+"'s headquarters.";
                    case CampaignEventKind.ScoutReturned:return ActorTag+" reconnaissance patrol "+Count+" has returned to HQ.";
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
        private string LedgerId(CampaignTransactionKind kind){return TreasuryLedger.TransactionId(Hour,ActorId,kind,Asset==null?0:Asset.Id);}
        public string AuditLine()
        {
            string focus=ActorSlot<0?"none":CampaignRules.Number(ActorHqDirection.X)+","+CampaignRules.Number(ActorHqDirection.Y)+","+CampaignRules.Number(ActorHqDirection.Z);
            string ledger="";
            switch(Kind)
            {
                case CampaignEventKind.Income:ledger=LedgerId(CampaignTransactionKind.Income)+","+LedgerId(CampaignTransactionKind.Upkeep);break;
                case CampaignEventKind.ScoutOrdered:ledger=LedgerId(CampaignTransactionKind.ScoutConstruction);break;
                case CampaignEventKind.InstallationOrdered:ledger=LedgerId(CampaignTransactionKind.InstallationConstruction);break;
                case CampaignEventKind.InstallationUpgradeOrdered:ledger=LedgerId(CampaignTransactionKind.InstallationUpgrade);break;
                case CampaignEventKind.InstallationRetired:ledger=LedgerId(CampaignTransactionKind.Salvage);break;
            }
            return "id="+Id+" hour="+Hour+" kind="+Kind+" severity="+Severity+" actor="+ActorId+" target="+TargetId+
                " count="+Count+" amount="+Amount+" areaKm2="+CampaignRules.Number(Area)+" actorHqDirection="+focus+
                " ledger="+(ledger.Length==0?"none":ledger)+(Asset==null?"":" "+Asset.AuditLine())+" | "+Message;
        }
    }
}

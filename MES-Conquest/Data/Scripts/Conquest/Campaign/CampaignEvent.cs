using System;
using System.Globalization;
using VRageMath;

namespace Conquest
{
    internal enum CampaignEventKind
    {
        Initialized, Income, MineOrdered, MineCommissioned, FrontierOrdered, FrontierRelocationOrdered,
        FrontierCommissioned, FortsRetired, FrontierBlocked, TestHostility, TestPeace, TestFriendly, ScoutOrdered, ScoutCommissioned, ScoutDeparted, ScoutContact, ScoutReturned
    }
    internal enum CampaignEventCategory { System, Economy, Construction, Territory, Diplomacy, Intelligence }
    internal enum CampaignEventSeverity { Routine, Significant, Critical }

    // Stable IDs are unique inside a timeline, and do not change on rewind/replay.
    // Stage 03 only knows aggregate construction and HQ coordinates, not individual new sites.
    internal sealed class CampaignEvent
    {
        public readonly int Hour,Sequence,ActorSlot,TargetSlot,Count;
        public readonly long ActorId,TargetId,Amount;
        public readonly string ActorTag,TargetTag;
        public readonly Vector3D ActorHqDirection;
        public readonly double Area;
        public readonly CampaignEventKind Kind;
        public string Id {get{return Hour.ToString(CultureInfo.InvariantCulture)+":"+Sequence.ToString(CultureInfo.InvariantCulture);}}
        public CampaignEvent(int hour,int sequence,CampaignEventKind kind,CampaignColony actor,CampaignColony target,int count,long amount,double area)
        {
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
                    case CampaignEventKind.MineOrdered:case CampaignEventKind.MineCommissioned:return CampaignEventCategory.Construction;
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
                    case CampaignEventKind.MineCommissioned:case CampaignEventKind.FrontierCommissioned:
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
                    case CampaignEventKind.MineOrdered:return ActorTag+" has ordered a mining outpost.";
                    case CampaignEventKind.MineCommissioned:return ActorTag+" has commissioned a mining outpost.";
                    case CampaignEventKind.FrontierOrdered:return ActorTag+" has ordered "+Count+" frontier forts.";
                    case CampaignEventKind.FrontierRelocationOrdered:return ActorTag+" has initiated a frontier relocation.";
                    case CampaignEventKind.FrontierCommissioned:return ActorTag+" has expanded its frontier to "+Area.ToString("N1",CultureInfo.InvariantCulture)+" km2.";
                    case CampaignEventKind.FortsRetired:return ActorTag+" has retired "+Count+" redundant forts.";
                    case CampaignEventKind.FrontierBlocked:return ActorTag+" cannot find a valid frontier extension.";
                    case CampaignEventKind.TestHostility:return ActorTag+" / "+TargetTag+" — simulated hostility.";
                    case CampaignEventKind.TestPeace:return ActorTag+" / "+TargetTag+" — simulated neutrality.";
                    case CampaignEventKind.TestFriendly:return ActorTag+" / "+TargetTag+" — simulated friendly relations.";
                    default:throw new InvalidOperationException("Unknown campaign event.");
                }
            }
        }
        private string LedgerId(CampaignTransactionKind kind){return TreasuryLedger.TransactionId(Hour,ActorId,kind);}
        public string AuditLine()
        {
            string focus=ActorSlot<0?"none":CampaignRules.Number(ActorHqDirection.X)+","+CampaignRules.Number(ActorHqDirection.Y)+","+CampaignRules.Number(ActorHqDirection.Z);
            string ledger="";
            switch(Kind)
            {
                case CampaignEventKind.Income:ledger=LedgerId(CampaignTransactionKind.Income)+","+LedgerId(CampaignTransactionKind.Upkeep);break;
                case CampaignEventKind.ScoutOrdered:ledger=LedgerId(CampaignTransactionKind.ScoutConstruction);break;
                case CampaignEventKind.MineOrdered:ledger=LedgerId(CampaignTransactionKind.MineConstruction);break;
                case CampaignEventKind.FrontierOrdered:case CampaignEventKind.FrontierRelocationOrdered:ledger=LedgerId(CampaignTransactionKind.FrontierConstruction);break;
                case CampaignEventKind.FortsRetired:ledger=LedgerId(CampaignTransactionKind.Salvage);break;
            }
            return "id="+Id+" hour="+Hour+" kind="+Kind+" severity="+Severity+" actor="+ActorId+" target="+TargetId+
                " count="+Count+" amount="+Amount+" areaKm2="+CampaignRules.Number(Area)+" actorHqDirection="+focus+
                " ledger="+(ledger.Length==0?"none":ledger)+" | "+Message;
        }
    }
}

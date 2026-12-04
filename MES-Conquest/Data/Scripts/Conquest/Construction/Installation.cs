using System;
using VRageMath;

namespace Conquest
{
    // Immutable records shared by historical snapshots. IDs never reused within a timeline.
    // Level zero = paid construction; TargetLevel>Level = upgrade in progress.
    internal sealed class Installation
    {
        public readonly long Id,OwnerId,PaidCost;
        public readonly InstallationKind Kind;
        public readonly Vector3D Direction,Position;
        public readonly int Level,TargetLevel,Remaining,SupplyPerTier,Integrity,Garrison;
        public readonly bool Retiring;
        public Installation(long id,long owner,InstallationKind kind,Vector3D direction,Vector3D position,
            int level,int target,int remaining,long paid,int supplyPerTier,bool retiring=false,int integrity=100,int garrison=0)
        {Id=id;OwnerId=owner;Kind=kind;Direction=direction;Position=position;Level=level;TargetLevel=target;Remaining=remaining;PaidCost=paid;SupplyPerTier=supplyPerTier;Retiring=retiring;Integrity=integrity;Garrison=garrison;}
        public InstallationDefinition Definition {get{return AssetCatalogue.Get(Kind);}}
        public string Name {get{return Definition.Name+" "+Id;}}
        public bool Operational {get{return Level>0&&!Retiring;}}
        public bool Serviceable {get{return Operational&&Integrity>0;}}
        public int ReservedLevel {get{return Math.Max(Level,TargetLevel);}}
        public Installation Progress()
        {
            int remaining=Remaining-1;
            return new Installation(Id,OwnerId,Kind,Direction,Position,remaining==0&&!Retiring?TargetLevel:Level,TargetLevel,remaining,PaidCost,SupplyPerTier,Retiring,Integrity,Garrison);
        }
        public Installation Upgrade(long cost)
        {return new Installation(Id,OwnerId,Kind,Direction,Position,Level,Level+1,Definition.Hours+Level,PaidCost+cost,SupplyPerTier,false,Integrity,Garrison);}
        public Installation Retire()
        {return new Installation(Id,OwnerId,Kind,Direction,Position,Level,Level,1,PaidCost,SupplyPerTier,true,Integrity,Garrison);}
        public Installation WithIntegrity(int value){return new Installation(Id,OwnerId,Kind,Direction,Position,Level,TargetLevel,Remaining,PaidCost,SupplyPerTier,Retiring,value,Garrison);}
        public Installation WithGarrison(int value){return new Installation(Id,OwnerId,Kind,Direction,Position,Level,TargetLevel,Remaining,PaidCost,SupplyPerTier,Retiring,Integrity,value);}
        public Installation WithSupply(int value){return new Installation(Id,OwnerId,Kind,Direction,Position,Level,TargetLevel,Remaining,PaidCost,value,Retiring,Integrity,Garrison);}
        public Installation Transfer(long owner,int supply){return new Installation(Id,owner,Kind,Direction,Position,Level,Level,0,PaidCost,supply,false,Integrity,Garrison);}
        public Installation StandDown(){return new Installation(Id,OwnerId,Kind,Direction,Position,Level,Level,0,PaidCost,SupplyPerTier,false,Integrity,0);}
        public string AuditLine()
        {
            return "asset="+Id+" owner="+OwnerId+" kind="+Kind+" level="+Level+" targetLevel="+TargetLevel+
                " integrity="+Integrity+" garrison="+Garrison+" remaining="+Remaining+" retiring="+Retiring+" prefab="+AssetCatalogue.PrefabAt(Kind,ReservedLevel)+" paid="+PaidCost+" position="+CampaignRules.Number(Position.X)+","+CampaignRules.Number(Position.Y)+","+CampaignRules.Number(Position.Z);
        }
    }
}

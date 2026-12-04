using System;
using VRageMath;

namespace Conquest
{
    internal static class GalaxyOrbitalGuard
    {
        internal const long Upkeep=8000,TenderUpkeep=6500;
        internal static bool Tender(GalaxyOperation op){return op.Kind==GalaxyOperations.FleetTender;}
        internal static bool OrbitalCraft(GalaxyOperation op){return Is(op)||Tender(op);}
        internal static bool Is(GalaxyOperation op){return op.Kind==GalaxyOperations.OrbitalEscort;}
        internal static bool Supported(GalaxyCampaignSave s,GalaxyWorld w,int owner)
        {
            if(w==null||!GalaxyGroundControl.Grounded(s,w,owner)||
                !GalaxyOperations.Operational(s,w,owner,InstallationKind.Shipyard))return false;
            foreach(var relay in s.Anchors)
                if(relay.Owner==owner&&relay.World==w.Id&&GalaxyGroundControl.RelayValid(s,relay))return true;
            return false;
        }
    }

    internal sealed partial class GalaxyCampaignRuntime
    {
        internal void ReportOrbitalGuard(long id,long world,Vector3D point,long dockOperation=0)
        {
            if(State==null||draft!=null)return;
            var current=State.Operations.Find(x=>x.Id==id&&GalaxyOrbitalGuard.OrbitalCraft(x));
            if(current==null||current.GuardWorld==world&&current.GuardDockOperation==dockOperation&&(world==0||current.GuardTurn==State.Turn&&
                Vector3D.DistanceSquared(current.GuardPosition,point)<50000*50000.0))return;
            var copy=GalaxyCampaignRules.Copy(State);
            var next=copy.Operations.Find(x=>x.Id==id);
            next.GuardWorld=world;next.GuardPosition=world==0?Vector3D.Zero:point;next.GuardTurn=copy.Turn;
            next.GuardDockOperation=world==0?0:dockOperation;
            copy.Space=GalaxySpaceControl.Update(copy,false);
            CommitRecon(copy);
        }
    }
}

using System;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Ingame;
using VRage.Game.ModAPI;
using VRageMath;

namespace Conquest
{
    internal static class GalaxyRecovery
    {
        internal const long Upkeep=4500;
        internal static bool Is(GalaxyOperation a){return a.Kind==GalaxyOperations.RecoveryCraft;}
    }
    internal sealed partial class GalaxyPhysicalAssets
    {
        private static bool PlayerRecoveryOrder(GalaxyCampaignSave s,GalaxyOperation a)
        {return s.GroundRules&&GalaxyRecovery.Is(a)&&a.PlayerCommissioned&&s.Factions[a.Owner].Player;}
        internal string RecoveryStatus(GalaxyOperation op)
        {
            GalaxyPhysicalAssetRecord record;
            if(!GalaxyRecovery.Is(op)||!byId.TryGetValue(op.Id,out record))return "Mule awaits native placement at its producing facility.";
            var grid=Grid(record);
            if(grid==null)return "Mule awaits native placement at its producing facility.";
            var dock=ColonyTerminal(grid,-1,0,5,"CQ Mule | Manual tow connector","ConnectorMedium") as Sandbox.ModAPI.IMyShipConnector;
            if(dock==null||!dock.IsWorking)return "Mule tow connector needs repair or power.";
            if(dock.Status==MyShipConnectorStatus.Connected&&dock.OtherConnector!=null&&dock.OtherConnector.CubeGrid!=null)
                return "Towing "+dock.OtherConnector.CubeGrid.DisplayName+" / Manual pilot and native connector.";
            return "Mule is available for manual towing; no cargo is latched.";
        }
    }

    internal sealed partial class GalaxyCampaignRuntime
    {
        private void RecoveryChat(string[] args)
        {
            long id;int owner=ReconOwner();
            if(State==null||owner<0||args.Length!=3||!long.TryParse(args[2],out id))
            {say("Use /cq recovery MULE-ID to locate your tug and read its native tow state.");return;}
            var op=State.Operations.Find(x=>x.Id==id&&x.Owner==owner&&GalaxyRecovery.Is(x));
            if(op==null){say("No paid Mule with that ID belongs to your faction.");return;}
            if(op.Ready>State.Turn){say(GalaxyOperations.Status(op,State.Turn));return;}
            say(physicalAssets.RecoveryStatus(op));
            Vector3D position;
            if(physicalAssets.TryOrbitalEscortPosition(op,out position))
                mark(OperationName(op),OperationGpsKey(op.Id),position);
        }
    }
}

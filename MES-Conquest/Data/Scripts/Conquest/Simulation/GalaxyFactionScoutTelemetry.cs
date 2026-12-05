using Sandbox.ModAPI;
using VRage.Game.ModAPI;

namespace Conquest
{
    internal sealed partial class GalaxyCampaignRuntime
    {
        internal void FactionScoutTelemetry(long id,out double charge,out double hydrogen,out string pad)
        {physicalAssets.FactionScoutTelemetry(id,out charge,out hydrogen,out pad);}
    }

    internal sealed partial class GalaxyPhysicalAssets
    {
        internal void FactionScoutTelemetry(long id,out double charge,out double hydrogen,out string pad)
        {
            charge=hydrogen=-1;pad=null;
            GalaxyPhysicalAssetRecord record;
            if(!byId.TryGetValue(id,out record))return;
            var grid=Entity(record.Grid) as IMyCubeGrid;
            if(grid==null||grid.MarkedForClose)return;
            double power=0,powerCapacity=0,fuel=0,fuelCapacity=0;
            scoutSeats.Clear();
            grid.GetBlocks(scoutSeats);
            foreach(var part in scoutSeats)
            {
                var b=part.FatBlock as Sandbox.ModAPI.Ingame.IMyBatteryBlock;
                if(b!=null&&b.IsFunctional){power+=b.CurrentStoredPower;powerCapacity+=b.MaxStoredPower;}
                var t=part.FatBlock as Sandbox.ModAPI.Ingame.IMyGasTank;
                if(t!=null&&t.IsFunctional){fuel+=t.FilledRatio*t.Capacity;fuelCapacity+=t.Capacity;}
                var c=part.FatBlock as Sandbox.ModAPI.IMyShipConnector;
                if(c!=null&&c.OtherConnector!=null&&c.Status==Sandbox.ModAPI.Ingame.MyShipConnectorStatus.Connected)
                    pad=c.OtherConnector.CustomName;
            }
            scoutSeats.Clear();
            if(powerCapacity>0)charge=power/powerCapacity;
            if(fuelCapacity>0)hydrogen=fuel/fuelCapacity;
        }
    }
}

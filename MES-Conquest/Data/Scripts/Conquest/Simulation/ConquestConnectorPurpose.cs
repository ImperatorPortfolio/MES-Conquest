using System;
using System.Globalization;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces.Terminal;
using VRage.ModAPI;
using VRage.Utils;

namespace Conquest
{
    internal sealed class ConquestConnectorPurpose : IDisposable
    {
        private const long General=0,ScoutPad=1,ScoutBed=2;
        private const string ControlId="MES_Conquest_ConnectorPurpose";
        private const string SavePrefix="MES_CONQUEST_CONNECTOR_PURPOSE_";
        private IMyTerminalControlCombobox selector,bedSelector;

        private static string Key(IMyTerminalBlock block)
        {return SavePrefix+block.EntityId.ToString(CultureInfo.InvariantCulture);}

        private static long Get(IMyTerminalBlock block)
        {
            long role;
            return block!=null&&MyAPIGateway.Utilities!=null&&
                MyAPIGateway.Utilities.GetVariable<long>(Key(block),out role)&&(role==ScoutPad||role==ScoutBed)?role:General;
        }

        internal static bool IsScoutPad(IMyShipConnector connector)
        {return Get(connector)==ScoutPad;}

        internal static bool IsBed(IMyTerminalBlock block)
        {
            if(!(block is IMyCryoChamber))return false;
            switch(block.BlockDefinition.SubtypeId)
            {
                case "SmallBlockBunkBed":case "LargeBlockBed":case "LargeBlockHalfBed":
                case "LargeBlockHalfBedOffset":case "LargeBlockInsetBed":case "LargeBlockBedFree":return true;
                default:return false;
            }
        }

        internal static bool IsScoutBed(IMyTerminalBlock block){return IsBed(block)&&Get(block)==ScoutBed;}

        private static bool CanSet(IMyTerminalBlock block)
        {
            var multiplayer=MyAPIGateway.Multiplayer;
            return block!=null&&!block.Closed&&!block.MarkedForClose&&block.HasLocalPlayerAccess()&&
                multiplayer!=null&&multiplayer.IsServer&&!multiplayer.MultiplayerActive;
        }

        private static void Set(IMyTerminalBlock block,long role)
        {
            if(!CanSet(block)||(role!=General&&!(role==ScoutPad&&block is IMyShipConnector)&&!(role==ScoutBed&&IsBed(block)))||role==Get(block))return;
            if(role==General)MyAPIGateway.Utilities.RemoveVariable(Key(block));
            else MyAPIGateway.Utilities.SetVariable<long>(Key(block),role);
        }

        internal void Register()
        {
            if(selector!=null||MyAPIGateway.TerminalControls==null)return;
            var control=MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlCombobox,IMyShipConnector>(ControlId);
            if(control==null)return;
            control.Title=MyStringId.GetOrCompute("Conquest Purpose");
            control.Tooltip=MyStringId.GetOrCompute("General keeps vanilla behavior. Scout Pad assigns this connector as a Conquest landing pad.");
            control.SupportsMultipleBlocks=false;
            control.Visible=block=>true;
            control.Enabled=CanSet;
            control.Getter=Get;
            control.Setter=Set;
            control.ComboBoxContent=items=>
            {
                items.Add(new MyTerminalControlComboBoxItem{Key=General,Value=MyStringId.GetOrCompute("General")});
                items.Add(new MyTerminalControlComboBoxItem{Key=ScoutPad,Value=MyStringId.GetOrCompute("Scout Pad")});
            };
            MyAPIGateway.TerminalControls.AddControl<IMyShipConnector>(control);
            selector=control;
            var bed=MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlCombobox,IMyCryoChamber>(ControlId+"_Bed");
            if(bed==null)return;
            bed.Title=MyStringId.GetOrCompute("Conquest Purpose");
            bed.Tooltip=MyStringId.GetOrCompute("Scout Bed reserves this bed for one recruited Conquest scout.");
            bed.SupportsMultipleBlocks=false;bed.Visible=IsBed;bed.Enabled=CanSet;bed.Getter=Get;bed.Setter=Set;
            bed.ComboBoxContent=items=>
            {
                items.Add(new MyTerminalControlComboBoxItem{Key=General,Value=MyStringId.GetOrCompute("General")});
                items.Add(new MyTerminalControlComboBoxItem{Key=ScoutBed,Value=MyStringId.GetOrCompute("Scout Bed")});
            };
            MyAPIGateway.TerminalControls.AddControl<IMyCryoChamber>(bed);
            bedSelector=bed;
        }

        public void Dispose()
        {
            if(selector==null)return;
            if(MyAPIGateway.TerminalControls!=null)MyAPIGateway.TerminalControls.RemoveControl<IMyShipConnector>(selector);
            selector=null;
            if(bedSelector!=null&&MyAPIGateway.TerminalControls!=null)MyAPIGateway.TerminalControls.RemoveControl<IMyCryoChamber>(bedSelector);
            bedSelector=null;
        }
    }
}

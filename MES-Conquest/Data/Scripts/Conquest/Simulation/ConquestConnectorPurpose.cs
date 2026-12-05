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
        private const long General=0,ScoutPad=1;
        private const string ControlId="MES_Conquest_ConnectorPurpose";
        private const string SavePrefix="MES_CONQUEST_CONNECTOR_PURPOSE_";
        private IMyTerminalControlCombobox selector;

        private static string Key(IMyTerminalBlock block)
        {return SavePrefix+block.EntityId.ToString(CultureInfo.InvariantCulture);}

        private static long Get(IMyTerminalBlock block)
        {
            long role;
            return block!=null&&MyAPIGateway.Utilities!=null&&
                MyAPIGateway.Utilities.GetVariable<long>(Key(block),out role)&&role==ScoutPad?ScoutPad:General;
        }

        internal static bool IsScoutPad(IMyShipConnector connector)
        {return Get(connector)==ScoutPad;}

        private static bool CanSet(IMyTerminalBlock block)
        {
            var multiplayer=MyAPIGateway.Multiplayer;
            return block!=null&&!block.Closed&&!block.MarkedForClose&&block.HasLocalPlayerAccess()&&
                multiplayer!=null&&multiplayer.IsServer&&!multiplayer.MultiplayerActive;
        }

        private static void Set(IMyTerminalBlock block,long role)
        {
            if(!CanSet(block)||(role!=General&&role!=ScoutPad)||role==Get(block))return;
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
        }

        public void Dispose()
        {
            if(selector==null)return;
            if(MyAPIGateway.TerminalControls!=null)MyAPIGateway.TerminalControls.RemoveControl<IMyShipConnector>(selector);
            selector=null;
        }
    }
}

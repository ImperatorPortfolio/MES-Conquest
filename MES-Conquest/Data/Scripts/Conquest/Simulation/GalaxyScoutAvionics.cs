using System;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Ingame;
using IMyTextSurfaceProvider = Sandbox.ModAPI.IMyTextSurfaceProvider;
using VRage.Game.GUI.TextPanel;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace Conquest
{
    // Presentation only. Also supports the manually pasted inspection blueprint:
    // no PB scripts, AI activation, or flight/connector commands are needed.
    internal sealed class GalaxyScoutAvionics
    {
        private const string Prefix="CQ Scout | ";
        private const string ManualName="CQ - Scout Mk I Advanced";
        private static readonly Color Ink=new Color(153,231,247);
        private static readonly Color Back=new Color(10,24,34);
        private readonly List<IMySlimBlock> blocks=new List<IMySlimBlock>();
        private readonly HashSet<IMyEntity> nearby=new HashSet<IMyEntity>();

        internal void RefreshManual(Vector3D player)
        {
            var area=new BoundingSphereD(player,100);
            nearby.Clear();
            MyAPIGateway.Entities.GetEntities(nearby,e=>e is VRage.Game.ModAPI.IMyCubeGrid&&!e.MarkedForClose&&
                ((VRage.Game.ModAPI.IMyCubeGrid)e).DisplayName==ManualName&&e.WorldAABB.Intersects(area));
            foreach(var e in nearby)Refresh((VRage.Game.ModAPI.IMyCubeGrid)e,0,null);
        }

        internal void Refresh(VRage.Game.ModAPI.IMyCubeGrid grid,long id,string phase)
        {
            blocks.Clear();grid.GetBlocks(blocks);
            IMyTextSurfaceProvider cockpit=null,mission=null,service=null;
            Sandbox.ModAPI.IMyRemoteControl remote=null;
            Sandbox.ModAPI.IMyShipConnector dock=null;
            double battery=0,batteryCap=0,hydrogen=0,hydrogenCap=0;
            int readyGyros=0,allGyros=0;
            bool camera=false,radio=false,damaged=false,iceWarning=false;
            foreach(var part in blocks)
            {
                var terminal=part.FatBlock as Sandbox.ModAPI.IMyTerminalBlock;if(terminal==null)continue;
                string name=terminal.CustomName;
                if(name==Prefix+"Mk I Cockpit")cockpit=terminal as IMyTextSurfaceProvider;
                if(name==Prefix+"Mission Monitor")mission=terminal as IMyTextSurfaceProvider;
                if(name==Prefix+"Service and Recovery")service=terminal as IMyTextSurfaceProvider;
                if(name=="CQ / Flight controller")remote=terminal as Sandbox.ModAPI.IMyRemoteControl;
                if(name==Prefix+"Dock")dock=terminal as Sandbox.ModAPI.IMyShipConnector;
                if(name==Prefix+"Survey Camera")camera=terminal.IsWorking;
                if(name==Prefix+"Uplink")
                {
                    var antenna=terminal as Sandbox.ModAPI.IMyRadioAntenna;
                    radio=antenna!=null&&antenna.IsWorking&&antenna.EnableBroadcasting;
                }
                var b=terminal as Sandbox.ModAPI.Ingame.IMyBatteryBlock;
                if(b!=null&&b.IsFunctional){battery+=b.CurrentStoredPower;batteryCap+=b.MaxStoredPower;}
                var tank=terminal as Sandbox.ModAPI.Ingame.IMyGasTank;
                if(tank!=null&&tank.IsFunctional){hydrogen+=tank.FilledRatio*tank.Capacity;hydrogenCap+=tank.Capacity;}
                var gyro=terminal as Sandbox.ModAPI.Ingame.IMyGyro;
                if(gyro!=null){allGyros++;if(gyro.IsWorking)readyGyros++;}
                if(terminal is Sandbox.ModAPI.Ingame.IMyThrust||gyro!=null||b!=null||tank!=null||
                    name==Prefix+"Dock"||name=="CQ / Flight controller"||name==Prefix+"Flight / gravity and obstacle avoidance")
                    damaged|=part.BuildIntegrity-part.CurrentDamage<part.MaxIntegrity*.8f;
                if(name==Prefix+"Low ice")
                {
                    var light=terminal as Sandbox.ModAPI.Ingame.IMyLightingBlock;
                    iceWarning=light!=null&&light.Enabled;
                }
            }
            if(cockpit==null||mission==null||service==null)return;
            bool locked=dock!=null&&dock.Status==MyShipConnectorStatus.Connected;
            double power=batteryCap>0?battery/batteryCap:0;
            double fuel=hydrogenCap>0?hydrogen/hydrogenCap:0;
            bool low=power<.25;
            string state=id==0?(locked?"DOCKED":"MANUAL / STANDBY"):Phase(phase);
            string title=id==0?"SCOUT MK I ADV":"SCOUT MK I #"+id;
            string speed=remote==null?"--":remote.GetShipSpeed().ToString("F1",CultureInfo.InvariantCulture);
            string flight=title+"\n"+state+"\n\nSPD "+speed+" m/s\nGYRO "+readyGyros+"/"+allGyros+
                "\nCAM "+(camera?"OK":"OFF")+"\nRADIO "+(radio?"OK":"OFF");
            string stores="SERVICE\n\nPWR "+Percent(power)+"\nH2  "+Percent(fuel)+
                "\nPAD "+(locked?"LOCKED":dock!=null&&dock.Status==MyShipConnectorStatus.Connectable?"IN RANGE":"OPEN")+
                "\n"+(damaged?"DAMAGE":low?"LOW POWER":iceWarning?"LOW ICE":"NO WARNINGS");
            Set(cockpit,4,flight,.67f);Set(cockpit,5,stores,.48f);
            Set(mission,0,flight,.65f);
            Set(mission,1,"CAMERA / RADIO\n\nSurvey "+(camera?"AVAILABLE":"OFFLINE")+"\nUplink "+(radio?"ONLINE":"OFFLINE")+
                "\n\n"+(id==0?"Manual blueprint":"Orders: Conquest Map"),.56f);
            Set(service,0,stores,.62f);
            Set(service,1,"CONTROL PANEL\n\n1-4 CAMERAS\n5 CHECK-IN\n6 BEACON\n7 DOCK\n8 WORK LIGHT",.53f);

            foreach(var part in blocks)
            {
                var lamp=part.FatBlock as Sandbox.ModAPI.Ingame.IMyLightingBlock;
                if(lamp==null)continue;
                switch(lamp.CustomName)
                {
                    case Prefix+"Proximity port": Colorize(lamp,new Color(246,71,79));break;
                    case Prefix+"Proximity starboard": Colorize(lamp,new Color(78,232,133));break;
                    case Prefix+"Low battery": Colorize(lamp,new Color(255,178,61));lamp.Enabled=low;break;
                    case Prefix+"Critical damage": Colorize(lamp,new Color(250,61,72));lamp.Enabled=damaged;break;
                    case Prefix+"Dock confirmed": Colorize(lamp,new Color(76,240,147));lamp.Enabled=locked;break;
                    case Prefix+"Low ice": Colorize(lamp,new Color(255,185,69));break;
                    case Prefix+"Work light": Colorize(lamp,new Color(228,241,255));break;
                }
            }
        }

        private static string Percent(double value){return (value*100).ToString("0",CultureInfo.InvariantCulture)+"%";}
        private static string Phase(string state)
        {
            if(string.IsNullOrEmpty(state))return "STANDBY";
            if(state.StartsWith("Docking held:",StringComparison.Ordinal))return "DOCKING HELD";
            if(state.StartsWith("Docked",StringComparison.Ordinal))return "DOCKED";
            if(state.IndexOf("Controlled drop",StringComparison.OrdinalIgnoreCase)>=0)return "CONTROLLED DROP";
            if(state.Length>24)return state.Substring(0,22).ToUpperInvariant()+"..";
            return state.ToUpperInvariant();
        }
        private static void Colorize(Sandbox.ModAPI.Ingame.IMyLightingBlock lamp,Color color)
        {if(lamp.Color!=color)lamp.Color=color;}

        private static void Set(IMyTextSurfaceProvider provider,int index,string text,float size)
        {
            if(provider.SurfaceCount<=index)return;
            var panel=provider.GetSurface(index);if(panel==null)return;
            if(panel.ContentType!=ContentType.TEXT_AND_IMAGE)panel.ContentType=ContentType.TEXT_AND_IMAGE;
            if(panel.Font!="Monospace")panel.Font="Monospace";
            if(panel.FontColor!=Ink)panel.FontColor=Ink;
            if(panel.BackgroundColor!=Back)panel.BackgroundColor=Back;
            if(Math.Abs(panel.FontSize-size)>.01f)panel.FontSize=size;
            if(panel.GetText()!=text)panel.WriteText(text);
        }
    }
}

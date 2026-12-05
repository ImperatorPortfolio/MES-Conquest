using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed class GalaxyPlayerHq
    {
        private struct Milestone
        {
            internal readonly int Blocks,Assemblers,Refineries;
            internal readonly double Power;
            internal Milestone(int blocks,int assemblers,int refineries,double power)
            {Blocks=blocks;Assemblers=assemblers;Refineries=refineries;Power=power;}
        }

        private static readonly Milestone[] Goals={
            new Milestone(0,0,0,0),new Milestone(60,1,0,.5),new Milestone(160,3,1,2),
            new Milestone(325,5,2,5),new Milestone(550,7,3,10)
        };
        private readonly List<IMySlimBlock> scan=new List<IMySlimBlock>();
        internal long Core,World,Faction;
        internal string GridName;
        internal int Blocks,Assemblers,Refineries,Level;
        internal double Power;
        internal bool Available,Online;

        internal void Refresh(GalaxyCampaignSave state,GalaxyHeadquarters head)
        {
            Available=false;Online=false;Core=0;World=0;Faction=0;GridName=null;
            Blocks=Assemblers=Refineries=0;Power=0;Level=1;
            if(head==null)return;
            World=head.World;Faction=state.Factions[head.Owner].NativeId;
            var anchor=state.Anchors.Find(a=>a.Owner==head.Owner&&a.World==head.World&&a.Cell==head.Cell&&a.Core!=0&&a.Online)??
                state.Anchors.Find(a=>a.Owner==head.Owner&&a.World==head.World&&a.Cell==head.Cell&&a.Core!=0);
            if(anchor==null)return;
            IMyEntity entity;
            if(!MyAPIGateway.Entities.TryGetEntityById(anchor.Core,out entity))return;
            var core=entity as IMyTerminalBlock;
            if(core==null||core.Closed||core.MarkedForClose||core.CubeGrid==null||!core.CubeGrid.IsStatic||
                GalaxyCoreObserver.Owner(core)!=Faction||Vector3D.DistanceSquared(anchor.Position,core.GetPosition())>75*75)return;
            var grid=core.CubeGrid;
            Core=core.EntityId;GridName=grid.DisplayName;Available=true;
            Online=anchor.Online&&core.IsFunctional&&core.IsWorking;
            scan.Clear();grid.GetBlocks(scan);
            foreach(var slim in scan)
            {
                if(slim.BuildLevelRatio<.99f)continue;
                Blocks++;
                var terminal=slim.FatBlock as IMyTerminalBlock;
                if(terminal==null||!terminal.IsFunctional||terminal.OwnerId!=0&&GalaxyCoreObserver.Owner(terminal)!=Faction)continue;
                if(terminal is Sandbox.ModAPI.Ingame.IMyAssembler&&
                    slim.BlockDefinition.Id.SubtypeName.IndexOf("Survival",StringComparison.OrdinalIgnoreCase)<0)Assemblers++;
                if(terminal is Sandbox.ModAPI.Ingame.IMyRefinery)Refineries++;
                var producer=terminal as Sandbox.ModAPI.Ingame.IMyPowerProducer;
                if(producer!=null)Power+=Math.Max(0,producer.MaxOutput);
            }
            scan.Clear();
            for(int i=1;i<Goals.Length;i++)
            {
                var goal=Goals[i];
                if(Blocks<goal.Blocks||Assemblers<goal.Assemblers||Refineries<goal.Refineries||Power+.001<goal.Power)break;
                Level=i+1;
            }
        }

        internal string[] NextGoals()
        {
            if(!Available||Level>=Goals.Length)return new string[0];
            var goal=Goals[Level];
            return new[]{
                Goal(Blocks,goal.Blocks,"completed blocks","Add "+Math.Max(0,goal.Blocks-Blocks)+" blocks"),
                Goal(Assemblers,goal.Assemblers,"assemblers","Add "+Math.Max(0,goal.Assemblers-Assemblers)+" assemblers"),
                Goal(Refineries,goal.Refineries,"refineries","Add "+Math.Max(0,goal.Refineries-Refineries)+" refineries"),
                PowerText(Power)+" / "+PowerText(goal.Power)+" MW output capacity"+(Power+.001<goal.Power?
                    "  |  Add "+PowerText(goal.Power-Power)+" MW":"")
            };
        }
        private static string Goal(int count,int required,string what,string action)
        {return count+" / "+required+" "+what+(count<required?"  |  "+action:"");}
        internal static string PowerText(double mw)
        {return mw.ToString("0.##",System.Globalization.CultureInfo.InvariantCulture);}
    }

    internal sealed partial class GalaxyCampaignRuntime
    {
        private readonly GalaxyPlayerHq playerHq=new GalaxyPlayerHq();
        private string factionActionResult;
        private bool capturingFactionAction;
        internal GalaxyPlayerHq HqSurvey{get{return playerHq;}}

        internal GalaxyHeadquarters FactionHq(int owner)
        {return State==null||owner<0?null:State.Sites.Find(x=>x.Owner==owner&&x.Primary);}

        internal IMyFaction NativePlayerFaction()
        {
            var session=MyAPIGateway.Session;
            var player=session==null?null:session.Player;
            var faction=player==null?null:session.Factions.TryGetPlayerFaction(player.IdentityId);
            return faction==null||faction.IsEveryoneNpc()?null:faction;
        }

        private void RefreshPlayerHq()
        {
            int owner=ReconOwner();
            var head=FactionHq(owner);
            playerHq.Refresh(State,head);
            if(head==null||!playerHq.Available||!playerHq.Online||head.UpgradeReady!=0||
                head.Level==playerHq.Level)return;
            var copy=GalaxyCampaignRules.Copy(State);
            var revised=copy.Sites.Find(h=>h.Owner==owner&&h.Primary);
            revised.Level=playerHq.Level;
            CommitRecon(copy);
            log("GALAXY PLAYER HQ "+playerHq.GridName+" tier="+revised.Level+" from physical Core grid");
        }

        internal string FactionAction(params string[] args)
        {
            capturingFactionAction=true;factionActionResult=null;
            try{Chat(args);return factionActionResult??"No change.";}
            catch(Exception e){log("GALAXY FACTION ACTION FAILED "+e);return "Order could not be completed; see game log.";}
            finally{capturingFactionAction=false;}
        }

        internal string FactionScoutPrice(int owner)
        {
            if(owner<0||State==null)return "";
            var faction=State.Factions[owner];
            bool starter=(!faction.StarterScoutIssued||faction.StarterScoutAirframe<5&&!State.Recon.Exists(x=>x.Owner==owner))&&
                !State.Operations.Exists(x=>x.Owner==owner&&x.Kind==GalaxyOperations.Scout);
            return starter?"Starter requisition":DebugFreeShipOrders?"0 SC (debug)":"75,000 SC";
        }
    }
}

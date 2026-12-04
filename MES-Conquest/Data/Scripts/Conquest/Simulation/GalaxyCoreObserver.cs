using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed class GalaxyCoreObserver
    {
        private readonly GalaxyCampaignRuntime runtime;
        private readonly HashSet<IMyEntity> nearby=new HashSet<IMyEntity>();
        private readonly List<IMySlimBlock> blocks=new List<IMySlimBlock>();
        private readonly List<IMyTerminalBlock> ready=new List<IMyTerminalBlock>();
        private IMyTerminalBlock candidate;
        private string detail="Build and power a Conquest AI Core on a station.";
        internal string Detail{get{return detail;}}

        internal GalaxyCoreObserver(GalaxyCampaignRuntime runtime){this.runtime=runtime;}

        internal static long Owner(IMyTerminalBlock block)
        {
            if(block==null||block.OwnerId==0)return 0;
            var owners=MyAPIGateway.Session.Factions.TryGetPlayerFaction(block.OwnerId);
            return owners==null?0:owners.FactionId;
        }

        internal static bool IsPlayerCore(IMySlimBlock block)
        {return block!=null&&block.BlockDefinition.Id.SubtypeName==CoreReplacementCatalogue.Remote;}

        private static bool Station(IMyTerminalBlock block)
        {return block!=null&&!block.Closed&&!block.MarkedForClose&&block.CubeGrid!=null&&block.CubeGrid.IsStatic;}

        private static bool On(IMyTerminalBlock block)
        {return Station(block)&&block.IsFunctional&&block.IsWorking;}

        internal void Scan(GalaxyCampaignSave s,Vector3D player,long identity)
        {
            var faction=MyAPIGateway.Session.Factions.TryGetPlayerFaction(identity);
            var active=new HashSet<long>();candidate=null;ready.Clear();
            foreach(var a in s.Anchors)
            {
                if(a.Core==0||!s.Factions[a.Owner].Player)continue;
                IMyEntity e;MyAPIGateway.Entities.TryGetEntityById(a.Core,out e);
                var b=e as IMyTerminalBlock;
                bool on=On(b)&&Owner(b)==s.Factions[a.Owner].NativeId&&Vector3D.DistanceSquared(b.GetPosition(),a.Position)<=75*75;
                if(on!=a.Online)runtime.CoreStatus(a.Core,on);
                active.Add(a.Core);
            }
            bool hasFaction=faction!=null&&!faction.IsEveryoneNpc();
            nearby.Clear();var vicinity=new BoundingSphereD(player,3500);
            MyAPIGateway.Entities.GetEntities(nearby,e=>e is IMyCubeGrid&&!e.MarkedForClose&&e.WorldAABB.Intersects(vicinity));
            float blockedDistance=float.MaxValue;
            string blocked=null;
            foreach(var e in nearby)
            {
                var grid=(IMyCubeGrid)e;blocks.Clear();grid.GetBlocks(blocks,CoreReplacementCatalogue.IsCore);
                foreach(var slim in blocks)
                {
                    var b=slim.FatBlock as IMyTerminalBlock;
                    if(b==null||active.Contains(b.EntityId)||!hasFaction&&b.OwnerId!=identity)continue;
                    float distance=(float)Vector3D.DistanceSquared(player,b.GetPosition());
                    if(distance>3500*3500)continue;
                    string problem=!IsPlayerCore(slim)?"Legacy Core. Build the Conquest AI Core instead.":
                        !hasFaction?"Conquest Core detected. Create or join a player faction; keep this Core powered.":
                        Owner(b)!=faction.FactionId?"This Core is not owned by your faction.":
                        !Station(b)?"This Core is on a ship. Convert the grid to a station.":
                        !b.IsFunctional?"Weld the Conquest AI Core to working integrity.":
                        !b.IsWorking?"Power and enable the Conquest AI Core.":null;
                    if(problem==null)problem=runtime.PlacementBlocker(b.GetPosition(),faction.FactionId);
                    if(problem!=null)
                    {
                        if(distance<blockedDistance){blocked=problem;blockedDistance=distance;}
                        continue;
                    }
                    ready.Add(b);
                }
            }
            if(ready.Count==0)
            {
                int slot=hasFaction?GalaxyFronts.Slot(s,faction.FactionId):-1;
                string before=detail;
                detail=blocked??(slot>=0?(GalaxyFronts.PoweredHead(s,slot)?"HQ Core online":
                    "HQ Core offline or lost. Restore power or commission a nearby replacement."):"No Conquest AI Core on a nearby grid.");
                if(blocked!=null&&detail!=before)
                    runtime.ShowCoreRejected(detail);
                return;
            }
            ready.Sort((a,b)=>Vector3D.DistanceSquared(player,a.GetPosition()).CompareTo(Vector3D.DistanceSquared(player,b.GetPosition())));
            string rejected=null;
            foreach(var block in ready)
            {
                candidate=block;
                string reason=Activate(identity);
                if(reason==null)
                {
                    detail=GalaxyFronts.Slot(s,faction.FactionId)<0?"HQ commissioned. Your faction now controls this sector.":
                        "Core registered. See the updated campaign map.";
                    return;
                }
                if(rejected==null)rejected=reason;
            }
            candidate=ready[0];
            if(rejected!=null&&rejected!=detail)runtime.ShowCoreRejected(rejected);
            detail=rejected??"No eligible Core nearby.";
        }

        internal string Activate(long identity)
        {
            if(candidate==null||!On(candidate))return detail;
            var faction=MyAPIGateway.Session.Factions.TryGetPlayerFaction(identity);
            if(faction==null||faction.IsEveryoneNpc()||Owner(candidate)!=faction.FactionId)return "This Core is not owned by your faction.";
            var player=MyAPIGateway.Session.Player;
            if(player==null||Vector3D.DistanceSquared(player.GetPosition(),candidate.GetPosition())>3500*3500)return "Move closer to this Core.";
            string result=runtime.Commission(faction.FactionId,candidate.EntityId,candidate.GetPosition());
            if(result==null)candidate=null;
            return result;
        }
    }
}

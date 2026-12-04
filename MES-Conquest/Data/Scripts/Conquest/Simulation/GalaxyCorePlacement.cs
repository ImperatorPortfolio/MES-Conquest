using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ModAPI;

namespace Conquest
{
    // Native building does not expose a per-cell veto. Roll back fresh blocks
    // once their native builder ID is available; never remove a loaded Core,
    // a captured NPC objective or unrelated blocks on its grid.
    internal sealed class GalaxyCorePlacement : IDisposable
    {
        private readonly GalaxyCampaignRuntime runtime;
        private readonly HashSet<IMyCubeGrid> attached=new HashSet<IMyCubeGrid>();
        private readonly HashSet<IMyEntity> existing=new HashSet<IMyEntity>();
        private readonly HashSet<long> observedCores=new HashSet<long>();
        private readonly List<IMySlimBlock> queued=new List<IMySlimBlock>();
        private readonly List<IMySlimBlock> search=new List<IMySlimBlock>();
        private bool started;

        internal GalaxyCorePlacement(GalaxyCampaignRuntime runtime){this.runtime=runtime;}

        internal void Start()
        {
            if(started)return;started=true;
            MyAPIGateway.Entities.GetEntities(existing,e=>e is IMyCubeGrid);
            foreach(var e in existing)
            {
                var old=(IMyCubeGrid)e;Attach(old);
                search.Clear();old.GetBlocks(search,GalaxyCoreObserver.IsPlayerCore);
                foreach(var b in search)if(b.FatBlock!=null)observedCores.Add(b.FatBlock.EntityId);
            }
            existing.Clear();
            MyAPIGateway.Entities.OnEntityAdd+=Added;
        }

        private void Attach(IMyCubeGrid g)
        {
            if(!attached.Add(g))return;
            g.OnBlockAdded+=BlockAdded;
            g.OnClose+=Closed;
        }

        private void Closed(IMyEntity e)
        {
            var g=e as IMyCubeGrid;
            if(g==null)return;
            g.OnBlockAdded-=BlockAdded;g.OnClose-=Closed;attached.Remove(g);
        }

        private void Added(IMyEntity e)
        {
            var g=e as IMyCubeGrid;if(g==null)return;
            Attach(g);
            if(g.Min!=g.Max)return;
            search.Clear();g.GetBlocks(search,GalaxyCoreObserver.IsPlayerCore);
            foreach(var b in search)BlockAdded(b);
        }

        private void BlockAdded(IMySlimBlock b)
        {
            if(GalaxyCoreObserver.IsPlayerCore(b)&&!queued.Contains(b))queued.Add(b);
        }

        internal void Check()
        {
            if(queued.Count==0)return;
            var player=MyAPIGateway.Session.Player;if(player==null)return;
            var faction=MyAPIGateway.Session.Factions.TryGetPlayerFaction(player.IdentityId);
            long factionId=faction==null?0:faction.FactionId;
            for(int i=queued.Count-1;i>=0;i--)
            {
                var b=queued[i];queued.RemoveAt(i);
                var grid=b.CubeGrid;var core=b.FatBlock as IMyFunctionalBlock;
                if(grid==null||grid.Closed||grid.MarkedForClose||core==null||core.Closed||grid.GetCubeBlock(b.Position)!=b)continue;
                if(!observedCores.Add(core.EntityId))continue;
                var native=b.GetObjectBuilder();
                if(native==null||native.BuiltBy!=player.IdentityId)continue;
                // Do not touch the recorded physical HQ objectives. Cloned
                // NPC grids use a different builder; this also handles restores.
                if(runtime.State.Anchors.Exists(a=>a.Core==core.EntityId))continue;
                string denied=runtime.PlacementBlocker(core.GetPosition(),factionId);
                if(denied==null)continue;
                core.Enabled=false;
                bool removed=false;
                if(!grid.WillRemoveBlockSplitGrid(b))
                {
                    if(MyAPIGateway.Session.CreativeMode)
                    {
                        grid.RemoveBlock(b,true);removed=true;
                    }
                    else if(player.Character!=null&&b.BuildLevelRatio<=.15f)
                    {
                        var inv=player.Character.GetInventory();
                        if(inv!=null&&inv.CurrentVolume<inv.MaxVolume*(VRage.MyFixedPoint).8)
                        {
                            b.DecreaseMountLevel(b.MaxIntegrity+1,inv,false);
                            if(grid.GetCubeBlock(b.Position)==b&&b.Integrity<=.001f)grid.RemoveBlock(b,true);
                            removed=grid.GetCubeBlock(b.Position)!=b;
                        }
                    }
                }
                runtime.ShowCoreRejected(denied+(removed?" Placement cancelled.":" Core disabled. Grind it down to recover the parts."));
            }
        }

        public void Dispose()
        {
            if(!started)return;started=false;
            if(MyAPIGateway.Entities!=null)MyAPIGateway.Entities.OnEntityAdd-=Added;
            foreach(var g in attached){g.OnBlockAdded-=BlockAdded;g.OnClose-=Closed;}
            attached.Clear();queued.Clear();observedCores.Clear();
        }
    }
}

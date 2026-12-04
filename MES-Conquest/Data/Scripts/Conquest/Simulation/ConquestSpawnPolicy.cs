using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed class ConquestSpawnPolicy : IDisposable
    {
        private const long MesId=1521905890;
        private static readonly string[] Types={"SpaceCargoShip","LunarCargoShip","RandomEncounter","PlanetaryCargoShip","GravityCargoShip",
            "PlanetaryInstallation","WaterSurfaceStation","UnderWaterStation","BossEncounter","BossSpace","BossAtmo","BossGravity",
            "Creature","ForcedCreature","OtherNPC","StaticEncounter","StaticEncounterPlanet","StaticEncounterSpace","DryLandInstallation","DroneEncounter"};
        private static readonly string[] Settings={
            "/MES.Settings.DisableSpawns","/MES.Settings.DroneEncounters.EnableSpawns.false",
            "/MES.Settings.SpaceCargoShips.EnableWaveSpawner.false","/MES.Settings.PlanetaryCargoShips.EnableWaveSpawner.false",
            "/MES.Settings.Creatures.EnableWaveSpawner.false","/MES.Settings.General.UseMaxNpcGrids.true",
            "/MES.Settings.General.MaxGlobalNpcGrids.0"
        };
        private readonly Action<string> log;
        private Action<string,MatrixD,long,ulong> mes;
        private Action<string,List<string>> enumerate;
        private Action<string,bool> toggle;
        private bool mesApplied,nativeApplied,disposed;
        private int frame,groups,aiBlocks;
        private readonly HashSet<IMyEntity> grids=new HashSet<IMyEntity>();
        private readonly List<IMySlimBlock> blocks=new List<IMySlimBlock>();

        internal ConquestSpawnPolicy(Action<string> log)
        {
            this.log=log;
            MyAPIGateway.Utilities.RegisterMessageHandler(MesId,Receive);
        }

        private void Receive(object message)
        {
            var api=message as Dictionary<string,Delegate>;if(api==null||disposed)return;
            Delegate entry;
            if(api.TryGetValue("ChatCommand",out entry))mes=entry as Action<string,MatrixD,long,ulong>;
            if(api.TryGetValue("GetSpawnGroupsByType",out entry))enumerate=entry as Action<string,List<string>>;
            if(api.TryGetValue("ToggleSpawnGroupEnabled",out entry))toggle=entry as Action<string,bool>;
        }

        internal string Summary
        {get{return "Vanilla "+(nativeApplied?"ambient off":"not set")+" | MES "+(mesApplied?groups+" groups disabled":mes==null?"not connected":"pending")+
            " | AiEnabled "+aiBlocks+" automatic spawner blocks disabled";}}

        internal static void ApplyVanilla(VRage.Game.MyObjectBuilder_SessionSettings s)
        {
            s.CargoShipsEnabled=false;s.EnableContainerDrops=false;s.EnableEncounters=false;
            s.EnableDrones=false;s.MaxDrones=0;s.EnableWolfs=false;s.EnableSpiders=false;
            s.EnablePlanetaryEncounters=false;s.GlobalEncounterCap=0;
        }

        internal void Tick(IMyPlayer player)
        {
            frame++;
            if(!nativeApplied||frame%300==0)
            {
                var s=MyAPIGateway.Session.SessionSettings;
                if(s!=null)
                {
                    ApplyVanilla(s);
                    if(!nativeApplied)log("GALAXY SPAWN vanilla ambient disabled; economy stations retained");
                    nativeApplied=true;
                }
            }
            if(!mesApplied&&mes!=null)
            {
                mesApplied=true;
                try
                {
                    var p=MatrixD.CreateTranslation(player.GetPosition());
                    foreach(string setting in Settings)mes(setting,p,player.IdentityId,player.SteamUserId);
                    if(enumerate!=null&&toggle!=null)DisableGroups();
                    log("GALAXY SPAWN MES ambient disabled; "+groups+" spawn groups locked");
                }
                catch(Exception e){mesApplied=false;mes=null;log("GALAXY SPAWN MES setup failed "+e.Message);}
            }
            if(mesApplied&&enumerate!=null&&toggle!=null&&frame%1800==0)DisableGroups();
            if(frame%120!=1)return;
            grids.Clear();MyAPIGateway.Entities.GetEntities(grids,e=>e is IMyCubeGrid&&!e.MarkedForClose);
            foreach(var e in grids)
            {
                blocks.Clear();((IMyCubeGrid)e).GetBlocks(blocks,b=>b.BlockDefinition.Id.SubtypeName=="BotSpawner");
                foreach(var b in blocks)
                {
                    var functional=b.FatBlock as IMyFunctionalBlock;
                    if(functional==null||!functional.Enabled)continue;
                    functional.Enabled=false;aiBlocks++;
                    log("GALAXY SPAWN disabled autonomous AiEnabled spawner block="+functional.EntityId);
                }
            }
        }

        private void DisableGroups()
        {
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var results=new List<string>();
            foreach(string type in Types)
            {
                results.Clear();enumerate(type,results);
                foreach(var n in results)names.Add(n);
            }
            foreach(string n in names)toggle(n,false);
            groups=names.Count;
        }

        public void Dispose()
        {
            if(disposed)return;disposed=true;
            if(MyAPIGateway.Utilities!=null)MyAPIGateway.Utilities.UnregisterMessageHandler(MesId,Receive);
        }
    }
}

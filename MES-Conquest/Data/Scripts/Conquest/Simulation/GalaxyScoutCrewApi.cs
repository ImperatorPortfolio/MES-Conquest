using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using ProtoBuf;
using Sandbox.ModAPI;
using VRage;
using VRage.Game.ModAPI;
using VRageMath;

namespace Conquest
{
    // Bridge only the published AiEnabled crew/pathing calls. Register in
    // LoadData because AiEnabled publishes delegates during its own startup.
    internal static class GalaxyScoutCrewApi
    {
        private const long Channel=2408831996;
        private static Func<bool> canSpawn;
        private static Func<MyPositionAndOrientation,byte[],MyCubeGrid,long?,Action<IMyCharacter,long>,long> spawn;
        private static Func<long,Vector3D,bool> go;
        private static Func<long,IMyCockpit,bool> seat;
        private static Func<long,bool> unseat,remove;
        private static Func<long,long> owner;
        private static Func<long,MyCubeGrid,Vector3D,Vector3D?,bool,Vector3D?> node;
        private static Func<long,bool,bool> tools;
        private static Func<long,byte[],bool> update;
        private static T Get<T>(Dictionary<string,Delegate> d,string name) where T:class
        {Delegate value;return d.TryGetValue(name,out value)?value as T:null;}
        private static void Receive(object payload)
        {
            var d=payload as Dictionary<string,Delegate>;
            if(d==null)return;
            canSpawn=Get<Func<bool>>(d,"CanSpawn");
            spawn=Get<Func<MyPositionAndOrientation,byte[],MyCubeGrid,long?,Action<IMyCharacter,long>,long>>(d,"SpawnBotCustomQueuedWithId");
            go=Get<Func<long,Vector3D,bool>>(d,"SetBotOverride");
            seat=Get<Func<long,IMyCockpit,bool>>(d,"TrySeatBot");
            unseat=Get<Func<long,bool>>(d,"TryRemoveBotFromSeat");
            remove=Get<Func<long,bool>>(d,"RemoveBot");
            owner=Get<Func<long,long>>(d,"GetBotOwnerId");
            node=Get<Func<long,MyCubeGrid,Vector3D,Vector3D?,bool,Vector3D?>>(d,"GetClosestValidNodeNew");
            tools=Get<Func<long,bool,bool>>(d,"SetToolsEnabled");
            update=Get<Func<long,byte[],bool>>(d,"UpdateBotSpawnData");
        }
        internal static void Register(){MyAPIGateway.Utilities.RegisterMessageHandler(Channel,Receive);}
        internal static void Dispose()
        {
            MyAPIGateway.Utilities.UnregisterMessageHandler(Channel,Receive);
            canSpawn=null;spawn=null;go=null;seat=null;unseat=null;remove=null;owner=null;node=null;tools=null;update=null;
        }
        internal static bool Available{get{return spawn!=null&&canSpawn!=null&&go!=null&&seat!=null&&unseat!=null&&remove!=null&&owner!=null;}}
        // Match AiEnabled's published SpawnData field numbers. Send explicit
        // false where AiEnabled's default enables a behaviour.
        [ProtoContract]
        public sealed class WalkingCrew
        {
            [ProtoMember(1)] public bool? CanUseAirNodes;
            [ProtoMember(2)] public bool? CanUseSpaceNodes=false;
            [ProtoMember(3)] public bool UseGroundNodesFirst=true;
            [ProtoMember(6)] public bool CanUseLadders=true;
            [ProtoMember(7)] public bool CanUseSeats=true;
            [ProtoMember(9)] public string DisplayName;
            [ProtoMember(10)] public string BotSubtype="Default_Astronaut";
            [ProtoMember(11)] public string BotRole="CREW";
            [ProtoMember(27)] public bool AllowMapTransitions=true;
            [ProtoMember(28)] public bool? AllowIdleMovement=false;
        }
        internal static long Spawn(string name,MyPositionAndOrientation pose,IMyCubeGrid grid,long identity,Action<IMyCharacter,long> done)
        {
            if(!Available||!canSpawn())return -1;
            var payload=MyAPIGateway.Utilities.SerializeToBinary(new WalkingCrew{DisplayName=name,CanUseAirNodes=JetpacksAllowed});
            return spawn(pose,payload,grid as MyCubeGrid,identity,done);
        }
        internal static bool JetpacksAllowed
        {get{return MyAPIGateway.Session!=null&&MyAPIGateway.Session.SessionSettings.EnableJetpack;}}
        internal static bool ReadyToSpawn
        {get{return Available&&canSpawn();}}
        internal static void AllowCrewFlight(long bot,string name)
        {
            if(update!=null&&JetpacksAllowed)
                update(bot,MyAPIGateway.Utilities.SerializeToBinary(new WalkingCrew{DisplayName=name,CanUseAirNodes=true}));
        }
        internal static bool Owns(IMyCharacter bot,long identity)
        {return bot!=null&&identity!=0&&owner!=null&&owner(bot.EntityId)==identity;}
        internal static bool Walk(long bot,Vector3D point){return go!=null&&go(bot,point);}
        internal static bool Board(long bot,IMyCockpit cockpit){return seat!=null&&seat(bot,cockpit);}
        internal static bool Disembark(long bot){return unseat!=null&&unseat(bot);}
        internal static bool Hide(long bot){return remove!=null&&remove(bot);}
        internal static void DisableTools(long bot){if(tools!=null)tools(bot,false);}
        internal static Vector3D? GroundNode(long bot,IMyCubeGrid grid,Vector3D point,Vector3D? up,bool air=false)
        {return node==null?null:node(bot,grid as MyCubeGrid,point,up,air);}
    }
}

using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Ingame;
using VRage.Game;
using VRage.Game.ModAPI;
using VRageMath;

namespace Conquest
{
    // Physical manifest, separate from the paid strategic route. A passenger
    // remains the same saved character throughout; this bridge never spawns one.
    public sealed class GalaxyLineSeatBinding
    {
        public long Character, SeatEntity;
        public int Number;
        public bool Released;
    }

    public sealed class GalaxyLineTransfer
    {
        public long Operation,Voyage,Carrier,Staging,Faction,Destination;
        public int Phase;
        public bool OriginReturn;
        public Vector3D Landing;
        public List<GalaxyLineSeatBinding> Seats=new List<GalaxyLineSeatBinding>();
    }

    public sealed class GalaxyLineTransferArchive
    {
        public long Seed;
        public List<GalaxyLineTransfer> Records=new List<GalaxyLineTransfer>();
    }

    internal sealed partial class GalaxyPhysicalAssets
    {
        private const string LineTransportKey="MES_CONQUEST_GALAXY_LINE_TRANSPORT_V1";
        private const int LineAttaching=0, LineBoarded=1, LineUnloading=2, LineUnloaded=3;
        private const double LineApproach=48, LineSeatReach=55;
        private GalaxyLineTransferArchive lineTransfers;

        private void EnsureLineTransfers(GalaxyCampaignSave s)
        {
            if(lineTransfers!=null)return;
            string xml;
            var loaded=MyAPIGateway.Utilities.GetVariable<string>(LineTransportKey,out xml)?
                MyAPIGateway.Utilities.SerializeFromXML<GalaxyLineTransferArchive>(xml):
                new GalaxyLineTransferArchive{Seed=s.Seed};
            if(loaded==null||loaded.Seed!=s.Seed||loaded.Records==null)
                throw new InvalidOperationException("Troop-transfer archive belongs to another campaign.");
            var units=new HashSet<long>();var routes=new HashSet<long>();var hulls=new HashSet<long>();var passengers=new HashSet<long>();
            foreach(var m in loaded.Records)
            {
                if(m==null||m.Operation<=0||m.Voyage<=0||m.Carrier<=0||m.Staging<=0||m.Faction<=0||
                    m.Carrier==m.Staging||m.Destination<=0||m.Phase<LineAttaching||m.Phase>LineUnloaded||
                    m.Seats==null||m.Seats.Count<1||m.Seats.Count>12||!units.Add(m.Operation)||!routes.Add(m.Voyage)||!hulls.Add(m.Carrier))
                    throw new InvalidOperationException("Invalid troop-transfer manifest.");
                var numbers=new HashSet<int>();var seats=new HashSet<long>();
                foreach(var b in m.Seats)
                    if(b==null||b.Character<=0||b.SeatEntity<=0||b.Number<1||b.Number>12||
                        !numbers.Add(b.Number)||!seats.Add(b.SeatEntity)||!passengers.Add(b.Character)||
                        b.Released&&m.Phase<LineUnloading||!b.Released&&m.Phase==LineUnloaded)
                        throw new InvalidOperationException("Invalid troop-transfer passenger.");
            }
            lineTransfers=loaded;
        }

        private void SaveLineTransfers()
        {MyAPIGateway.Utilities.SetVariable<string>(LineTransportKey,MyAPIGateway.Utilities.SerializeToXML(lineTransfers));}

        private GalaxyLineTransfer LineManifest(GalaxyCampaignSave s,long operation)
        {
            EnsureLineTransfers(s);
            return lineTransfers.Records.Find(m=>m.Operation==operation);
        }

        internal bool HasLineManifestForVoyage(long voyage)
        {
            var s=runtime.State;
            if(s==null)return false;
            EnsureLineTransfers(s);
            return lineTransfers.Records.Exists(x=>x.Voyage==voyage);
        }

        internal bool HasLineTransport(long opId)
        {
            var s=runtime.State;
            if(s==null)return false;
            var manifest=LineManifest(s,opId);
            if(manifest==null)return false;
            // A save between strategic completion and physical unlock is recoverable.
            if(manifest.Phase!=LineUnloaded)return true;
            if(manifest.OriginReturn)FinishLineOriginReturn(manifest.Operation,manifest.Voyage);
            else ReleaseLineTransport(manifest.Operation,manifest.Voyage);
            return LineManifest(s,opId)!=null;
        }

        private bool TryLineTransport(GalaxyCampaignSave s,long opId,long voyageId,IMyCubeGrid carrier,
            out GalaxyOperation op,out GalaxyExpedition route,out GalaxyPhysicalAssetRecord rec)
        {
            op=null;route=null;rec=null;
            if(s==null||carrier==null||opId<=0||voyageId<=0||!s.PlayEnabled||
                MyAPIGateway.Multiplayer!=null&&!MyAPIGateway.Multiplayer.IsServer)return false;
            route=s.Expeditions.Find(x=>x.Id==voyageId);
            op=s.Operations.Find(x=>x.Id==opId);
            if(route==null||route.Kind!=GalaxyExpeditions.Dropship||route.Paid<=0||route.Carrier!=carrier.EntityId||
                op==null||op.Paid<=0||op.Owner<0||op.Owner>=s.Factions.Count||op.Owner!=route.Owner||
                s.Factions[op.Owner].Defeated||!PlayerTroopOrder(s,op)||op.ProductionRole!="LINE"||
                op.Ready>s.Turn||op.Strength<=0)
                return false;
            IMyCubeGrid native;
            if(!TryCargoCarrier(carrier.EntityId,route,out native)||native.EntityId!=carrier.EntityId)
                return false;
            Ensure(s);
            return byId.TryGetValue(opId,out rec)&&rec.Faction==s.Factions[op.Owner].NativeId;
        }

        private static bool LineCommanderNear(long faction,IMyCubeGrid carrier)
        {
            var s=MyAPIGateway.Session;var p=s==null?null:s.Player;
            if(p==null||p.Character==null)return false;
            var owner=s.Factions.TryGetPlayerFaction(p.IdentityId);
            return owner!=null&&owner.FactionId==faction&&
                Vector3D.DistanceSquared(p.Character.GetPosition(),carrier.GetPosition())<=LineApproach*LineApproach;
        }

        private static IMyCharacter LineMember(GalaxyPhysicalAssetRecord r,long id)
        {
            if(!r.Crew.Contains(id))return null;
            var c=Crew(r,id);
            if(c==null||c.IsDead||c.ControllerInfo==null||c.ControllerInfo.ControllingIdentityId==0)return null;
            var owner=MyAPIGateway.Session.Factions.TryGetPlayerFaction(c.ControllerInfo.ControllingIdentityId);
            return owner!=null&&owner.FactionId==r.Faction?c:null;
        }

        private static Sandbox.ModAPI.IMyCockpit BoundJackalSeat(IMyCubeGrid carrier,GalaxyLineSeatBinding b)
        {
            var chair=JackalPassengerSeat(carrier,b.Number);
            return chair!=null&&chair.EntityId==b.SeatEntity?chair:null;
        }

        private static bool LineSeated(Sandbox.ModAPI.IMyCockpit chair,IMyCharacter bot)
        {
            var sitting=chair==null?null:chair.Pilot as IMyCharacter;
            return bot!=null&&sitting!=null&&sitting.IsBot&&!sitting.IsPlayer&&sitting.EntityId==bot.EntityId;
        }

        private bool JackalParkedAtOrigin(GalaxyCampaignSave s,GalaxyExpedition route,IMyCubeGrid deck)
        {
            var w=GalaxyCampaignRules.Find(s,route.Origin);
            var p=runtime.Surface(route.Origin);
            if(w==null||p==null||((VRage.Game.ModAPI.Ingame.IMyCubeGrid)deck).LinearVelocity.LengthSquared()>.25)return false;
            var centre=deck.GetPosition();var offset=centre-w.Centre;
            var radius=offset.Length();
            if(double.IsNaN(radius)||double.IsInfinity(radius)||radius<w.Radius*.8||radius>w.Radius*1.2)return false;
            var up=Vector3D.Normalize(offset);
            if(Vector3D.Dot(up,deck.WorldMatrix.Up)<.98)return false;
            for(int side=-1;side<=1;side+=2)
            for(int foot=0;foot<2;foot++)
            {
                double z=foot==0?JackalFrame.NoseFootZ:JackalFrame.AftFootZ;
                var pad=deck.GetCubeBlock(new Vector3I((int)(side*JackalFrame.FootHalfX*2),-6,(int)(z*2)-1));
                if(pad==null||!(pad.FatBlock is SpaceEngineers.Game.ModAPI.IMyLandingGear))return false;
                var shoe=centre+deck.WorldMatrix.Right*(side*JackalFrame.FootHalfX)-
                    deck.WorldMatrix.Forward*z-deck.WorldMatrix.Up*CargoFootY;
                var hit=Voxel(p,shoe,up);
                if(!hit.HasValue)return false;
                double gap=Vector3D.Dot(shoe-hit.Value,up);
                if(double.IsNaN(gap)||gap<-.30||gap>.45)return false;
            }
            return true;
        }

        private bool MayRetireLineStaging(GalaxyPhysicalAssetRecord r,IMyCubeGrid staging,IMyCubeGrid jackal)
        {
            if(staging==null||staging.EntityId==jackal.EntityId||staging.WorldAABB.Intersects(jackal.WorldAABB)||
                Vector3D.DistanceSquared(staging.GetPosition(),jackal.GetPosition())>LineApproach*LineApproach||
                ((VRage.Game.ModAPI.Ingame.IMyCubeGrid)staging).LinearVelocity.LengthSquared()>.25||
                !SafeOwner(staging,r.Faction,true)||MyAPIGateway.Players==null||
                MyAPIGateway.Players.GetPlayerControllingEntity(staging)!=null)return false;
            facilityBlocks.Clear();
            staging.GetBlocks(facilityBlocks,b=>b.FatBlock is Sandbox.ModAPI.IMyShipController||
                b.FatBlock is Sandbox.ModAPI.IMyShipConnector);
            foreach(var b in facilityBlocks)
            {
                var control=b.FatBlock as Sandbox.ModAPI.IMyShipController;
                var chair=b.FatBlock as Sandbox.ModAPI.IMyCockpit;
                var connector=b.FatBlock as Sandbox.ModAPI.IMyShipConnector;
                if(control!=null&&control.IsUnderControl||chair!=null&&chair.Pilot!=null||
                    connector!=null&&connector.Status==MyShipConnectorStatus.Connected)return false;
            }
            var bounds=staging.WorldAABB;
            nearby.Clear();
            MyAPIGateway.Entities.GetEntities(nearby,e=>e is IMyCharacter&&!e.MarkedForClose&&
                !r.Crew.Contains(e.EntityId)&&bounds.Intersects(e.WorldAABB));
            if(nearby.Count!=0)return false;
            onlinePatrolPlayers.Clear();
            MyAPIGateway.Players.GetPlayers(onlinePatrolPlayers,p=>!p.IsBot);
            foreach(var p in onlinePatrolPlayers)
            {
                if(p.Character==null)continue;
                var pos=p.Character.GetPosition();
                var closest=Vector3D.Clamp(pos,staging.WorldAABB.Min,staging.WorldAABB.Max);
                if(Vector3D.DistanceSquared(pos,closest)<=4)return false;
            }
            return true;
        }

        private bool UndoLineBoarding(GalaxyPhysicalAssetRecord r,IMyCubeGrid jackal,GalaxyLineTransfer manifest)
        {
            bool clear=true;
            foreach(var b in manifest.Seats)
            {
                var chair=BoundJackalSeat(jackal,b);
                var bot=LineMember(r,b.Character);
                if(chair==null)
                {
                    if(bot==null||bot.Parent!=null)clear=false;
                    continue;
                }
                var pilot=chair.Pilot as IMyCharacter;
                if(pilot==null||pilot.EntityId!=b.Character)
                {
                    if(bot==null||bot.Parent!=null)clear=false;
                    continue;
                }
                if(!LineSeated(chair,bot)){clear=false;continue;}
                chair.RemovePilot();
                if(LineSeated(chair,bot))clear=false;
            }
            if(clear)
            {
                lineTransfers.Records.Remove(manifest);
                SaveLineTransfers();
            }
            return clear;
        }

        internal string LoadLineTroops(GalaxyCampaignSave s,long operationId,long voyageId,IMyCubeGrid carrier)
        {
            GalaxyOperation op;GalaxyExpedition route;GalaxyPhysicalAssetRecord rec;
            if(!TryLineTransport(s,operationId,voyageId,carrier,out op,out route,out rec)||
                op.World!=route.Origin||op.Target>=0||op.Returning||!GalaxyExpeditions.Open(route))
                return "Boarding requires an idle paid line squad and its commissioned Jackal.";
            if(!LineCommanderNear(rec.Faction,carrier)||!JackalParkedAtOrigin(s,route,carrier))
                return "Approach your landed Jackal on the origin planet before boarding.";
            var manifest=LineManifest(s,op.Id);
            if(lineTransfers.Records.Exists(m=>m.Operation!=op.Id&&(m.Voyage==route.Id||m.Carrier==carrier.EntityId)))
                return "This Jackal already has a passenger manifest.";
            if(manifest!=null&&(manifest.Voyage!=route.Id||manifest.Carrier!=carrier.EntityId||
                manifest.Faction!=rec.Faction||manifest.Destination!=route.Destination))
                return "This squad already has another transport manifest.";
            if(manifest!=null&&manifest.Phase==LineBoarded)
            {
                if(!ManifestPassengersSeated(rec,carrier,manifest))return "The existing passenger manifest is no longer seated.";
                var waiting=Grid(rec);
                if(waiting!=null)
                {
                    if(waiting.EntityId!=manifest.Staging||string.IsNullOrEmpty(rec.Snapshot)||
                        !MayRetireLineStaging(rec,waiting,carrier))return "The original staging grid is not safe to pack.";
                    rec.Closing=true;Save();waiting.Close();
                }
                else if(!rec.Closing&&rec.Grid!=0||string.IsNullOrEmpty(rec.Snapshot))
                    return "The archived staging grid needs recovery before departure.";
                return null;
            }
            if(manifest!=null&&manifest.Phase!=LineAttaching)return "This voyage is already unloading.";
            var staging=Grid(rec);
            if(!MayRetireLineStaging(rec,staging,carrier)||rec.Closing)
                return "Park within 48 m of the squad and clear its staging grid, controls and attached grids.";
            int count=Math.Max(0,op.Strength-Math.Max(0,rec.CrewLost-op.PhysicalLosses));
            if(count<1||count>12||rec.Crew.Count!=count||rec.PendingPatrolCrew!=0)
                return "Wait for every surviving squad member to deploy.";
            if(manifest!=null&&manifest.Staging!=staging.EntityId)
                return "The original staging grid is not present.";
            if(manifest==null)
            {
                manifest=new GalaxyLineTransfer{Operation=op.Id,Voyage=route.Id,Carrier=carrier.EntityId,
                    Staging=staging.EntityId,Faction=rec.Faction,Destination=route.Destination,Phase=LineAttaching};
                for(int seat=1;seat<=12&&manifest.Seats.Count<count;seat++)
                {
                    var chair=JackalPassengerSeat(carrier,seat);
                    if(chair==null||!chair.IsFunctional||chair.Pilot!=null)continue;
                    manifest.Seats.Add(new GalaxyLineSeatBinding{Number=seat,SeatEntity=chair.EntityId,
                        Character=rec.Crew[manifest.Seats.Count]});
                }
                if(manifest.Seats.Count!=count)return "The Jackal needs a free working numbered seat for every squad member.";
            }
            if(manifest.Seats.Count!=count)return "The saved passenger count requires recovery.";
            foreach(var b in manifest.Seats)
            {
                var chair=BoundJackalSeat(carrier,b);var bot=LineMember(rec,b.Character);
                if(chair==null||!chair.IsFunctional||bot==null||
                    !LineSeated(chair,bot)&&(chair.Pilot!=null||bot.Parent!=null||
                    Vector3D.DistanceSquared(chair.GetPosition(),bot.GetPosition())>LineSeatReach*LineSeatReach))
                    return "A saved squad member or numbered seat is unavailable. Leave seats empty and keep the squad nearby.";
            }
            var builder=staging.GetObjectBuilder() as MyObjectBuilder_CubeGrid;
            if(builder==null||builder.CubeBlocks==null||builder.CubeBlocks.Count==0)
                return "The original staging grid could not be archived.";
            string stock=MyAPIGateway.Utilities.SerializeToXML(builder);
            var copy=MyAPIGateway.Utilities.SerializeFromXML<MyObjectBuilder_CubeGrid>(stock);
            if(copy==null||copy.EntityId!=staging.EntityId||copy.CubeBlocks==null||copy.CubeBlocks.Count!=builder.CubeBlocks.Count)
                return "The original staging grid did not pass archive verification.";
            if(!lineTransfers.Records.Contains(manifest)){lineTransfers.Records.Add(manifest);SaveLineTransfers();}
            try
            {
                foreach(var b in manifest.Seats)
                {
                    var chair=BoundJackalSeat(carrier,b);var bot=LineMember(rec,b.Character);
                    if(chair==null||!chair.IsFunctional||bot==null)throw new InvalidOperationException("Passenger or seat changed.");
                    if(LineSeated(chair,bot))continue;
                    if(chair.Pilot!=null||bot.Parent!=null)throw new InvalidOperationException("Seat ownership changed.");
                    chair.AttachPilot(bot);
                    if(!LineSeated(chair,bot))throw new InvalidOperationException("Native attachment was not confirmed.");
                }
                if(!MayRetireLineStaging(rec,staging,carrier))throw new InvalidOperationException("Staging grid no longer safe.");
            }
            catch(Exception e)
            {
                log("GALAXY TROOP TRANSFER "+route.Id+" boarding interrupted: "+e.Message);
                return UndoLineBoarding(rec,carrier,manifest)?"Boarding did not complete; the squad and staging grid were kept.":
                    "Boarding paused with passengers assigned; retry before moving the carrier.";
            }
            // Never use Pack: it despawns crew. The old exact grid becomes
            // an archive; the saved native characters now ride the Jackal.
            rec.Snapshot=stock;rec.Position=staging.GetPosition();rec.Closing=true;Save();
            manifest.Phase=LineBoarded;SaveLineTransfers();
            staging.Close();
            log("GALAXY TROOP TRANSFER "+route.Id+" boarded "+count+" existing passengers from operation "+op.Id);
            return null;
        }

        private static bool ManifestPassengersSeated(GalaxyPhysicalAssetRecord rec,IMyCubeGrid carrier,GalaxyLineTransfer manifest)
        {
            foreach(var b in manifest.Seats)
                if(!LineSeated(BoundJackalSeat(carrier,b),LineMember(rec,b.Character)))return false;
            return true;
        }

        internal bool LineTroopsStillAboard(GalaxyCampaignSave s,long operationId,long voyageId,IMyCubeGrid carrier)
        {
            GalaxyOperation op;GalaxyExpedition route;GalaxyPhysicalAssetRecord rec;
            if(!TryLineTransport(s,operationId,voyageId,carrier,out op,out route,out rec)||
                string.IsNullOrEmpty(rec.Snapshot)||Grid(rec)!=null||!rec.Closing&&rec.Grid!=0)return false;
            var manifest=LineManifest(s,operationId);
            if(manifest==null||manifest.Voyage!=voyageId||manifest.Carrier!=carrier.EntityId||
                manifest.Faction!=rec.Faction||manifest.Phase!=LineBoarded)return false;
            return ManifestPassengersSeated(rec,carrier,manifest);
        }

        internal string UnloadLineTroops(GalaxyCampaignSave s,long operationId,long voyageId,IMyCubeGrid carrier,
            GalaxyWorld destination,Vector3D confirmedLanding)
        {
            GalaxyOperation op;GalaxyExpedition route;GalaxyPhysicalAssetRecord rec;
            Vector3D landing;
            if(!TryLineTransport(s,operationId,voyageId,carrier,out op,out route,out rec)||destination==null||
                destination.Id!=route.Destination||!route.Cargo.Contains(operationId)||!GalaxyExpeditions.HoldsCargo(s,operationId)||
                !LineCommanderNear(rec.Faction,carrier)||
                !CargoLanded(s,route,carrier.EntityId,destination.Id,route.DestinationCell,out landing)||
                Vector3D.DistanceSquared(confirmedLanding,landing)>2.25)
                return "The exact Jackal must be stationary and fully landed at the confirmed destination.";
            var manifest=LineManifest(s,operationId);
            if(manifest==null||manifest.Voyage!=voyageId||manifest.Carrier!=carrier.EntityId||
                manifest.Faction!=rec.Faction||manifest.Destination!=destination.Id||manifest.OriginReturn||manifest.Phase<LineBoarded||
                Grid(rec)!=null||string.IsNullOrEmpty(rec.Snapshot))
                return "The original staging and passenger manifest needs recovery.";
            if(manifest.Phase==LineUnloaded)return null;
            foreach(var b in manifest.Seats)
            {
                if(b.Released)continue;
                var chair=BoundJackalSeat(carrier,b);var bot=LineMember(rec,b.Character);
                if(chair==null||bot==null||!LineSeated(chair,bot)&&
                    (manifest.Phase!=LineUnloading||bot.Parent!=null||
                        Vector3D.DistanceSquared(bot.GetPosition(),landing)>LineApproach*LineApproach))
                    return "A manifested passenger is no longer on the landed ship. No replacement was created.";
            }
            if(manifest.Phase==LineBoarded)
            {
                manifest.Phase=LineUnloading;manifest.Landing=landing;SaveLineTransfers();
            }
            foreach(var b in manifest.Seats)
            {
                if(b.Released)continue;
                var chair=BoundJackalSeat(carrier,b);var bot=LineMember(rec,b.Character);
                if(bot==null||chair==null)return "Unloading paused. Retry with the carrier still landed.";
                // A failed native exit can be retried; never touch a human or
                // another bot that took a seat after its owner got out.
                if(LineSeated(chair,bot))chair.RemovePilot();
                if(LineSeated(chair,bot)||bot.Parent!=null)return "A squad member could not clear their seat. Retry once the exit is clear.";
                b.Released=true;SaveLineTransfers();
            }
            manifest.Phase=LineUnloaded;SaveLineTransfers();
            log("GALAXY TROOP TRANSFER "+route.Id+" disembarked the original operation "+op.Id+" at "+landing);
            return null;
        }

        internal void ReleaseLineTransport(long operationId,long voyageId)
        {
            var s=runtime.State;
            if(s==null)return;
            var manifest=LineManifest(s,operationId);
            if(manifest==null||manifest.Voyage!=voyageId||manifest.OriginReturn||manifest.Phase!=LineUnloaded)return;
            var op=s.Operations.Find(x=>x.Id==operationId);
            var route=s.Expeditions.Find(x=>x.Id==voyageId);
            if(op==null||op.World!=manifest.Destination||route==null||GalaxyExpeditions.Open(route)||
                !route.Cargo.Contains(operationId))return; // do not unlock an uncommitted arrival
            GalaxyPhysicalAssetRecord rec;
            if(!byId.TryGetValue(operationId,out rec)||Grid(rec)!=null||string.IsNullOrEmpty(rec.Snapshot))return;
            rec.Grid=0;rec.Closing=false;rec.Position=manifest.Landing;Save();
            // The same operation may now re-materialize its retained craft in
            // this sector. Crew list and casualty ledger are deliberately intact.
            lineTransfers.Records.Remove(manifest);SaveLineTransfers();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.Definitions;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.Game.Components;
using VRage.Game.Models;
using VRage.ModAPI;
using VRageMath;

namespace Conquest
{
    public sealed class LiveGridArchive
    {
        public long Planet,DecisionSeed;
        public List<LiveGridRecord> Sites=new List<LiveGridRecord>();
    }

    public sealed class LiveGridRecord
    {
        public long Site,Grid,Bot,Owner;
        public bool Closing,Destroyed,GuardSpent;
        public int PlacementVersion;
        public string Prefab,Snapshot;
        public Vector3D Position;
    }

    // One bounded, opt-in streamer for non-original-HQ campaign records.
    // The strategic roster never owns or closes other grids.
    internal sealed class LiveSiteStreamer
    {
        private const string Key="MES_CONQUEST_SITE_GRIDS_V1";
        private const int MaxNearby=4,NativePlacement=1;
        private const double StartDistance=3200,StopDistance=4600;
        private readonly EarthPlanet planet;
        private readonly Action<string> log;
        private readonly List<IMyCubeGrid> linked=new List<IMyCubeGrid>();
        private readonly HashSet<IMyEntity> nearby=new HashSet<IMyEntity>();
        private readonly Dictionary<long,Installation> desired=new Dictionary<long,Installation>();
        private readonly Dictionary<long,int> retry=new Dictionary<long,int>();
        private readonly Dictionary<long,SurveyJob> surveys=new Dictionary<long,SurveyJob>();
        private readonly Queue<long> surveyOrder=new Queue<long>();
        private long prioritySurvey;
        private sealed class SurveyJob
        {
            public long Owner;
            public string Prefab,Failure;
            public int Candidate;
            public double HalfX,HalfZ;
        }
        private LiveGridArchive archive;
        private int tick;
        public LiveSiteStreamer(EarthPlanet planet,Action<string> log){this.planet=planet;this.log=log;}

        private void Ensure(CampaignState s)
        {
            if(archive!=null)return;
            string xml;LiveGridArchive loaded=null;
            if(MyAPIGateway.Utilities.GetVariable<string>(Key,out xml))
            {
                loaded=MyAPIGateway.Utilities.SerializeFromXML<LiveGridArchive>(xml);
                if(loaded==null||loaded.Planet!=s.Seed||loaded.DecisionSeed!=s.DecisionSeed||loaded.Sites==null)
                    throw new InvalidOperationException("The live site archive does not match this campaign. No grids were changed.");
                var sites=new HashSet<long>();var grids=new HashSet<long>();
                foreach(var r in loaded.Sites)
                    if(r==null||r.Site<=0||!sites.Add(r.Site)||r.Grid!=0&&!grids.Add(r.Grid))
                        throw new InvalidOperationException("Invalid live site archive.");
            }
            archive=loaded??new LiveGridArchive{Planet=s.Seed,DecisionSeed=s.DecisionSeed};
        }

        private string Token(long id){return archive.DecisionSeed.ToString(CultureInfo.InvariantCulture)+":"+id.ToString(CultureInfo.InvariantCulture);}
        private void Save(){MyAPIGateway.Utilities.SetVariable<string>(Key,MyAPIGateway.Utilities.SerializeToXML(archive));}
        public Vector3D PlannedPoint(Installation a){return planet.Surface(a.Direction);}

        // Snapshot geometry stays authoritative. New grids can only use a ground
        // anchor surveyed for the currently assigned prefab, never an old orbit point.
        internal static bool HasPlacement(LiveGridRecord record,string prefab)
        {
            return record!=null&&record.Position.LengthSquared()>0&&
                (record.Grid!=0||!string.IsNullOrEmpty(record.Snapshot)||
                    record.PlacementVersion==NativePlacement&&record.Prefab==prefab);
        }

        public SiteSurveyResult Waypoint(CampaignState s,Installation site,bool prioritize,out Vector3D point,out string reason)
        {
            Ensure(s);point=Vector3D.Zero;reason=null;
            var record=archive.Sites.Find(x=>x.Site==site.Id);
            if(record!=null)
            {
                if(record.Destroyed){reason="This site was destroyed.";return SiteSurveyResult.Unavailable;}
                if(HasPlacement(record,AssetCatalogue.PrefabAt(site.Kind,1)))
                {point=record.Position;return SiteSurveyResult.Ready;}
            }
            if(!site.Serviceable){reason="This site is not operational.";return SiteSurveyResult.Unavailable;}
            SurveyJob job;
            if(!surveys.TryGetValue(site.Id,out job)||job.Owner!=site.OwnerId)
            {
                job=new SurveyJob{Owner=site.OwnerId,Prefab=AssetCatalogue.PrefabAt(site.Kind,1)};
                var def=MyDefinitionManager.Static.GetPrefabDefinition(job.Prefab);
                if(def==null||def.CubeGrids==null||def.CubeGrids.Length!=1||
                    !Footprint(def.CubeGrids[0],out job.HalfX,out job.HalfZ))
                    job.Failure="No compatible prefab for this site.";
                surveys[site.Id]=job;
                surveyOrder.Enqueue(site.Id);
            }
            reason=job.Failure;
            if(reason!=null)return SiteSurveyResult.Unavailable;
            if(prioritize)prioritySurvey=site.Id;
            return SiteSurveyResult.Pending;
        }

        public void SurveyStep(CampaignState state)
        {
            Ensure(state);
            for(int budget=0;budget<3;budget++)
            {
                long id=prioritySurvey;
                if(id==0)
                {
                    if(surveyOrder.Count==0)return;
                    id=surveyOrder.Peek();
                }
                SurveyJob job;
                if(!surveys.TryGetValue(id,out job)||job.Failure!=null)
                {FinishSurvey(id);continue;}
                Installation site=null;int owner=-1;
                foreach(var c in state.Colonies)
                {
                    if(c.Defeated)continue;
                    site=c.Assets.Find(a=>a.Id==id&&a.Serviceable);
                    if(site==null)continue;
                    owner=c.Slot;break;
                }
                if(site==null||site.OwnerId!=job.Owner){surveys.Remove(id);FinishSurvey(id);continue;}
                if(job.Candidate>=SurfaceSiteSurvey.Count)
                {
                    job.Failure="No clear, gently sloped ground within the site survey. No cliff waypoint was issued.";
                    log("LIVE SITE "+id+" no buildable ground near "+job.Prefab);
                    FinishSurvey(id);continue;
                }
                var direction=SurfaceSiteSurvey.Direction(site.Direction,job.Candidate++,planet.Radius);
                double offset=ForecastFrontier.Distance(site.Direction,direction,planet.Radius);
                if(site.Kind==InstallationKind.Mine&&offset>5810){job.Candidate=SurfaceSiteSurvey.Count;continue;}
                int candidateOwner=TerritorialControl.Owner(state,direction);
                int plannedOwner=TerritorialControl.Owner(state,site.Direction);
                if(!SurfaceSiteSurvey.Allowed(owner,plannedOwner,candidateOwner))continue;
                Vector3D estimate;
                if(!SurfaceSiteSurvey.Fit(direction,planet.Radius,planet.Surface,job.HalfX,job.HalfZ,out estimate))continue;
                var surface=planet.ProjectSurface(estimate);
                var frame=SurfaceSiteSurvey.Placement(surface,planet.Entity.PositionComp.GetPosition(),job.Prefab);
                if(!SurfaceSiteSurvey.ClearFootprint(surface,frame.Up,frame.Forward,job.HalfX,job.HalfZ,VoxelSurface))continue;
                var origin=frame.Translation;
                double clearance=Math.Max(120,Math.Sqrt(job.HalfX*job.HalfX+job.HalfZ*job.HalfZ)+25);
                if(Blocked(origin,clearance,0,0,false))continue;
                bool tooNear=false;
                foreach(var r in archive.Sites)if(r.Site!=id&&!r.Destroyed&&r.Position.LengthSquared()>0&&
                    Vector3D.DistanceSquared(r.Position,origin)<225*225){tooNear=true;break;}
                if(tooNear)continue;
                var record=archive.Sites.Find(x=>x.Site==id);
                if(record==null){record=new LiveGridRecord{Site=id};archive.Sites.Add(record);}
                record.Owner=site.OwnerId;record.Prefab=job.Prefab;record.Position=origin;record.PlacementVersion=NativePlacement;
                Save();surveys.Remove(id);FinishSurvey(id);
                log("LIVE SITE "+id+" surveyed "+job.Prefab+" at offset "+
                    ForecastFrontier.Distance(site.Direction,direction,planet.Radius).ToString("F0",CultureInfo.InvariantCulture)+" m");
            }
        }

        private void FinishSurvey(long id)
        {
            if(prioritySurvey==id)prioritySurvey=0;
            if(surveyOrder.Count>0&&surveyOrder.Peek()==id)surveyOrder.Dequeue();
        }

        private bool Marked(IMyEntity e,long site)
        {
            string tag="[CQ:"+Token(site)+"]";
            var grid=e as IMyCubeGrid;if(grid!=null)return (grid.DisplayName??"").EndsWith(tag,StringComparison.Ordinal);
            var bot=e as IMyCharacter;return bot!=null&&(bot.DisplayName??"").EndsWith(tag,StringComparison.Ordinal);
        }

        public void Update(CampaignState s,Vector3D view,Vector3D controlled,Vector3D body)
        {
            Ensure(s);tick++;desired.Clear();
            foreach(var c in s.Colonies)if(!c.Defeated)foreach(var a in c.Assets)
                if(a.Operational&&!IsOriginalHeadquarters(s,a.Id))desired.Add(a.Id,a);
            int active=0;
            foreach(var r in archive.Sites)
            {
                if(r.Grid==0)continue;
                IMyEntity e;MyAPIGateway.Entities.TryGetEntityById(r.Grid,out e);
                var grid=e as IMyCubeGrid;
                if(grid==null||grid.Closed)
                {
                    if(tick<10)continue; // Allow world entities to register after load.
                    RemoveGuard(r);
                    if(!r.Closing)r.Destroyed=true;
                    r.Closing=false;r.Grid=0;Save();continue;
                }
                if(Vector3D.DistanceSquared(view,grid.GetPosition())<=StopDistance*StopDistance)active++;
                if(grid.MarkedForClose||!Marked(grid,r.Site))continue;
                Installation site;bool eligible=desired.TryGetValue(r.Site,out site);
                if(r.Closing)
                {
                    // A save between snapshot and close can contain both. Keep
                    // the world grid as truth, rather than restoring a duplicate.
                    r.Closing=false;r.Snapshot=null;Save();
                }
                if(eligible&&site.OwnerId!=r.Owner&&Owned(grid,r.Owner)&&!Occupied(grid,r,controlled,body))
                {
                    var faction=MyAPIGateway.Session.Factions.TryGetFactionById(site.OwnerId);
                    if(faction!=null&&faction.IsEveryoneNpc()&&faction.FounderId!=0)
                    {
                        RemoveGuard(r);
                        grid.ChangeGridOwnership(faction.FounderId,MyOwnershipShareModeEnum.Faction);
                        r.Owner=site.OwnerId;r.GuardSpent=false;Save();
                    }
                }
                if(Vector3D.DistanceSquared(view,grid.GetPosition())<=StopDistance*StopDistance)
                {
                    if(eligible&&site.OwnerId==r.Owner&&Vector3D.DistanceSquared(body,grid.GetPosition())<450*450)
                        SpawnGuard(r,grid,site);
                    continue;
                }
                if(!Owned(grid,r.Owner)||Occupied(grid,r,controlled,body))continue;
                var snapshot=grid.GetObjectBuilder() as MyObjectBuilder_CubeGrid;
                if(snapshot==null||!snapshot.IsStatic||snapshot.CubeBlocks==null||snapshot.CubeBlocks.Count==0)continue;
                string xml=MyAPIGateway.Utilities.SerializeToXML(snapshot);
                var verify=MyAPIGateway.Utilities.SerializeFromXML<MyObjectBuilder_CubeGrid>(xml);
                if(verify==null||verify.EntityId!=grid.EntityId||!verify.IsStatic||verify.CubeBlocks.Count!=snapshot.CubeBlocks.Count)continue;
                RemoveGuard(r);
                r.Position=grid.GetPosition();r.Snapshot=xml;r.Closing=true;Save();
                grid.Close();log("LIVE SITE "+r.Site+" streamed out");return;
            }
            if(active>=MaxNearby||tick<4)return;
            Installation next=null,automaticSurvey=null;LiveGridRecord prior=null;
            double best=StartDistance*StartDistance,bestSurvey=StartDistance*StartDistance;
            var radial=view-planet.Centre;
            if(radial.LengthSquared()<1)return;
            var playerDirection=Vector3D.Normalize(radial);
            double cosCutoff=Math.Cos((StartDistance+600)/planet.MinimumRadius);
            foreach(var pair in desired)
            {
                var a=pair.Value;if(a.Integrity<=0)continue;
                int after;if(retry.TryGetValue(a.Id,out after)&&after>tick)continue;
                var r=archive.Sites.Find(x=>x.Site==a.Id);
                if(r!=null&&(r.Grid!=0||r.Destroyed))continue;
                bool surveyed=HasPlacement(r,AssetCatalogue.PrefabAt(a.Kind,1));
                if(!surveyed&&Vector3D.Dot(playerDirection,a.Direction)<cosCutoff)continue;
                Vector3D point=surveyed?r.Position:PlannedPoint(a);
                double distance=Vector3D.DistanceSquared(view,point);
                if(!surveyed)
                {
                    if(!surveys.ContainsKey(a.Id)&&distance<bestSurvey){bestSurvey=distance;automaticSurvey=a;}
                    continue;
                }
                if(distance<best){best=distance;next=a;prior=r;}
            }
            if(next!=null){retry[next.Id]=tick+8;Spawn(next,prior,view);}
            else if(automaticSurvey!=null)
            {Vector3D point;string reason;Waypoint(s,automaticSurvey,false,out point,out reason);}
        }

        public static bool IsOriginalHeadquarters(CampaignState s,long id)
        {return id>0&&id<=s.Colonies.Count;} // Initial HQs are allocated first, in roster order.

        private void Spawn(Installation site,LiveGridRecord record,Vector3D view)
        {
            string assigned=AssetCatalogue.PrefabAt(site.Kind,1);
            var faction=MyAPIGateway.Session.Factions.TryGetFactionById(site.OwnerId);
            if(faction==null||!faction.IsEveryoneNpc()||faction.FounderId==0)return;
            MyObjectBuilder_CubeGrid builder;Vector3D point;
            bool migrated=false;
            bool restore=record!=null&&!string.IsNullOrEmpty(record.Snapshot);
            string prefab=restore&&!string.IsNullOrEmpty(record.Prefab)?record.Prefab:assigned;
            if(restore)
            {
                builder=MyAPIGateway.Utilities.SerializeFromXML<MyObjectBuilder_CubeGrid>(record.Snapshot);
                if(builder==null||!builder.IsStatic||!builder.PositionAndOrientation.HasValue||builder.CubeBlocks==null||
                    builder.CubeBlocks.Count==0||Vector3D.DistanceSquared(builder.PositionAndOrientation.Value.Position,record.Position)>100)
                    throw new InvalidOperationException("Invalid site snapshot "+site.Id);
                point=record.Position;
                if(record.PlacementVersion!=NativePlacement&&prefab==assigned)
                {
                    var pose=builder.PositionAndOrientation.Value;

                    var surface=planet.ProjectSurface(point);
                    var frame=SurfaceSiteSurvey.Placement(surface,planet.Entity.PositionComp.GetPosition(),prefab);
                    var up=(Vector3D)(Vector3)pose.Up;
                    var forward=(Vector3D)(Vector3)pose.Forward;
                    var displacement=frame.Translation-point;
                    double height=Vector3D.Dot(displacement,frame.Up);
                    double x,z;
                    var horizontal=displacement-frame.Up*height;
                    if(Vector3D.Dot(frame.Up,up)>.999&&Math.Abs(height)<=22&&horizontal.LengthSquared()<1&&
                        Footprint(builder,out x,out z)&&
                        SurfaceSiteSurvey.ClearFootprint(surface,up,forward,x,z,VoxelSurface))
                    {
                        point+=frame.Up*height;
                        builder.PositionAndOrientation=new VRage.MyPositionAndOrientation(point,pose.Forward,pose.Up);
                        migrated=true;
                    }
                    else log("LIVE SITE "+site.Id+" preserving saved pose: native pivot migration did not clear survey");
                }
            }
            else
            {
                var def=MyDefinitionManager.Static.GetPrefabDefinition(prefab);
                if(def==null||def.CubeGrids==null||def.CubeGrids.Length!=1)
                {log("LIVE SITE "+site.Id+" no single-grid prefab "+prefab);return;}
                var source=def.CubeGrids[0];
                if(!HasPlacement(record,prefab))return;
                point=record.Position;
                var up=Vector3D.Normalize(point-planet.Entity.PositionComp.GetPosition());
                var forward=SurfaceSiteSurvey.Forward(up);
                builder=MyAPIGateway.Utilities.SerializeFromXML<MyObjectBuilder_CubeGrid>(MyAPIGateway.Utilities.SerializeToXML(source));
                if(builder==null||builder.CubeBlocks==null||builder.CubeBlocks.Count==0)return;
                builder.PositionAndOrientation=new VRage.MyPositionAndOrientation(point,(Vector3)forward,(Vector3)up);
                builder.IsStatic=true;
                builder.DisplayName="CQ "+site.Definition.Name+" #"+site.Id+" ["+faction.Tag+"] [CQ:"+Token(site.Id)+"]";
            }
            if(Vector3D.DistanceSquared(view,point)>StartDistance*StartDistance||Blocked(point,150,0,0))return;
            if(!restore||record.Owner!=site.OwnerId)
                foreach(var block in builder.CubeBlocks)
                {block.Owner=faction.FounderId;block.BuiltBy=faction.FounderId;block.ShareMode=MyOwnershipShareModeEnum.Faction;}
            MyAPIGateway.Entities.RemapObjectBuilder(builder);
            if(record==null)
            {record=new LiveGridRecord{Site=site.Id};archive.Sites.Add(record);}
            record.Prefab=prefab;record.Position=point;record.Owner=site.OwnerId;
            var grid=MyAPIGateway.Entities.CreateFromObjectBuilderAndAdd(builder) as IMyCubeGrid;
            if(grid==null)throw new InvalidOperationException("Native creation failed for site "+site.Id);
            grid.Save=true;record.Grid=grid.EntityId;record.Snapshot=null;record.Closing=false;
            record.Position=grid.GetPosition();
            if(!restore||migrated)record.PlacementVersion=NativePlacement;
            Save();
            log("LIVE SITE "+site.Id+" "+(restore?"restored":"spawned")+" "+prefab+" grid="+grid.EntityId+" origin="+record.Position);
        }

        private Vector3D? VoxelSurface(Vector3D sample,Vector3D up)
        {
            // MyVoxelBase performs this query against storage geometry, not local
            // character physics; it works before a player arrives at the site.
            var ray=new LineD(sample+up*22,sample-up*22);
            MyIntersectionResultLineTriangleEx? hit;
            var voxel=(IMyEntity)planet.Entity;
            return voxel.GetIntersectionWithLine(ref ray,out hit,IntersectionFlags.DIRECT_TRIANGLES)&&hit.HasValue
                ?(Vector3D?)hit.Value.IntersectionPointInWorldSpace:null;
        }

        internal static bool Footprint(MyObjectBuilder_CubeGrid source,out double halfX,out double halfZ)
        {
            halfX=halfZ=0;
            if(source==null||source.GridSizeEnum!=MyCubeSize.Large||source.CubeBlocks==null||source.CubeBlocks.Count==0)return false;
            int x=1,z=1;
            foreach(var block in source.CubeBlocks)
            {x=Math.Max(x,Math.Abs(block.Min.X));z=Math.Max(z,Math.Abs(block.Min.Z));}
            halfX=(x+2)*2.5;halfZ=(z+2)*2.5;
            return true;
        }

        private bool Owned(IMyCubeGrid grid,long factionId)
        {
            if(!grid.IsStatic||grid.BigOwners.Count==0)return false;
            foreach(long id in grid.BigOwners)
            {var faction=MyAPIGateway.Session.Factions.TryGetPlayerFaction(id);if(faction==null||faction.FactionId!=factionId)return false;}
            foreach(long id in grid.SmallOwners)if(id!=0)
            {var faction=MyAPIGateway.Session.Factions.TryGetPlayerFaction(id);if(faction==null||faction.FactionId!=factionId)return false;}
            return true;
        }

        private bool Blocked(Vector3D point,double radius,long grid,long bot,bool includeCharacters=true)
        {
            var volume=new BoundingSphereD(point,radius);nearby.Clear();
            MyAPIGateway.Entities.GetEntities(nearby,e=>e.EntityId!=grid&&e.EntityId!=bot&&!e.MarkedForClose&&
                (e is IMyCubeGrid||includeCharacters&&e is IMyCharacter)&&e.WorldAABB.Intersects(volume));
            return nearby.Count>0;
        }

        private bool Occupied(IMyCubeGrid grid,LiveGridRecord r,Vector3D controlled,Vector3D body)
        {
            var point=grid.GetPosition();
            if(Vector3D.DistanceSquared(controlled,point)<180*180||Vector3D.DistanceSquared(body,point)<180*180||
                MyAPIGateway.GridGroups==null)return true;
            linked.Clear();MyAPIGateway.GridGroups.GetGroup(grid,GridLinkTypeEnum.Physical,linked);if(linked.Count>1)return true;
            linked.Clear();MyAPIGateway.GridGroups.GetGroup(grid,GridLinkTypeEnum.NoContactDamage,linked);if(linked.Count>1)return true;
            return Blocked(grid.GetPosition(),180,grid.EntityId,r.Bot);
        }

        private void SpawnGuard(LiveGridRecord r,IMyCubeGrid grid,Installation site)
        {
            if(r.GuardSpent||r.Bot!=0)return;
            if(site.Kind!=InstallationKind.MilitaryBase&&site.Kind!=InstallationKind.Barracks&&site.Kind!=InstallationKind.FrontierFort&&site.Kind!=InstallationKind.Mine)return;
            int after;long guardKey=-r.Site;
            if(retry.TryGetValue(guardKey,out after)&&after>tick)return;
            retry[guardKey]=tick+30;
            var faction=MyAPIGateway.Session.Factions.TryGetFactionById(r.Owner);
            if(faction==null)return;
            IMyNPCSpawnerSessionComponent service;
            if(!MyAPIGateway.Session.TryGetComponentByInterfaceType<IMyNPCSpawnerSessionComponent>(out service)||service==null)return;
            var up=site.Direction;var forward=Vector3D.Normalize(Vector3D.Cross(Math.Abs(up.Y)<.92?Vector3D.Up:Vector3D.Right,up));
            var origin=grid.GetPosition();
            double horizontal=Math.Max(12,grid.WorldAABB.HalfExtents.Length()+4);
            var d=Vector3D.Normalize(origin-planet.Centre+forward*horizontal);
            var point=planet.Surface(d)+d*2;
            if(Blocked(point,3,grid.EntityId,0))return;
            long id=service.SpawnBot(MyDefinitionId.Parse("MyObjectBuilder_HumanoidBot/CombatAstronaut"),point,forward,d,
                "CQ site guard "+r.Site+" [CQ:"+Token(r.Site)+"]",faction.Tag,null,null,null,grid.EntityId);
            if(id==0)return;
            r.GuardSpent=true;r.Bot=id;
            Save();
        }

        private void RemoveGuard(LiveGridRecord r)
        {
            if(r.Bot==0)return;
            IMyEntity entity;
            if(MyAPIGateway.Entities.TryGetEntityById(r.Bot,out entity))
            {
                var bot=entity as IMyCharacter;
                if(bot!=null&&bot.IsBot&&!bot.IsPlayer&&Marked(bot,r.Site))
                {if(!bot.IsDead&&!bot.MarkedForClose){bot.Close();r.GuardSpent=false;}}
            }
            r.Bot=0;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.Common.ObjectBuilders;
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
    public sealed class GalaxyGridArchive
    {
        public long Seed;
        public List<GalaxyGridRecord> Entries=new List<GalaxyGridRecord>();
    }

    public sealed class GalaxyGridRecord
    {
        public long World,Grid,Owner;
        public int Cell,SurveyAttempt;
        public bool Closing,Destroyed,Protected,Surveyed;
        public string Snapshot;
        public Vector3D Position;
        public Vector3I Objective;
        public bool CoreInstalled;
    }

    // Uses the same native prefab pivot, footprint and snapshot pattern as LiveSiteStreamer.
    // Tagged grids belonging to this campaign are the only entities this adapter can close.
    internal sealed class GalaxySiteStreamer
    {
        private const string Key="MES_CONQUEST_GALAXY_GRIDS_V1";
        private const double Start=3500,Stop=5000;
        private readonly GalaxyCampaignRuntime runtime;
        private readonly Action<string> log;
        private readonly HashSet<IMyEntity> nearby=new HashSet<IMyEntity>();
        private readonly List<IMyCubeGrid> linked=new List<IMyCubeGrid>();
        private readonly List<IMySlimBlock> supports=new List<IMySlimBlock>();
        private GalaxyGridArchive archive;
        private int ticks;
        private Vector3D body;
        private readonly Dictionary<string,int> retry=new Dictionary<string,int>();
        internal GalaxySiteStreamer(GalaxyCampaignRuntime runtime,Action<string> log){this.runtime=runtime;this.log=log;}

        private void Ensure(GalaxyCampaignSave s)
        {
            if(archive!=null)return;
            string xml;
            if(MyAPIGateway.Utilities.GetVariable<string>(Key,out xml))
            {
                var old=MyAPIGateway.Utilities.SerializeFromXML<GalaxyGridArchive>(xml);
                if(old==null||old.Seed!=s.Seed||old.Entries==null)throw new InvalidOperationException("Site archive belongs to another campaign.");
                var tags=new HashSet<string>();
                foreach(var e in old.Entries)if(e==null||!tags.Add(Token(e.World,e.Cell)))throw new InvalidOperationException("Duplicate site archive entry.");
                archive=old;
            }
            else archive=new GalaxyGridArchive{Seed=s.Seed};
        }

        private string Token(long world,int cell)
        {return "[CGQ:"+world.ToString(CultureInfo.InvariantCulture)+":"+cell.ToString(CultureInfo.InvariantCulture)+"]";}

        private GalaxyGridRecord Record(long world,int cell)
        {return archive==null?null:archive.Entries.Find(r=>r.World==world&&r.Cell==cell);}

        private void Save(){MyAPIGateway.Utilities.SetVariable<string>(Key,MyAPIGateway.Utilities.SerializeToXML(archive));}

        internal Vector3D Position(GalaxyHeadquarters h)
        {var r=Record(h.World,h.Cell);return r==null||!r.Surveyed?h.Position:r.Position;}

        private IMyCubeGrid Grid(GalaxyGridRecord r)
        {
            if(r==null||r.Grid==0)return null;
            IMyEntity e;MyAPIGateway.Entities.TryGetEntityById(r.Grid,out e);
            var grid=e as IMyCubeGrid;
            return grid!=null&&!grid.Closed&&!grid.MarkedForClose&&
                (grid.DisplayName??"").EndsWith(Token(r.World,r.Cell),StringComparison.Ordinal)?grid:null;
        }

        internal bool Destroyed(long world,int cell)
        {var r=Record(world,cell);return r!=null&&r.Destroyed;}

        internal bool Near(long world,int cell)
        {
            var g=Grid(Record(world,cell));
            return g!=null&&Vector3D.DistanceSquared(g.GetPosition(),body)<500*500;
        }

        internal bool Holds(GalaxyHeadquarters h,long faction)
        {
            var r=Record(h.World,h.Cell);var grid=Grid(r);
            if(grid==null||!grid.IsStatic||!r.CoreInstalled||!Independent(grid))return false;
            var core=grid.GetCubeBlock(r.Objective);
            var block=core==null?null:core.FatBlock as IMyTerminalBlock;
            return CoreReplacementCatalogue.IsCore(core)&&block!=null&&core.IsFullIntegrity&&block.IsFunctional&&
                GalaxyCoreObserver.Owner(block)==faction&&Vector3D.DistanceSquared(block.GetPosition(),body)<80*80;
        }

        private bool Independent(IMyCubeGrid g)
        {
            if(MyAPIGateway.GridGroups==null)return false;
            linked.Clear();MyAPIGateway.GridGroups.GetGroup(g,GridLinkTypeEnum.Physical,linked);return linked.Count<=1;
        }

        private bool WhollyOwned(IMyCubeGrid g,long faction)
        {
            if(g.BigOwners.Count==0)return false;
            foreach(long id in g.BigOwners)if(!FactionMember(id,faction))return false;
            foreach(long id in g.SmallOwners)if(id!=0&&!FactionMember(id,faction))return false;
            return true;
        }

        private static bool FactionMember(long identity,long faction)
        {
            var member=MyAPIGateway.Session.Factions.TryGetPlayerFaction(identity);
            return member!=null&&member.FactionId==faction;
        }

        internal void Tick(GalaxyCampaignSave s,Vector3D view,Vector3D actual)
        {
            body=actual;Ensure(s);ticks++;
            int active=0;
            foreach(var r in archive.Entries)
            {
                var grid=Grid(r);
                if(r.Grid!=0&&grid==null)
                {
                    if(ticks<8)continue;
                    if(!r.Closing){r.Destroyed=true;runtime.LosePhysicalHeadquarters(r.World,r.Cell,r.Owner);}
                    r.Closing=false;r.Grid=0;Save();continue;
                }
                if(grid==null)continue;
                if(r.Closing){r.Closing=false;r.Snapshot=null;Save();}
                var h=GalaxyFronts.Site(s,r.World,r.Cell);
                bool ownershipChanged=h!=null&&r.Owner!=s.Factions[h.Owner].NativeId;
                if(ownershipChanged)
                {
                    var faction=s.Factions[h.Owner];
                    var native=MyAPIGateway.Session.Factions.TryGetFactionById(faction.NativeId);
                    bool playerClaim=faction.Player&&Holds(h,faction.NativeId);
                    if(native!=null&&native.FounderId!=0&&Independent(grid)&&
                        (playerClaim||!faction.Player&&WhollyOwned(grid,r.Owner)&&Vector3D.DistanceSquared(actual,grid.GetPosition())>500*500))
                    {
                        grid.ChangeGridOwnership(native.FounderId,MyOwnershipShareModeEnum.Faction);
                        r.Owner=faction.NativeId;r.Protected=faction.Player;Save();
                    }
                }
                if(r.Protected||Vector3D.DistanceSquared(view,grid.GetPosition())<=Stop*Stop){if(!r.Protected)active++;continue;}
                if(ownershipChanged||!grid.IsStatic||!WhollyOwned(grid,r.Owner)||!Independent(grid)||
                    Vector3D.DistanceSquared(actual,grid.GetPosition())<Stop*Stop||
                    Blocked(grid.GetPosition(),180,grid.EntityId))continue;
                var snapshot=grid.GetObjectBuilder() as MyObjectBuilder_CubeGrid;
                if(snapshot==null||!snapshot.IsStatic||snapshot.CubeBlocks==null||snapshot.CubeBlocks.Count==0)continue;
                var data=MyAPIGateway.Utilities.SerializeToXML(snapshot);
                var verify=MyAPIGateway.Utilities.SerializeFromXML<MyObjectBuilder_CubeGrid>(data);
                if(verify==null||verify.EntityId!=grid.EntityId||verify.CubeBlocks.Count!=snapshot.CubeBlocks.Count)continue;
                r.Position=grid.GetPosition();r.Snapshot=data;r.Closing=true;Save();grid.Close();return;
            }
            if(active>=3||ticks<5)return;
            GalaxyHeadquarters best=null;double dist=Start*Start;
            foreach(var h in s.Sites)
            {
                var r=Record(h.World,h.Cell);
                if(!h.SpawnAuthorized||s.Factions[h.Owner].Player||r!=null&&(r.Grid!=0||r.Destroyed||r.Protected))continue;
                int after;var id=Token(h.World,h.Cell);
                if(retry.TryGetValue(id,out after)&&ticks<after)continue;
                double d=Vector3D.DistanceSquared(view,Position(h));
                if(d<dist){dist=d;best=h;}
            }
            if(best==null)return;
            retry[Token(best.World,best.Cell)]=ticks+10;
            Spawn(s,best,view);
        }

        private bool Blocked(Vector3D point,double radius,long skip)
        {
            var area=new BoundingSphereD(point,radius);nearby.Clear();
            MyAPIGateway.Entities.GetEntities(nearby,e=>e.EntityId!=skip&&!e.MarkedForClose&&
                (e is IMyCubeGrid||e is IMyCharacter)&&e.WorldAABB.Intersects(area));
            return nearby.Count>0;
        }

        private void Spawn(GalaxyCampaignSave s,GalaxyHeadquarters h,Vector3D view)
        {
            var world=GalaxyCampaignRules.Find(s,h.World);var planet=runtime.Surface(h.World);
            var f=MyAPIGateway.Session.Factions.TryGetFactionById(s.Factions[h.Owner].NativeId);
            if(planet==null||f==null||f.FounderId==0||!f.IsEveryoneNpc())return;
            var r=Record(h.World,h.Cell);
            string prefab=AssetCatalogue.PrefabAt(InstallationKind.Headquarters,1);
            bool restore=r!=null&&!string.IsNullOrEmpty(r.Snapshot);
            MyObjectBuilder_CubeGrid builder;Vector3D point;
            if(restore)
            {
                builder=MyAPIGateway.Utilities.SerializeFromXML<MyObjectBuilder_CubeGrid>(r.Snapshot);
                if(builder==null||!builder.IsStatic||!builder.PositionAndOrientation.HasValue||builder.CubeBlocks==null||
                    builder.CubeBlocks.Count==0||Vector3D.DistanceSquared(builder.PositionAndOrientation.Value.Position,r.Position)>100)return;
                point=r.Position;
            }
            else
            {
                var def=MyDefinitionManager.Static.GetPrefabDefinition(prefab);
                double halfX,halfZ;
                if(def==null||def.CubeGrids==null||def.CubeGrids.Length!=1||
                    !LiveSiteStreamer.Footprint(def.CubeGrids[0],out halfX,out halfZ))return;
                var source=def.CubeGrids[0];
                if(r==null){r=new GalaxyGridRecord{World=h.World,Cell=h.Cell};archive.Entries.Add(r);}
                var root=Vector3D.Normalize(h.Position-world.Centre);
                MatrixD pose=MatrixD.Identity;bool found=false;
                for(int attempt=0;attempt<6;attempt++)
                {
                    int trial=r.SurveyAttempt++%Math.Min(120,SurfaceSiteSurvey.Count);
                    var u=trial==0?root:SurfaceSiteSurvey.Direction(root,trial-1,world.Radius);
                    if(TerritorialControl.Region(u)!=h.Cell)continue;
                    Vector3D ground;
                    if(!SurfaceSiteSurvey.Fit(u,world.Radius,planet.Surface,halfX,halfZ,out ground))continue;
                    ground=planet.ProjectSurface(ground);
                    pose=SurfaceSiteSurvey.Placement(ground,world.Centre,prefab);
                    if(!SurfaceSiteSurvey.ClearFootprint(ground,pose.Up,pose.Forward,halfX,halfZ,(a,b)=>Voxel(planet,a,b)))continue;
                    found=true;break;
                }
                if(!found)return;
                point=pose.Translation;
                builder=MyAPIGateway.Utilities.SerializeFromXML<MyObjectBuilder_CubeGrid>(MyAPIGateway.Utilities.SerializeToXML(source));
                if(builder==null||builder.CubeBlocks==null||builder.CubeBlocks.Count==0)return;
                builder.PositionAndOrientation=new VRage.MyPositionAndOrientation(point,(Vector3)pose.Forward,(Vector3)pose.Up);
                builder.IsStatic=true;
                builder.DisplayName="Conquest "+f.Tag+" HQ "+Token(h.World,h.Cell);
            }
            if(Vector3D.DistanceSquared(point,view)>Start*Start||Blocked(point,100,0)||
                !restore&&GalaxyMarketCatalog.Overlaps(s,point,1000))return;
            if(!restore||r.Owner!=f.FactionId)
                foreach(var block in builder.CubeBlocks){block.Owner=f.FounderId;block.BuiltBy=f.FounderId;block.ShareMode=MyOwnershipShareModeEnum.Faction;}
            MyAPIGateway.Entities.RemapObjectBuilder(builder);
            var grid=MyAPIGateway.Entities.CreateFromObjectBuilderAndAdd(builder) as IMyCubeGrid;
            if(grid==null)return;
            grid.Save=true;
            if(r==null){r=new GalaxyGridRecord{World=h.World,Cell=h.Cell};archive.Entries.Add(r);}
            r.Grid=grid.EntityId;r.Owner=f.FactionId;r.Position=grid.GetPosition();r.Surveyed=true;r.Snapshot=null;r.Closing=false;
            Save();
            if(!r.CoreInstalled)InstallCore(grid,r,f.FounderId);
            log("GALAXY SITE "+h.World+"/"+h.Cell+" "+(restore?"restored":"spawned")+" core="+r.CoreInstalled);
        }

        private static Vector3D? Voxel(EarthPlanet planet,Vector3D sample,Vector3D up)
        {
            var ray=new LineD(sample+up*22,sample-up*22);
            VRage.Game.Models.MyIntersectionResultLineTriangleEx? hit;
            var voxel=(IMyEntity)planet.Entity;
            return voxel.GetIntersectionWithLine(ref ray,out hit,IntersectionFlags.DIRECT_TRIANGLES)&&hit.HasValue?
                (Vector3D?)hit.Value.IntersectionPointInWorldSpace:null;
        }

        private void InstallCore(IMyCubeGrid grid,GalaxyGridRecord r,long owner)
        {
            supports.Clear();grid.GetBlocks(supports,b=>b.FatBlock==null);
            Vector3I best=Vector3I.Zero;bool found=false;int bestScore=int.MinValue;
            var midpoint=(grid.Min+grid.Max)/2;
            foreach(var b in supports)
            {
                var p=b.Position+new Vector3I(0,1,0);
                if(grid.GetCubeBlock(p)!=null||!grid.CanAddCube(p))continue;
                int score=-(Math.Abs(p.X-midpoint.X)+Math.Abs(p.Y-midpoint.Y)*2+Math.Abs(p.Z-midpoint.Z));
                if(score>bestScore){found=true;best=p;bestScore=score;}
            }
            if(!found)return;
            var core=new MyObjectBuilder_RemoteControl{SubtypeName=CoreReplacementCatalogue.Remote,Min=best,
                Owner=owner,BuiltBy=owner,ShareMode=MyOwnershipShareModeEnum.Faction,BuildPercent=1,IntegrityPercent=1};
            MyCubeBlockDefinition def;
            if(!MyDefinitionManager.Static.TryGetCubeBlockDefinition(new MyDefinitionId(core.TypeId,core.SubtypeName),out def)||
                def==null||def.Size!=Vector3I.One)return;
            var added=grid.AddBlock(core,false);
            if(!CoreReplacementCatalogue.IsCore(added))return;
            var remote=added.FatBlock as IMyRemoteControl;if(remote!=null)remote.CustomName="Conquest HQ Capture Core";
            r.CoreInstalled=true;r.Objective=best;Save();
        }
    }
}

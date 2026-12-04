using System;
using Sandbox.ModAPI.Ingame;
using VRage.Game.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed partial class GalaxyPhysicalAssets
    {
        private static bool PlayerOrbitalOrder(GalaxyCampaignSave s,GalaxyOperation op)
        {return s.GroundRules&&GalaxyOrbitalGuard.OrbitalCraft(op)&&op.PlayerCommissioned&&s.Factions[op.Owner].Player;}

        private bool TryOrbitalEscortApron(GalaxyWorld w,EarthPlanet planet,GalaxyOperation op,out MatrixD pose)
        {
            pose=MatrixD.Identity;
            var root=op.MobileHome.LengthSquared()>.5?op.MobileHome:TerritorialControl.Centre(op.Home);
            var east=SurfaceSiteSurvey.Forward(root);var north=Vector3D.Cross(root,east);
            bool tender=GalaxyOrbitalGuard.Tender(op);
            double footX=tender?4:3.5,footZ=tender?4.5:3;
            int inspected=0;
            for(int i=0;i<24&&inspected<3;i++)
            {
                int n=(i+(int)(op.Id%12)+ticks/12*12)%96;
                double angle=n*Math.PI/6+(n/12%2)*Math.PI/12;
                var up=Vector3D.Normalize(root+(east*Math.Cos(angle)+north*Math.Sin(angle))*(65+34*(n/12))/w.Radius);
                if(TerritorialControl.Region(up)!=op.Home)continue;
                Vector3D ground;
                if(!SurfaceSiteSurvey.Fit(up,w.Radius,planet.Surface,tender?7.25:6.25,tender?10.25:7.25,out ground))continue;
                ground=planet.ProjectSurface(ground);
                if(Blocked(ground+up*2,15))continue;
                inspected++;
                pose=MatrixD.CreateWorld(ground,SurfaceSiteSurvey.Forward(up),up);
                double low=double.MaxValue,high=double.MinValue;bool supported=true;
                for(int x=-1;x<=1;x+=2)for(int z=-1;z<=1;z+=2)
                {
                    var terrain=Voxel(planet,ground+pose.Right*(x*footX)-pose.Forward*(z*footZ),up);
                    if(!terrain.HasValue){supported=false;continue;}
                    double h=Vector3D.Dot(terrain.Value-ground,up);low=Math.Min(low,h);high=Math.Max(high,h);
                }
                if(!supported||high-low>.38||Math.Abs(high)>4.5)continue;
                for(int x=-5;x<=5&&supported;x+=2)
                    for(int z=-5;z<=7;z+=2)
                    {
                        var terrain=Voxel(planet,ground+pose.Right*(tender?x*1.35:x)-pose.Forward*(tender?z*1.4:z),up);
                        if(!terrain.HasValue||Vector3D.Dot(terrain.Value-ground,up)>high+.25){supported=false;break;}
                    }
                if(!supported)continue;
                pose.Translation=ground+up*(3.40+high);return true;
            }
            return false;
        }

        private void ObserveOrbitalEscort(GalaxyCampaignSave s,GalaxyPhysicalAssetRecord record,GalaxyOperation op,IMyCubeGrid grid)
        {
            var point=grid.GetPosition();
            long body=0;
            bool tender=GalaxyOrbitalGuard.Tender(op);
            var seat=grid.GetCubeBlock(new Vector3I(-1,2,tender?-11:-8));
            var helm=seat==null?null:seat.FatBlock as Sandbox.ModAPI.IMyCockpit;
            if(helm!=null&&helm.CustomName==(tender?"CQ Tender | Pilot":"CQ Escort | Pilot")&&helm.IsWorking&&SafeOwner(grid,record.Faction,true,true))
            {
                double nearest=double.MaxValue;
                foreach(var w in s.Worlds)
                {
                    double distance=Vector3D.Distance(point,w.Centre);
                    if(distance< w.Radius+10000||distance>Math.Max(w.Radius*3.8,w.Radius+220000)||
                        distance>=nearest||!GalaxyOrbitalGuard.Supported(s,w,op.Owner))continue;
                    var planet=runtime.Surface(w.Id);
                    if(planet==null)continue;
                    double surface=(planet.ProjectSurface(point)-w.Centre).Length();
                    if(distance-surface<Math.Max(10000,w.Radius*.55))continue;
                    body=w.Id;nearest=distance;
                }
            }
            long dockOperation=0;
            if(tender&&body!=0)
            {
                var dock=ColonyTerminal(grid,-1,7,8,"CQ Tender | Dorsal Service Connector","ConnectorMedium") as Sandbox.ModAPI.IMyShipConnector;
                if(dock!=null&&dock.IsWorking&&dock.Status==MyShipConnectorStatus.Connected&&
                    dock.OtherConnector!=null&&dock.OtherConnector.CubeGrid!=null)
                {
                    long linkedId=dock.OtherConnector.CubeGrid.EntityId;
                    foreach(var other in s.Operations)
                    {
                        GalaxyPhysicalAssetRecord ore;
                        if(other.Owner==op.Owner&&GalaxyOrbitalGuard.Is(other)&&byId.TryGetValue(other.Id,out ore)&&
                            ore.Grid==linkedId&&ore.Faction==record.Faction){dockOperation=other.Id;break;}
                    }
                }
            }
            runtime.ReportOrbitalGuard(op.Id,body,point,dockOperation);
        }

        internal bool ShipyardPowered(long site)
        {
            GalaxyPhysicalAssetRecord r;
            if(!byId.TryGetValue(site,out r))return false;
            var grid=Grid(r);
            if(grid==null||grid.Closed||grid.MarkedForClose||!grid.IsStatic)return false;
            var block=grid.GetCubeBlock(new Vector3I(2,2,-3));
            var port=block==null?null:block.FatBlock as Sandbox.ModAPI.IMyShipConnector;
            return port!=null&&port.CustomName=="CQ Shipyard | Manual utility dock"&&port.IsWorking;
        }

        internal bool TryOrbitalEscortPosition(GalaxyOperation op,out Vector3D position)
        {
            position=Vector3D.Zero;
            GalaxyPhysicalAssetRecord r;
            if(!GalaxyOrbitalGuard.OrbitalCraft(op)&&!GalaxyRecovery.Is(op)||!byId.TryGetValue(op.Id,out r))return false;
            var grid=Grid(r);
            if(grid==null||grid.Closed||grid.MarkedForClose)return false;
            position=grid.GetPosition();return true;
        }
    }
}

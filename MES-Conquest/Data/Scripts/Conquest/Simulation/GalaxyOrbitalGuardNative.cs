using System;
using VRage.Game.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed partial class GalaxyPhysicalAssets
    {
        private static bool PlayerOrbitalOrder(GalaxyCampaignSave s,GalaxyOperation op)
        {return s.GroundRules&&GalaxyOrbitalGuard.Is(op)&&op.PlayerCommissioned&&s.Factions[op.Owner].Player;}

        private bool TryOrbitalEscortApron(GalaxyWorld w,EarthPlanet planet,GalaxyOperation op,out MatrixD pose)
        {
            pose=MatrixD.Identity;
            var root=op.MobileHome.LengthSquared()>.5?op.MobileHome:TerritorialControl.Centre(op.Home);
            var east=SurfaceSiteSurvey.Forward(root);var north=Vector3D.Cross(root,east);
            int inspected=0;
            for(int i=0;i<24&&inspected<3;i++)
            {
                int n=(i+(int)(op.Id%12)+ticks/12*12)%96;
                double angle=n*Math.PI/6+(n/12%2)*Math.PI/12;
                var up=Vector3D.Normalize(root+(east*Math.Cos(angle)+north*Math.Sin(angle))*(65+34*(n/12))/w.Radius);
                if(TerritorialControl.Region(up)!=op.Home)continue;
                Vector3D ground;
                if(!SurfaceSiteSurvey.Fit(up,w.Radius,planet.Surface,6.25,7.25,out ground))continue;
                ground=planet.ProjectSurface(ground);
                if(Blocked(ground+up*2,15))continue;
                inspected++;
                pose=MatrixD.CreateWorld(ground,SurfaceSiteSurvey.Forward(up),up);
                double low=double.MaxValue,high=double.MinValue;bool supported=true;
                for(int x=-1;x<=1;x+=2)for(int z=-1;z<=1;z+=2)
                {
                    var terrain=Voxel(planet,ground+pose.Right*(x*3.5)-pose.Forward*(z*3),up);
                    if(!terrain.HasValue){supported=false;continue;}
                    double h=Vector3D.Dot(terrain.Value-ground,up);low=Math.Min(low,h);high=Math.Max(high,h);
                }
                if(!supported||high-low>.38||Math.Abs(high)>4.5)continue;
                for(int x=-5;x<=5&&supported;x+=2)
                    for(int z=-5;z<=7;z+=2)
                    {
                        var terrain=Voxel(planet,ground+pose.Right*x-pose.Forward*z,up);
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
            var seat=grid.GetCubeBlock(new Vector3I(-1,2,-8));
            var helm=seat==null?null:seat.FatBlock as Sandbox.ModAPI.IMyCockpit;
            if(helm!=null&&helm.CustomName=="CQ Escort | Pilot"&&helm.IsWorking&&SafeOwner(grid,record.Faction,true,true))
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
            runtime.ReportOrbitalGuard(op.Id,body,point);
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
            if(!GalaxyOrbitalGuard.Is(op)||!byId.TryGetValue(op.Id,out r))return false;
            var grid=Grid(r);
            if(grid==null||grid.Closed||grid.MarkedForClose)return false;
            position=grid.GetPosition();return true;
        }
    }
}

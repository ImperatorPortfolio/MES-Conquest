using System;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed partial class GalaxyPhysicalAssets
    {
        private bool TryEscortApron(GalaxyWorld w,EarthPlanet planet,GalaxyOperation op,Vector3D planned,out MatrixD pose)
        {
            pose=MatrixD.Identity;
            var offset=planned-w.Centre;
            var root=op.Target>=0&&offset.LengthSquared()>1?Vector3D.Normalize(offset):
                op.MobileHome.LengthSquared()>.5?op.MobileHome:TerritorialControl.Centre(op.Home);
            int sector=op.Target>=0?TerritorialControl.Region(root):op.Home;
            var east=SurfaceSiteSurvey.Forward(root);var north=Vector3D.Cross(root,east);
            bool attack=GalaxyAirPatrol.Is(op),intercept=GalaxyInterceptor.Is(op),heavy=GalaxyAirPatrol.Heavy(op),bomber=GalaxyAirPatrol.Bomber(op),recovery=GalaxyRecovery.Is(op);
            double footX=heavy||bomber?3.25:attack||recovery?2:1.5,footZ=bomber?2.75:heavy||recovery?1.75:intercept ? .75 : 1.25;
            int inspected=0;
            for(int i=0;i<24&&inspected<3;i++)
            {
                int n=(i+(int)(op.Id%12)+ticks/12*12)%72;
                double angle=n*Math.PI/6+(n/12%2)*Math.PI/12;
                var up=Vector3D.Normalize(root+(east*Math.Cos(angle)+north*Math.Sin(angle))*(32+24*(n/12))/w.Radius);
                if(TerritorialControl.Region(up)!=sector)continue;
                Vector3D ground;
                if(!SurfaceSiteSurvey.Fit(up,w.Radius,planet.Surface,heavy||bomber?4.3:3.8,recovery?5.7:heavy||bomber?5.2:attack?4.7:3.8,out ground))continue;
                ground=planet.ProjectSurface(ground);
                if(planet.Entity.GetAirDensity(ground)<.60||Blocked(ground+up*2,10))continue;
                inspected++;
                pose=MatrixD.CreateWorld(ground,SurfaceSiteSurvey.Forward(up),up);
                double low=double.MaxValue,high=double.MinValue;bool clear=true;
                for(int x=-1;x<=1;x+=2)for(int z=-1;z<=1;z+=2)
                {
                    var terrain=Voxel(planet,ground+pose.Right*(x*footX)-pose.Forward*(z*footZ),up);
                    if(!terrain.HasValue){clear=false;continue;}
                    double h=Vector3D.Dot(terrain.Value-ground,up);low=Math.Min(low,h);high=Math.Max(high,h);
                }
                if(!clear||high-low>.38||Math.Abs(high)>4.5)continue;
                for(int x=-3;x<=3&&clear;x+=3)for(int z=-3;z<=3;z+=3)
                {
                    var terrain=Voxel(planet,ground+pose.Right*(heavy||bomber?x*1.25:x)-pose.Forward*(recovery?z*1.75:heavy||bomber?z*1.6:attack?z*1.4:z),up);
                    if(!terrain.HasValue||Vector3D.Dot(terrain.Value-ground,up)>high+.25){clear=false;break;}
                }
                if(!clear)continue;
                pose.Translation=ground+up*((heavy?3.40:bomber?2.90:2.40)+high);return true;
            }
            return false;
        }
        private bool EscortHasLift(IMyCubeGrid grid)
        {
            facilityBlocks.Clear();grid.GetBlocks(facilityBlocks);
            Sandbox.ModAPI.IMyRemoteControl control=null;
            foreach(var b in facilityBlocks)
            {
                var item=b.FatBlock as Sandbox.ModAPI.IMyRemoteControl;
                if(item!=null&&item.CustomName=="CQ / Flight controller"){control=item;break;}
            }
            if(control==null||!control.IsWorking)return false;
            var gravity=control.GetNaturalGravity();
            if(gravity.LengthSquared()<.01)return false;
            var up=-Vector3D.Normalize(gravity);
            double lift=0;
            foreach(var b in facilityBlocks)
            {
                var jet=b.FatBlock as Sandbox.ModAPI.Ingame.IMyThrust;
                if(jet!=null&&jet.IsWorking)lift+=Math.Max(0,Vector3D.Dot(jet.WorldMatrix.Backward,up))*jet.MaxEffectiveThrust;
            }
            return lift>=control.CalculateShipMass().PhysicalMass*gravity.Length()*1.12;
        }
        private Vector3D? EscortContact(GalaxyCampaignSave s,GalaxyOperation op)
        {
            if(!GalaxyEscort.Is(op)||op.Returning||op.Target<0)return null;
            var scout=GalaxyEscort.Scout(s,op);
            if(scout==null||scout.Target!=op.Target||GalaxyExpeditions.HoldsCargo(s,scout.Id))return null;
            GalaxyPhysicalAssetRecord tracked;
            if(!byId.TryGetValue(scout.Id,out tracked))return null;
            var grid=Grid(tracked);var world=GalaxyCampaignRules.Find(s,op.World);
            if(grid==null||world==null)return null;
            var direction=grid.GetPosition()-world.Centre;
            if(direction.LengthSquared()<1)return null;
            return GalaxyEscort.Formation(Vector3D.Normalize(direction),
                op.MobileHome.LengthSquared()>.5?op.MobileHome:TerritorialControl.Centre(op.Home),world.Radius);
        }
        private static bool PlayerEscortOrder(GalaxyCampaignSave s,GalaxyOperation op)
        {return s.GroundRules&&GalaxyAirPatrol.AirWing(op)&&op.PlayerCommissioned&&s.Factions[op.Owner].Player;}
    }

    internal sealed partial class GalaxyCampaignRuntime
    {
        private void UpdateAtmosphericWings()
        {
            State.NpcExpeditionsEnabled=State.GroundRules&&GalaxyPhysicalAssets.ColonyLanderAvailable()&&
                GalaxyPhysicalAssets.LaunchComplexAvailable();
            foreach(var w in State.Worlds)
            {
                var p=Surface(w.Id);
                w.AtmosphericWings=p!=null&&p.Entity.HasAtmosphere&&
                    p.Entity.GetAirDensity(p.Surface(Vector3D.Right))>=.60;
            }
        }

        private void EscortChat(string[] args)
        {
            int owner=ReconOwner();
            long escortId,scoutId;
            if(!ReconCanOrder(owner)||args.Length!=4||!long.TryParse(args[2],out escortId)||!long.TryParse(args[3],out scoutId))
            {say("Use /cq escort ESCORT-ID SCOUT-ID from your active faction.");return;}
            var copy=GalaxyCampaignRules.Copy(State);
            var escort=copy.Operations.Find(x=>x.Id==escortId&&x.Owner==owner);
            var scout=copy.Operations.Find(x=>x.Id==scoutId&&x.Owner==owner);
            string failure=GalaxyEscort.Pair(copy,escort,scout);
            if(failure!=null){say(failure);return;}
            GalaxyEscort.Advance(copy,GalaxyCampaignRules.Find(copy,escort.World),escort,
                GalaxyOperations.CanPay(copy.Factions[owner],GalaxyEscort.Upkeep));
            CommitRecon(copy);
            say("Escort #"+escortId+" assigned to scout #"+scoutId+".");
        }
    }
}

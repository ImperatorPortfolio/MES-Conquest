using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    public sealed class GalaxyReconReport
    {
        public long World,Scout;
        public int Owner,Cell,Turn,Expires,Occupier,Facilities,Units;
        public string Contacts;
        public Vector3D Fix;
        public bool ObservedLive;
        public int CameraSamples,CameraContacts;
        internal GalaxyReconReport Copy(){return (GalaxyReconReport)MemberwiseClone();}
    }

    internal static class GalaxyScout
    {
        internal const int Ready=0,Outbound=1,Observe=2,Return=3,Service=4;
        internal const int Purchase=75000,Upkeep=2000;
        internal const int ServiceCost=1500,StarterAllowance=Upkeep+ServiceCost;
        internal static bool CanFund(GalaxyFaction f,GalaxyOperation op,int cost)
        {return f.Player?f.Credits+op.ScoutAllowance>=cost:GalaxyOperations.CanPay(f,cost);}
        internal static bool Fund(GalaxyFaction f,GalaxyOperation op,int cost)
        {
            if(!CanFund(f,op,cost))return false;
            int prepaid=Math.Min(op.ScoutAllowance,cost);
            op.ScoutAllowance-=prepaid;f.Credits-=cost-prepaid;
            return true;
        }

        // Operating radius from the last supply point. Physical reserve checks still apply.
        internal static double Range(GalaxyOperation op)
        {return 20000+10000*(Math.Max(1,Math.Min(5,op.Level))-1);}

        internal static Vector3D Home(GalaxyOperation op)
        {return op.ScoutHome.LengthSquared()>.5?Vector3D.Normalize(op.ScoutHome):TerritorialControl.Centre(op.Home);}
        internal static Vector3D Objective(GalaxyOperation op)
        {return op.ResponseDirection.LengthSquared()>.5?op.ResponseDirection:TerritorialControl.Centre(op.Target);}
        internal static bool SupplyStop(GalaxyOperation op)
        {return op.ScoutSupplyFort!=0&&(op.ScoutSupplyLeg==1||op.ScoutSupplyLeg==3);}
        internal static Vector3D FlightGoal(GalaxyOperation op,Vector3D centre)
        {return SupplyStop(op)?Vector3D.Normalize(op.ScoutSupplyPad-centre):op.Returning?Home(op):Objective(op);}

        internal static int Phase(GalaxyOperation op)
        {return op.ScoutPhase==Ready&&op.Target>=0?(op.Returning?Return:Outbound):op.ScoutPhase;}
        internal static bool IsOwnReady(GalaxyOperation op,int turn)
        {return op.Ready<=turn&&Phase(op)==Ready&&op.Target<0;}
        internal static void Leg(GalaxyOperation op,GalaxyWorld w,int turn,Vector3D from,bool returning)
        {
            op.ScoutFrom=from;op.ScoutPhase=returning?Return:Outbound;op.Returning=returning;
            op.Depart=turn;
            op.Arrival=turn+Math.Max(1,(int)Math.Ceiling(ForecastFrontier.Distance(from,FlightGoal(op,w.Centre),w.Radius)/19000));
        }
        internal static void Dispatch(GalaxyOperation op,GalaxyWorld w,int turn,int cell,Vector3D direction)
        {op.Target=cell;op.ResponseDirection=direction;op.ScoutFix=Vector3D.Zero;op.ScoutCondition=null;Leg(op,w,turn,Home(op),false);}
        internal static void Recall(GalaxyOperation op,GalaxyWorld w,int turn,Vector3D from,string why)
        {
            op.ScoutCondition=why;
            if(op.ScoutSupplyLeg==1)op.ScoutSupplyLeg=4;
            else if(op.ScoutSupplyLeg==2)op.ScoutSupplyLeg=3;
            Leg(op,w,turn,from,true);
        }
        internal static Vector3D Direction(GalaxyOperation op,GalaxyWorld w,int turn)
        {
            int phase=Phase(op);
            if(phase==Observe)return Objective(op);
            if(phase==Ready||phase==Service||op.Target<0)return Home(op);
            var to=FlightGoal(op,w.Centre);
            var from=op.ScoutFrom.LengthSquared()>.5?op.ScoutFrom:phase==Return?Objective(op):Home(op);
            double distance=ForecastFrontier.Distance(from,to,w.Radius);
            double f=Math.Max(0,Math.Min(1,(turn-op.Depart)/(double)Math.Max(1,op.Arrival-op.Depart)));
            return distance<.1?to:ForecastFrontier.AtDistance(from,to,distance*f,w.Radius);
        }
        internal static GalaxyReconReport Latest(GalaxyCampaignSave s,long world,int owner,int cell)
        {return s.Recon.Find(x=>x.Owner==owner&&x.World==world&&x.Cell==cell);}
        internal static void Report(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation op,Vector3D fix,bool live,string contacts,int samples=0,int sightings=0)
        {
            if(Phase(op)!=Observe||op.Target<0)return;
            int cell=op.Target,owner=w.Control[cell];
            var prior=Latest(s,w.Id,op.Owner,cell);
            if(prior!=null)s.Recon.Remove(prior);
            var report=new GalaxyReconReport{World=w.Id,Scout=op.Id,Owner=op.Owner,Cell=cell,Turn=s.Turn,
                Expires=s.Turn+GalaxyFacilityBalance.IntelLifetime(s,w,op.Owner,op.Home),Occupier=live?-1:owner,Fix=fix,
                Contacts=contacts,ObservedLive=live,CameraSamples=samples,CameraContacts=sightings};
            if(!live)
            {
                report.Facilities=s.Sites.FindAll(x=>x.World==w.Id&&x.Cell==cell&&x.Owner!=op.Owner).Count;
                foreach(var a in s.Operations)
                {
                    if(a.World!=w.Id||a.Owner==op.Owner||a.Ready>s.Turn||a.OrePending)continue;
                    if(GalaxyOperations.Facility(a)){if(a.Home==cell)report.Facilities++;}
                    else if(TerritorialControl.Region(GalaxyOperations.Direction(a,w,s.Turn))==cell)report.Units++;
                }
            }
            s.Recon.Add(report);op.Completed=s.Turn;op.Stock=cell+1;op.ScoutFix=fix;op.ScoutCondition="Report sent";
            Recall(op,w,s.Turn,Objective(op),"Report sent");
        }
        internal static void ServiceAtHome(GalaxyOperation op,int turn)
        {
            op.Target=-1;op.Returning=false;op.ResponseDirection=Vector3D.Zero;op.ScoutPhase=Service;op.Arrival=turn+1;
            op.ScoutSupplyLeg=0;op.ScoutSupplyFort=0;op.ScoutSupplyPad=Vector3D.Zero;
        }
        internal static string Status(GalaxyOperation op,int turn)
        {
            if(turn<op.Ready)return "Commissioning / "+(op.Ready-turn)+" round(s)";
            string phase=Phase(op)==Ready?"Ready":Phase(op)==Outbound?"Outbound":Phase(op)==Observe?"Observing":
                Phase(op)==Return?"Returning":"Service";
            return phase+(op.Target<0?"":" / Sector "+(op.Target+1).ToString("000"))+
                (string.IsNullOrEmpty(op.ScoutCondition)?"":" / "+op.ScoutCondition);
        }
    }
}

using System;
using VRageMath;

namespace Conquest
{
    internal static class GalaxyInterceptor
    {
        internal const long Upkeep=3500;
        internal static bool Is(GalaxyOperation op){return op.Kind==GalaxyOperations.Interceptor;}

        internal static bool Legal(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation op,int cell)
        {
            if(w==null||!w.AtmosphericWings||cell<0||cell>=w.Control.Length||w.Control[cell]!=op.Owner||
                !GalaxyFronts.Supplied(s,op.Owner,w,op.Home)||!GalaxyFronts.Supplied(s,op.Owner,w,cell))return false;
            var home=op.MobileHome.LengthSquared()>.5?op.MobileHome:TerritorialControl.Centre(op.Home);
            return ForecastFrontier.Distance(home,TerritorialControl.Centre(cell),w.Radius)<=50000;
        }
        internal static void Assign(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation op,int cell,bool returning)
        {
            var home=op.MobileHome.LengthSquared()>.5?op.MobileHome:TerritorialControl.Centre(op.Home);
            var from=op.Target<0?home:GalaxyOperations.Direction(op,w,s.Turn);
            var toward=returning?home:TerritorialControl.Centre(cell);
            op.EscortDepartDirection=from;op.ResponseDirection=toward;
            op.Target=cell;op.Returning=returning;op.Depart=s.Turn;
            op.Arrival=s.Turn+Math.Max(1,(int)Math.Ceiling(ForecastFrontier.Distance(from,toward,w.Radius)/30000));
        }
        internal static void Advance(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation op,bool funded)
        {
            if(op.Returning){if(s.Turn>=op.Arrival){op.Target=-1;op.Returning=false;}return;}
            if(op.Target>=0)
            {
                if(!funded||!Legal(s,w,op,op.Target))Assign(s,w,op,op.Home,true);
                return;
            }
            if(s.Factions[op.Owner].Player||!funded)return;
            int best=-1,score=-1;
            for(int cell=0;cell<w.Control.Length;cell++)
            {
                if(!Legal(s,w,op,cell)||!GalaxyOperations.HasHostileBorder(s,w,op.Owner,cell)||
                    s.Operations.Exists(x=>Is(x)&&x.Id!=op.Id&&x.Owner==op.Owner&&x.World==w.Id&&
                        x.Target==cell&&!x.Returning))continue;
                int value=GalaxyFronts.Conflict(s,w.Id,cell)!=null?20:5;
                value+=(int)(GalaxyCampaignRules.RandomKey(s.Seed,op.Id,w.Id,cell)%7);
                if(value>score){best=cell;score=value;}
            }
            if(best>=0)Assign(s,w,op,best,false);
        }
        internal static bool OnStation(GalaxyCampaignSave s,GalaxyWorld w,int owner,int sector)
        {
            return s.Operations.Exists(x=>Is(x)&&x.Owner==owner&&x.World==w.Id&&x.Target==sector&&!x.Returning&&
                x.Ready<=s.Turn&&x.Arrival<=s.Turn&&GalaxyOperations.CanPay(s.Factions[owner],Upkeep));
        }
    }

    internal sealed partial class GalaxyCampaignRuntime
    {
        private void InterceptChat(string[] args)
        {
            int owner=ReconOwner();long id;int cell;
            if(!ReconCanOrder(owner)||args.Length!=4||!long.TryParse(args[2],out id)||!int.TryParse(args[3],out cell)||
                cell<1||cell>TerritorialControl.Count)
            {say("Use /cq intercept DRONE-ID FRIENDLY-SECTOR.");return;}
            var copy=GalaxyCampaignRules.Copy(State);
            var drone=copy.Operations.Find(x=>x.Id==id&&x.Owner==owner&&GalaxyInterceptor.Is(x));
            var w=drone==null?null:GalaxyCampaignRules.Find(copy,drone.World);
            if(drone==null||drone.Ready>copy.Turn||!GalaxyInterceptor.Legal(copy,w,drone,cell-1)||
                !GalaxyOperations.CanPay(copy.Factions[owner],GalaxyInterceptor.Upkeep))
            {say("Use a ready, funded interceptor and choose a supplied friendly sector within 50 km.");return;}
            GalaxyInterceptor.Assign(copy,w,drone,cell-1,false);CommitRecon(copy);
            say("Interceptor #"+id+" assigned to defend sector "+cell+".");
        }
    }
}

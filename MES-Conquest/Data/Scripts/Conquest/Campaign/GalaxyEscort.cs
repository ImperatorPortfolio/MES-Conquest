using System;
using VRageMath;

namespace Conquest
{
    internal static class GalaxyEscort
    {
        internal const long Upkeep=4000;
        internal static bool Is(GalaxyOperation op){return op.Kind==GalaxyOperations.Escort;}
        internal static GalaxyOperation Scout(GalaxyCampaignSave s,GalaxyOperation escort)
        {return s.Operations.Find(x=>x.Id==escort.EscortScout&&x.Kind==GalaxyOperations.Scout&&x.Owner==escort.Owner&&x.World==escort.World);}

        internal static string Pair(GalaxyCampaignSave s,GalaxyOperation escort,GalaxyOperation scout)
        {
            if(escort==null||scout==null||!Is(escort)||scout.Kind!=GalaxyOperations.Scout||escort.Owner!=scout.Owner||
                escort.World!=scout.World||escort.Ready>s.Turn||scout.Ready>s.Turn||GalaxyExpeditions.HoldsCargo(s,scout.Id))
                return "Select your ready escort and scout on the same planet.";
            if(s.Operations.Exists(x=>Is(x)&&x.Id!=escort.Id&&x.EscortScout==scout.Id))
                return "That scout already has an assigned escort.";
            escort.EscortScout=scout.Id;
            return null;
        }
        internal static Vector3D Formation(Vector3D scout,Vector3D from,double radius)
        {
            var tangent=from-scout*Vector3D.Dot(from,scout);
            if(tangent.LengthSquared()<1e-8)tangent=SurfaceSiteSurvey.Forward(scout);
            var side=Vector3D.Normalize(Vector3D.Cross(scout,tangent));
            return Vector3D.Normalize(scout+side*(170/Math.Max(100,radius)));
        }
        internal static int InterceptionReduction(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation scout)
        {
            if(scout.Target<0)return 0;
            foreach(var escort in s.Operations)
            {
                if(!Is(escort)||escort.Owner!=scout.Owner||escort.World!=scout.World||escort.Ready>s.Turn||
                    escort.EscortScout!=scout.Id||escort.Returning||escort.Target!=scout.Target||
                    !GalaxyOperations.CanPay(s.Factions[escort.Owner],Upkeep))
                    continue;
                if(ForecastFrontier.Distance(GalaxyOperations.Direction(escort,w,s.Turn),GalaxyScout.Direction(scout,w,s.Turn),w.Radius)<=4500)
                    return 7;
            }
            return 0;
        }
        internal static void Advance(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation escort,bool funded)
        {
            var scout=Scout(s,escort);
            if(!s.Factions[escort.Owner].Player&&scout==null&&funded)
            {
                foreach(var op in s.Operations)
                    if(op.World==w.Id&&op.Owner==escort.Owner&&op.Kind==GalaxyOperations.Scout&&
                        op.Target>=0&&Pair(s,escort,op)==null)
                    {scout=op;break;}
            }
            var home=escort.MobileHome.LengthSquared()>.5?escort.MobileHome:TerritorialControl.Centre(escort.Home);
            bool outbound=scout!=null&&!GalaxyExpeditions.HoldsCargo(s,scout.Id)&&scout.Target>=0&&
                (GalaxyScout.Phase(scout)==GalaxyScout.Outbound||GalaxyScout.Phase(scout)==GalaxyScout.Observe);
            if(funded&&outbound)
            {
                var wanted=Formation(GalaxyScout.Direction(scout,w,s.Turn),home,w.Radius);
                var from=escort.Target<0?home:GalaxyOperations.Direction(escort,w,s.Turn);
                if(ForecastFrontier.Distance(home,wanted,w.Radius)<=110000)
                {
                    escort.EscortDepartDirection=from;escort.ResponseDirection=wanted;
                    escort.Target=scout.Target;escort.Returning=false;escort.Depart=s.Turn;escort.Arrival=s.Turn+1;
                    return;
                }
            }
            if(escort.Target<0)return;
            if(escort.Returning)
            {
                if(s.Turn<escort.Arrival)return;
                escort.Target=-1;escort.Returning=false;escort.ResponseDirection=Vector3D.Zero;return;
            }
            var where=GalaxyOperations.Direction(escort,w,s.Turn);
            escort.EscortDepartDirection=where;escort.ResponseDirection=home;
            escort.Returning=true;escort.Depart=s.Turn;
            escort.Arrival=s.Turn+Math.Max(1,(int)Math.Ceiling(ForecastFrontier.Distance(where,home,w.Radius)/19000));
        }
    }
}

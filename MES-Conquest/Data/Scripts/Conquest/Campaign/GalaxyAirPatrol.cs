using System;
using VRageMath;

namespace Conquest
{
    internal static class GalaxyAirPatrol
    {
        internal const long Upkeep=6000,HeavyUpkeep=9500;
        internal static bool Heavy(GalaxyOperation a){return a.Kind==GalaxyOperations.HeavyAssault;}
        internal static bool Is(GalaxyOperation a){return a.Kind==GalaxyOperations.LightAttack||Heavy(a);}
        internal static bool AirWing(GalaxyOperation a){return GalaxyEscort.Is(a)||Is(a)||GalaxyInterceptor.Is(a);}
        internal static bool Legal(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation a,int cell)
        {
            if(w==null||cell<0||cell>=w.Control.Length||cell==a.Home||!w.AtmosphericWings)return false;
            int owner=w.Control[cell];
            if(owner<0||owner!=a.Owner&&s.Diplomacy[a.Owner*s.Factions.Count+owner]>=0)return false;
            var home=a.MobileHome.LengthSquared()>.5?a.MobileHome:TerritorialControl.Centre(a.Home);
            return GalaxyFronts.Supplied(s,a.Owner,w,a.Home)&&ForecastFrontier.Distance(home,TerritorialControl.Centre(cell),w.Radius)<=(Heavy(a)?32000:45000);
        }
        internal static void Send(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation a,int cell)
        {
            var home=a.MobileHome.LengthSquared()>.5?a.MobileHome:TerritorialControl.Centre(a.Home);
            var from=a.Target<0?home:GalaxyOperations.Direction(a,w,s.Turn);
            var direction=TerritorialControl.Centre(cell);
            a.Target=cell;a.Depart=s.Turn;a.Returning=false;a.EscortDepartDirection=from;a.ResponseDirection=direction;
            a.Arrival=s.Turn+Math.Max(1,(int)Math.Ceiling(ForecastFrontier.Distance(from,direction,w.Radius)/(Heavy(a)?18000:25000)));
        }
        private static void Return(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation a)
        {
            var home=a.MobileHome.LengthSquared()>.5?a.MobileHome:TerritorialControl.Centre(a.Home);
            var from=GalaxyOperations.Direction(a,w,s.Turn);
            a.EscortDepartDirection=from;a.ResponseDirection=home;a.Depart=s.Turn;a.Returning=true;
            a.Arrival=s.Turn+Math.Max(1,(int)Math.Ceiling(ForecastFrontier.Distance(from,home,w.Radius)/(Heavy(a)?18000:25000)));
        }
        internal static void Advance(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation a,bool funded)
        {
            if(a.Target>=0)
            {
                if(a.Returning){if(s.Turn>=a.Arrival){a.Target=-1;a.Returning=false;}return;}
                if(!funded||!Legal(s,w,a,a.Target)||s.Turn>a.Arrival+1){Return(s,w,a);return;}
                return;
            }
            if(s.Factions[a.Owner].Player||!funded)return;
            GalaxySiege best=null;
            foreach(var siege in s.Sieges)
            {
                if(siege.World!=w.Id||siege.Attacker!=a.Owner&&siege.Defender!=a.Owner||
                    !Legal(s,w,a,siege.Cell)||s.Operations.Exists(x=>Is(x)&&x.Id!=a.Id&&x.Owner==a.Owner&&
                    x.World==w.Id&&x.Target==siege.Cell&&!x.Returning))continue;
                if(best==null||siege.Progress>best.Progress||siege.Progress==best.Progress&&siege.Cell<best.Cell)best=siege;
            }
            if(best!=null)Send(s,w,a,best.Cell);
        }
        internal static int Support(GalaxyCampaignSave s,GalaxyWorld w,int owner,int sector)
        {
            int support=0;
            foreach(var a in s.Operations)
                if(Is(a)&&a.Owner==owner&&a.World==w.Id&&a.Target==sector&&!a.Returning&&a.Ready<=s.Turn&&
                    s.Turn>=a.Arrival&&s.Turn<=a.Arrival+2&&GalaxyOperations.CanPay(s.Factions[owner],Heavy(a)?HeavyUpkeep:Upkeep))
                    support=Math.Max(support,Heavy(a)?2500:1500);
            return support;
        }
    }

    internal sealed partial class GalaxyCampaignRuntime
    {
        private void AirPatrolChat(string[] args)
        {
            int owner=ReconOwner();long id;int cell;
            if(!ReconCanOrder(owner)||args.Length!=4||!long.TryParse(args[2],out id)||!int.TryParse(args[3],out cell)||
                cell<1||cell>TerritorialControl.Count)
            {say("Use /cq airpatrol AIRCRAFT-ID SECTOR.");return;}
            var copy=GalaxyCampaignRules.Copy(State);
            var wing=copy.Operations.Find(x=>x.Id==id&&x.Owner==owner&&GalaxyAirPatrol.Is(x));
            if(wing==null||wing.Ready>copy.Turn){say("Select your commissioned Sabre or Mastodon.");return;}
            var w=GalaxyCampaignRules.Find(copy,wing.World);
            if(!GalaxyAirPatrol.Legal(copy,w,wing,cell-1)||!GalaxyOperations.CanPay(copy.Factions[owner],GalaxyAirPatrol.Heavy(wing)?GalaxyAirPatrol.HeavyUpkeep:GalaxyAirPatrol.Upkeep))
            {say("Air cover requires a supplied home, a funded crew, and a friendly or hostile sector in operational range.");return;}
            GalaxyAirPatrol.Send(copy,w,wing,cell-1);CommitRecon(copy);
            say(GalaxyOperations.Name(wing)+" #"+id+" assigned to air cover over sector "+cell+".");
        }
    }
}

using System;
using VRageMath;

namespace Conquest
{
    internal static class GalaxyAirPatrol
    {
        internal const long Upkeep=6000,HeavyUpkeep=9500,BomberUpkeep=10500;
        internal static bool Bomber(GalaxyOperation a){return a.Kind==GalaxyOperations.SiegeBomber;}
        internal static long CostOf(GalaxyOperation a){return Bomber(a)?BomberUpkeep:Heavy(a)?HeavyUpkeep:Upkeep;}
        internal static double TravelPerRound(GalaxyOperation a){return Bomber(a)?16000:Heavy(a)?18000:25000;}
        internal static bool Heavy(GalaxyOperation a){return a.Kind==GalaxyOperations.HeavyAssault;}
        internal static bool Is(GalaxyOperation a){return a.Kind==GalaxyOperations.LightAttack||Heavy(a)||Bomber(a);}
        internal static bool AirWing(GalaxyOperation a){return GalaxyEscort.Is(a)||Is(a)||GalaxyInterceptor.Is(a);}
        internal static bool Legal(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation a,int cell)
        {
            if(w==null||cell<0||cell>=w.Control.Length||cell==a.Home||!w.AtmosphericWings)return false;
            int owner=w.Control[cell];
            if(owner<0||owner!=a.Owner&&s.Diplomacy[a.Owner*s.Factions.Count+owner]>=0)return false;
            if(Bomber(a))
            {
                var intel=GalaxyScout.Latest(s,w.Id,a.Owner,cell);
                if(owner==a.Owner||!GalaxyGroundControl.Building(s,w,cell,owner,true)||
                    (intel==null||intel.Expires<s.Turn)&&GalaxyFronts.Site(s,w.Id,cell)==null)return false;
            }
            var home=a.MobileHome.LengthSquared()>.5?a.MobileHome:TerritorialControl.Centre(a.Home);
            return GalaxyFronts.Supplied(s,a.Owner,w,a.Home)&&ForecastFrontier.Distance(home,TerritorialControl.Centre(cell),w.Radius)<=(Bomber(a)?28000:Heavy(a)?32000:45000);
        }
        internal static void Send(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation a,int cell)
        {
            var home=a.MobileHome.LengthSquared()>.5?a.MobileHome:TerritorialControl.Centre(a.Home);
            var from=a.Target<0?home:GalaxyOperations.Direction(a,w,s.Turn);
            var direction=TerritorialControl.Centre(cell);
            a.Target=cell;a.Depart=s.Turn;a.Returning=false;a.EscortDepartDirection=from;a.ResponseDirection=direction;
            a.Arrival=s.Turn+Math.Max(1,(int)Math.Ceiling(ForecastFrontier.Distance(from,direction,w.Radius)/TravelPerRound(a)));
        }
        private static void Return(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation a)
        {
            var home=a.MobileHome.LengthSquared()>.5?a.MobileHome:TerritorialControl.Centre(a.Home);
            var from=GalaxyOperations.Direction(a,w,s.Turn);
            a.EscortDepartDirection=from;a.ResponseDirection=home;a.Depart=s.Turn;a.Returning=true;
            a.Arrival=s.Turn+Math.Max(1,(int)Math.Ceiling(ForecastFrontier.Distance(from,home,w.Radius)/TravelPerRound(a)));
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
        internal static int Support(GalaxyCampaignSave s,GalaxyWorld w,int owner,int sector,bool offensive=false)
        {
            int support=0;
            foreach(var a in s.Operations)
                if(Is(a)&&a.Owner==owner&&a.World==w.Id&&a.Target==sector&&!a.Returning&&a.Ready<=s.Turn&&
                    s.Turn>=a.Arrival&&s.Turn<=a.Arrival+2&&(!Bomber(a)||offensive&&Legal(s,w,a,sector))&&GalaxyOperations.CanPay(s.Factions[a.Owner],CostOf(a)))
                    support=Math.Max(support,Bomber(a)?3500:Heavy(a)?2500:1500);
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
            if(wing==null||wing.Ready>copy.Turn){say("Select your commissioned Sabre, Mastodon, or Hammer.");return;}
            var w=GalaxyCampaignRules.Find(copy,wing.World);
            if(!GalaxyAirPatrol.Legal(copy,w,wing,cell-1)||!GalaxyOperations.CanPay(copy.Factions[owner],GalaxyAirPatrol.CostOf(wing)))
            {say(GalaxyAirPatrol.Bomber(wing)?"Hammer needs a known hostile installation, supply, and a target within 28 km.":"Air cover needs supply, funding and a legal sector in range.");return;}
            GalaxyAirPatrol.Send(copy,w,wing,cell-1);CommitRecon(copy);
            say(GalaxyOperations.Name(wing)+" #"+id+" assigned to air cover over sector "+cell+".");
        }
    }
}

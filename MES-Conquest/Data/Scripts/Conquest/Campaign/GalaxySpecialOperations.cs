using System;
using VRageMath;

namespace Conquest
{
    internal static class GalaxySpecialOperations
    {
        internal const long Upkeep=3500,SignalsUpkeep=5500;
        internal static bool Is(GalaxyOperation op)
        {return op.Kind==GalaxyOperations.Troops&&(op.ProductionRole=="SPECOPS"||op.ProductionRole=="INFIL");}
        internal static bool Signals(GalaxyOperation op){return op.Kind==GalaxyOperations.Troops&&op.ProductionRole=="INFIL";}
        internal static long CostOf(GalaxyOperation op){return Signals(op)?SignalsUpkeep:Upkeep;}

        internal static bool Legal(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation op,int cell)
        {
            if(w==null||cell<0||cell>=w.Control.Length||op.Ready>s.Turn||op.Strength<=0||
                w.Control[op.Home]!=op.Owner||!GalaxyFronts.Supplied(s,op.Owner,w,op.Home))return false;
            int target=w.Control[cell];
            if(target<0||target==op.Owner||s.Diplomacy[op.Owner*s.Factions.Count+target]>=0)return false;
            foreach(int n in GalaxyCampaignRules.Neighbours(op.Home))
            {
                if(n==cell)return true;
                if(!Signals(op)||n<0||w.Control[n]>=0&&w.Control[n]!=op.Owner)continue;
                foreach(int second in GalaxyCampaignRules.Neighbours(n))if(second==cell)return true;
            }
            return false;
        }
        internal static void Advance(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation op)
        {
            if(op.Completed>0&&s.Turn-op.Completed<4)return;
            if(!s.Factions[op.Owner].Player&&!Legal(s,w,op,op.Target))
            {
                var old=int.MaxValue;op.Target=-1;
                for(int n=0;n<w.Control.Length;n++)
                {
                    if(!Legal(s,w,op,n))continue;
                    var intel=GalaxyScout.Latest(s,w.Id,op.Owner,n);
                    int age=intel==null?int.MinValue:intel.Turn;
                    if(age>=old)continue;
                    old=age;op.Target=n;
                }
            }
            if(!Legal(s,w,op,op.Target)){op.Target=-1;return;}
            int cell=op.Target;
            var prior=GalaxyScout.Latest(s,w.Id,op.Owner,cell);
            if(prior!=null&&prior.ObservedLive&&prior.Expires>=s.Turn)return;
            if(prior!=null)s.Recon.Remove(prior);
            var report=new GalaxyReconReport{World=w.Id,Scout=op.Id,Owner=op.Owner,Cell=cell,Turn=s.Turn,Expires=s.Turn+(Signals(op)?10:6),
                Occupier=w.Control[cell],Fix=w.Centre+TerritorialControl.Centre(cell)*w.Radius,
                Contacts=Signals(op)?"Mossveil signals-intelligence estimate":"Special Operations observation estimate",ObservedLive=false};
            report.Facilities=s.Sites.FindAll(x=>x.World==w.Id&&x.Cell==cell&&x.Owner!=op.Owner).Count;
            foreach(var a in s.Operations)
            {
                if(a.World!=w.Id||a.Owner==op.Owner||a.Ready>s.Turn||a.OrePending||GalaxyExpeditions.HoldsCargo(s,a.Id))continue;
                if(GalaxyOperations.Facility(a)){if(a.Home==cell)report.Facilities++;}
                else if(TerritorialControl.Region(GalaxyOperations.Direction(a,w,s.Turn))==cell)report.Units++;
            }
            s.Recon.Add(report);op.Completed=s.Turn;op.Stock=cell+1;
        }
    }

    internal sealed partial class GalaxyCampaignRuntime
    {
        private void DetachmentChat(string[] args)
        {
            int owner=ReconOwner();long id;int cell;
            if(!ReconCanOrder(owner)||args.Length!=4||!long.TryParse(args[2],out id)||!int.TryParse(args[3],out cell)||
                cell<1||cell>TerritorialControl.Count)
            {say("Use /cq watchsector DETACHMENT-ID SECTOR.");return;}
            var copy=GalaxyCampaignRules.Copy(State);
            var op=copy.Operations.Find(x=>x.Id==id&&x.Owner==owner&&GalaxySpecialOperations.Is(x));
            var w=op==null?null:GalaxyCampaignRules.Find(copy,op.World);
            if(op==null||!GalaxySpecialOperations.Legal(copy,w,op,cell-1))
            {say("Select a supplied detachment and an eligible hostile sector in its range.");return;}
            op.Target=cell-1;CommitRecon(copy);
            say("Detachment #"+id+" is watching sector "+cell+" and reports on campaign rounds.");
        }
    }
}

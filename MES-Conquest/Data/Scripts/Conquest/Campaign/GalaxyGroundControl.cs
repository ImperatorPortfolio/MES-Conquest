using System;
using VRageMath;

namespace Conquest
{
    // One paid or native permanent structure per controlled surface sector.
    // Prior unsupported claims remain in the save as non-owning influence.
    internal static class GalaxyGroundControl
    {
        internal const long OutpostCost=140000;
        private const long Reserve=120000;

        internal static int[] Empty()
        {
            var cells=new int[TerritorialControl.Count];
            for(int i=0;i<cells.Length;i++)cells[i]=-1;
            return cells;
        }

        internal static GalaxyOperation Site(GalaxyCampaignSave s,long world,int cell,int owner)
        {
            return s.Operations.Find(x=>x.World==world&&x.Home==cell&&x.Owner==owner&&x.Kind>=0&&
                x.Paid>0&&!x.OrePending&&x.Ready<=s.Turn);
        }

        internal static bool Building(GalaxyCampaignSave s,GalaxyWorld w,int cell,int owner,bool powered=false)
        {
            if(owner<0||owner>=s.Factions.Count||s.Factions[owner].Defeated)return false;
            var anchor=GalaxyFronts.Anchor(s,owner,w.Id,cell);
            if(anchor!=null&&anchor.Core!=0&&(!powered||anchor.Online))return true;
            var h=GalaxyFronts.Site(s,w.Id,cell);
            if(h!=null&&h.Owner==owner&&(!s.Factions[owner].Player||!powered))return true;
            if(Site(s,w.Id,cell,owner)!=null)return true;
            long faction=s.Factions[owner].NativeId;
            return faction!=0&&s.Markets.Exists(m=>m.World==w.Id&&m.Cell==cell&&m.Faction==faction);
        }

        internal static bool Grounded(GalaxyCampaignSave s,GalaxyWorld w,int owner)
        {
            if(w==null)return false;
            for(int i=0;i<w.Control.Length;i++)
                if(w.Control[i]==owner&&Building(s,w,i,owner,true))return true;
            return false;
        }

        internal static bool RelayValid(GalaxyCampaignSave s,GalaxyAnchor a)
        {
            if(!a.Online||a.Cell>=0)return false;
            var w=GalaxyCampaignRules.Find(s,a.World);
            return w!=null&&(!s.GroundRules||Grounded(s,w,a.Owner));
        }

        internal static bool Initialize(GalaxyCampaignSave s)
        {
            bool first=!s.GroundRules;
            s.GroundRules=true;
            foreach(var w in s.Worlds)if(w.Influence==null)w.Influence=Empty();
            bool changed=Reconcile(s);
            return first||changed;
        }

        internal static bool Reconcile(GalaxyCampaignSave s)
        {
            if(!s.GroundRules)return false;
            bool changed=false;
            foreach(var w in s.Worlds)
            {
                if(w.Influence==null)w.Influence=Empty();
                for(int i=0;i<w.Control.Length;i++)
                {
                    int owner=w.Control[i];
                    if(owner<0)continue;
                    if(!Building(s,w,i,owner))
                    {
                        w.Influence[i]=owner;w.Control[i]=-1;changed=true;
                    }
                    else if(w.Influence[i]>=0){w.Influence[i]=-1;changed=true;}
                }
            }
            if(s.Sieges.RemoveAll(x=>{
                var w=GalaxyCampaignRules.Find(s,x.World);
                return w==null||w.Control[x.Cell]!=x.Defender;
            })>0)changed=true;
            // Keep physical player relays registered, but they project nothing
            // until the faction has regained a supplied facility on this planet.
            if(s.Anchors.RemoveAll(a=>a.Cell<0&&a.Core==0&&!RelayValid(s,a))>0)changed=true;
            return changed;
        }

        internal static bool CanBuild(GalaxyCampaignSave s,GalaxyWorld w,int cell,int owner,long price=OutpostCost)
        {
            if(owner<0||owner>=s.Factions.Count)return false;
            var f=s.Factions[owner];
            if(f.Player||f.Defeated||f.Credits<Reserve+price||cell<0||cell>=w.Control.Length)return false;
            if(s.Operations.Exists(x=>x.World==w.Id&&x.Home==cell&&x.Kind>=0)||GalaxyFronts.Site(s,w.Id,cell)!=null)return false;
            Vector3D position;
            return GalaxyOperations.TryFacilityDirection(s,w,cell,out position);
        }

        internal static bool BuildOutpost(GalaxyCampaignSave s,GalaxyWorld w,int cell,int owner,long price=OutpostCost)
        {
            Vector3D position;
            if(!CanBuild(s,w,cell,owner,price)||!GalaxyOperations.TryFacilityDirection(s,w,cell,out position))return false;
            s.Factions[owner].Credits-=price;
            s.Operations.Add(new GalaxyOperation{Id=s.NextOperation++,Owner=owner,World=w.Id,Home=cell,
                Kind=(int)InstallationKind.FrontierFort,Paid=price,Ready=s.Turn,Occupation=true,SiteDirection=position});
            w.Control[cell]=owner;w.Influence[cell]=-1;return true;
        }

        internal static void FoundingOutposts(GalaxyCampaignSave s)
        {
            // At most one actual post per otherwise unsupported faction/world.
            // Legacy saves do not pay these founding charges on loading.
            foreach(var w in s.Worlds)
            for(int owner=0;owner<s.Factions.Count;owner++)
            {
                if(Grounded(s,w,owner))continue;
                for(int cell=0;cell<w.Control.Length;cell++)
                    if(w.Control[cell]<0&&w.Influence[cell]==owner&&BuildOutpost(s,w,cell,owner))break;
            }
        }

        internal static void Landings(GalaxyCampaignSave s)
        {
            if(s.Turn<12)return;
            foreach(var w in s.Worlds)
            for(int owner=0;owner<s.Factions.Count;owner++)
            {
                var faction=s.Factions[owner];
                if(faction.Player||faction.Defeated||faction.Home==0||(s.Turn+owner)%8!=0||Grounded(s,w,owner))continue;
                var home=GalaxyCampaignRules.Find(s,faction.Home);
                if(home==null||!Grounded(s,home,owner))continue;
                bool nearby=Vector3D.DistanceSquared(home.Centre,w.Centre)<(double)GalaxyFronts.SupplyRange*GalaxyFronts.SupplyRange;
                int best=-1;uint rank=0;
                for(int cell=0;cell<w.Control.Length;cell++)
                {
                    if(w.Control[cell]>=0||!nearby&&w.Influence[cell]!=owner||!CanBuild(s,w,cell,owner,OutpostCost+40000))continue;
                    uint r=GalaxyCampaignRules.RandomKey(s.Seed,w.Id,cell,owner+s.Turn*13L);
                    if(w.Influence[cell]==owner)r=r/2+2147483648u;else r/=2;
                    if(best<0||r>rank){best=cell;rank=r;}
                }
                if(best>=0)BuildOutpost(s,w,best,owner,OutpostCost+40000);
            }
        }

        internal static bool PrepareCapture(GalaxyCampaignSave s,GalaxyWorld w,int cell,int attacker,int defender)
        {
            if(!s.GroundRules)return true;
            if(GalaxyFronts.Site(s,w.Id,cell)!=null||Site(s,w.Id,cell,defender)!=null||Building(s,w,cell,attacker))return true;
            // Native stations and player-owned structures are not reassigned or
            // destroyed by the strategic simulation. The invader needs its own post.
            return BuildOutpost(s,w,cell,attacker);
        }

        internal static void Transfer(GalaxyCampaignSave s,GalaxyWorld w,int cell,int attacker,int defender)
        {
            if(!s.GroundRules)return;
            foreach(var captured in s.Operations)
                if(captured.World==w.Id&&captured.Home==cell&&captured.Owner==defender&&captured.Kind>=0)captured.Owner=attacker;

            w.Influence[cell]=-1;
        }
    }
}
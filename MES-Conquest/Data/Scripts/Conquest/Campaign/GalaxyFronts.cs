using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    public sealed class GalaxyAnchor
    {
        public int Owner,Cell,DownSince=-1;
        public long Core,World;
        public Vector3D Position;
        public bool Online;
        internal GalaxyAnchor Copy()
        {return new GalaxyAnchor{Owner=Owner,Cell=Cell,Core=Core,World=World,Position=Position,Online=Online,DownSince=DownSince};}
    }

    public sealed class GalaxySiege
    {
        public long World;
        public int Cell,Attacker,Defender,Progress,Updated;
        internal GalaxySiege Copy()
        {return new GalaxySiege{World=World,Cell=Cell,Attacker=Attacker,Defender=Defender,Progress=Progress,Updated=Updated};}
    }

    internal static class GalaxyFronts
    {
        internal const int Hold=3,SupplyRange=1600000;
        internal static int Slot(GalaxyCampaignSave s,long faction)
        {return s.Factions.FindIndex(x=>x.NativeId==faction);}
        internal static GalaxySiege Conflict(GalaxyCampaignSave s,long world,int cell)
        {return s.Sieges.Find(x=>x.World==world&&x.Cell==cell);}
        internal static GalaxyAnchor Anchor(GalaxyCampaignSave s,int owner,long world,int cell)
        {return s.Anchors.Find(a=>a.Owner==owner&&a.World==world&&a.Cell==cell);}
        internal static bool Orbital(GalaxyCampaignSave s,int owner,long world)
        {return s.Anchors.Exists(a=>a.Owner==owner&&a.World==world&&a.Cell==-1&&GalaxyGroundControl.RelayValid(s,a));}
        internal static GalaxyHeadquarters Site(GalaxyCampaignSave s,long world,int cell)
        {return s.Sites.Find(x=>x.World==world&&x.Cell==cell);}

        internal static bool PoweredHead(GalaxyCampaignSave s,int owner)
        {
            var f=s.Factions[owner];
            if(!f.Player)return f.Home!=0||s.Sites.Exists(h=>h.Owner==owner);
            var a=Anchor(s,owner,f.Home,f.Capital);return f.Home!=0&&a!=null&&a.Online;
        }

        internal static bool Supplied(GalaxyCampaignSave s,int owner,GalaxyWorld w,int cell)
        {
            if(owner<0||owner>=s.Factions.Count||s.Factions[owner].Defeated)return false;
            if(s.Factions[owner].Player&&!PoweredHead(s,owner))return false;
            if(!s.GroundRules&&Orbital(s,owner,w.Id)&&(!s.Factions[owner].Player||RelayReach(s,owner,w,
                Anchor(s,owner,w.Id,-1).Position)))return true;
            var queue=new Queue<int>();var seen=new bool[w.Control.Length];
            if(w.Control[cell]==owner){seen[cell]=true;queue.Enqueue(cell);}
            foreach(int near in GalaxyCampaignRules.Neighbours(cell))
                if(near>=0&&!seen[near]&&w.Control[near]==owner){seen[near]=true;queue.Enqueue(near);}
            while(queue.Count>0)
            {
                int i=queue.Dequeue();
                if(s.GroundRules&&GalaxyGroundControl.Building(s,w,i,owner,true))return true;
                var baseAt=Site(s,w.Id,i);
                if(baseAt!=null&&baseAt.Owner==owner)
                {
                    if(!s.Factions[owner].Player)return true;
                    var post=Anchor(s,owner,w.Id,i);if(post!=null&&post.Online&&PoweredHead(s,owner))return true;
                }
                foreach(int next in GalaxyCampaignRules.Neighbours(i))
                    if(next>=0&&!seen[next]&&w.Control[next]==owner){seen[next]=true;queue.Enqueue(next);}
            }
            return false;
        }

        private static bool RelayReach(GalaxyCampaignSave s,int slot,GalaxyWorld w,Vector3D point)
        {
            if(!PoweredHead(s,slot))return false;
            double range=(double)SupplyRange*SupplyRange;
            var linked=new List<Vector3D>{s.Factions[slot].Headquarters};
            var remaining=new List<GalaxyAnchor>();
            foreach(var a in s.Anchors)if(a.Owner==slot&&GalaxyGroundControl.RelayValid(s,a))remaining.Add(a);
            for(int i=0;i<linked.Count;i++)
            {
                if(Vector3D.DistanceSquared(linked[i],point)<=range)return true;
                for(int j=remaining.Count-1;j>=0;j--)
                    if(Vector3D.DistanceSquared(linked[i],remaining[j].Position)<=range)
                    {linked.Add(remaining[j].Position);remaining.RemoveAt(j);}
            }
            return false;
        }

        internal static string Commission(GalaxyCampaignSave s,long id,string tag,string name,long core,long world,int cell,Vector3D point,
            Func<GalaxyFaction,int> relation,bool ruins=false)
        {
            if(id==0||core==0||string.IsNullOrEmpty(tag))return "The Core needs your Space Engineers faction.";
            var w=GalaxyCampaignRules.Find(s,world);
            if(w==null||cell< -1||cell>=w.Control.Length)return "No surveyed sector here.";
            if(cell>=0)
            {
                var dir=point-w.Centre;double mag=dir.Length();
                if(!(mag>w.Radius*.5&&mag<w.Radius*1.6)||TerritorialControl.Region(dir/mag)!=cell)return "The Core is not in this surface sector.";
            }
            int slot=Slot(s,id);bool first=slot<0;
            if(s.Winner>=0)return "This campaign has ended.";
            if(!first&&!s.Factions[slot].Player||first&&s.Factions.Exists(f=>string.Equals(f.Tag,tag,StringComparison.OrdinalIgnoreCase)))
                return "This faction tag belongs to another campaign participant.";
            var same=s.Anchors.Find(a=>a.Core==core);
            if(same!=null)return "This Core is already registered.";
            if(cell<0&&s.GroundRules&&(first||!GalaxyGroundControl.Grounded(s,w,slot)))return "Build a powered ground facility on this planet before commissioning an orbital relay.";
            var previous=first?null:Anchor(s,slot,world,cell);
            if(previous!=null)
            {
                if(previous.Online||Vector3D.DistanceSquared(previous.Position,point)>150*150)return "A Core already controls this objective.";
                previous.Core=core;previous.Online=true;previous.DownSince=-1;
                return null;
            }
            if(cell<0)
            {
                if(first||!s.GroundRules&&!RelayReach(s,slot,w,point)||s.GroundRules&&!PoweredHead(s,slot))return "Build a supplied HQ before commissioning an orbital relay.";
                s.Anchors.Add(new GalaxyAnchor{Owner=slot,Cell=-1,World=world,Core=core,Position=point,Online=true});
                return null;
            }
            int owner=w.Control[cell];var objective=Site(s,w.Id,cell);
            if(first)
            {
                if(owner>=0||objective!=null)return "Your first HQ must be in an unclaimed sector.";
                if(!GalaxyCampaignRules.Separated(s,w,point,true))return "Too close to an existing HQ for a starter claim.";
                var before=s.Diplomacy;int n=s.Factions.Count;
                var expanded=new List<int>();
                for(int i=0;i<=n;i++)for(int j=0;j<=n;j++)
                    expanded.Add(i==n&&j==n?0:i<n&&j<n?before[i*n+j]:
                        Math.Max(-1,Math.Min(1,relation(s.Factions[i==n?j:i]))));
                slot=n;s.Factions.Add(new GalaxyFaction{NativeId=id,Tag=tag,Name=string.IsNullOrEmpty(name)?tag:name,
                    Type="Player",Player=true,PowerAssigned=true});
                s.Diplomacy=expanded;
                if(!GalaxyCampaignRules.Place(s,slot,w,cell,point,true,true))throw new InvalidOperationException("Validated Core placement changed.");
            }
            else
            {
                if(s.Factions[slot].Defeated)return "This faction is no longer a campaign contender.";
                bool newLanding=s.GroundRules&&owner<0&&!GalaxyGroundControl.Grounded(s,w,slot)&&PoweredHead(s,slot);
                if(owner!=slot&&!newLanding&&!Supplied(s,slot,w,cell))return "Connect this sector to an active ground facility first.";
                if(objective!=null&&objective.Owner!=slot&&!ruins)return "Capture the installation itself before building an outpost here.";
                if(s.Factions[slot].Home==0&&owner==slot&&objective==null&&GalaxyCampaignRules.Separated(s,w,point))
                {
                    if(!GalaxyCampaignRules.Place(s,slot,w,cell,point))return "No valid HQ position at this Core.";
                }
                if(owner>=0&&owner!=slot&&s.Diplomacy[slot*s.Factions.Count+owner]>=0)return "This sector belongs to a faction you are not at war with.";
                if(owner==-1)w.Control[cell]=slot;
            }
            s.Anchors.Add(new GalaxyAnchor{Owner=slot,Cell=cell,World=world,Core=core,Position=point,Online=true});
            if(s.GroundRules&&w.Control[cell]==slot)w.Influence[cell]=-1;
            return null;
        }

        internal static void SetOnline(GalaxyAnchor a,bool online,int turn)
        {
            a.Online=online;
            if(online)a.DownSince=-1;else if(a.DownSince<0)a.DownSince=turn;
        }

        internal static bool Push(GalaxyCampaignSave s,GalaxyWorld w,int cell,int a,int d,int cost)
        {
            if(a==d||d<0||w.Control[cell]!=d||s.Diplomacy[a*s.Factions.Count+d]>=0||
                s.Factions[a].Credits<cost)return false;
            var siege=Conflict(s,w.Id,cell);
            if(siege==null){siege=new GalaxySiege{World=w.Id,Cell=cell,Attacker=a,Defender=d,Updated=-1};s.Sieges.Add(siege);}
            if(siege.Attacker!=a||siege.Updated>=s.Turn)return false;
            if(siege.Updated<s.Turn-1)siege.Progress=0;
            siege.Updated=s.Turn;siege.Progress++;s.Factions[a].Credits-=cost;
            var at=Site(s,w.Id,cell);
            if(siege.Progress<Hold+(at==null?0:at.Primary?2:1))return false;
            if(!GalaxyGroundControl.PrepareCapture(s,w,cell,a,d))return false;
            Transfer(s,w,cell,a,d,at);
            s.Sieges.Remove(siege);return true;
        }

        private static void Transfer(GalaxyCampaignSave s,GalaxyWorld w,int cell,int a,int d,GalaxyHeadquarters at)
        {
            GalaxyGroundControl.Transfer(s,w,cell,a,d);
            w.Control[cell]=a;s.Anchors.RemoveAll(x=>x.Owner==d&&x.World==w.Id&&x.Cell==cell);
            if(at==null)return;
            var loser=s.Factions[d];
            if(at.Primary)
            {
                loser.Home=0;loser.Capital=-1;loser.Headquarters=Vector3D.Zero;
                if(!loser.Player)
                {
                    var backup=s.Sites.Find(x=>x.Owner==d&&x!=at);
                    if(backup!=null){backup.Primary=true;loser.Home=backup.World;loser.Capital=backup.Cell;loser.Headquarters=backup.Position;}
                }
            }
            var owner=s.Factions[a];at.Owner=a;at.Primary=owner.Home==0&&!owner.Player;at.Level=Math.Min(at.Primary?5:3,at.Level);at.UpgradeReady=0;
            if(at.Primary){owner.Home=at.World;owner.Capital=at.Cell;owner.Headquarters=at.Position;}
        }

        internal static void Relays(GalaxyCampaignSave s)
        {
            s.Anchors.RemoveAll(a=>a.Core==0&&(s.Factions[a.Owner].Defeated||
                !s.Worlds.Exists(w=>w.Id==a.World&&Array.IndexOf(w.Control,a.Owner)>=0)));
            for(int i=0;i<s.Factions.Count;i++)
            {
                var faction=s.Factions[i];if(faction.Player||faction.Defeated||!s.GroundRules&&faction.Home==0)continue;
                int count=0;foreach(var a in s.Anchors)if(a.Owner==i&&a.Cell<0)count++;
                foreach(var w in s.Worlds)
                {
                    if(count>=4||Orbital(s,i,w.Id))continue;
                    bool localPort=s.GroundRules?GalaxyGroundControl.Grounded(s,w,i):s.Sites.Exists(h=>h.Owner==i&&h.World==w.Id);
                    bool canExtend=!s.GroundRules&&s.Turn>=15&&(s.Turn+i)%8==0&&faction.Credits>=90000&&s.Anchors.Exists(a=>
                        a.Owner==i&&a.Online&&a.Cell<0&&Vector3D.DistanceSquared(a.Position,w.Centre)<(double)SupplyRange*SupplyRange);
                    if(!localPort&&!canExtend)continue;
                    if(!localPort)
                    {
                        int pick=-1;uint rank=0;
                        for(int cell=0;cell<w.Control.Length;cell++)
                        {
                            if(w.Control[cell]>=0)continue;
                            uint r=GalaxyCampaignRules.RandomKey(s.Seed,w.Id,cell,i+1373);
                            if(pick<0||r>rank){pick=cell;rank=r;}
                        }
                        if(pick<0)continue;
                        w.Control[pick]=i;faction.Credits-=90000;
                    }
                    double angle=GalaxyCampaignRules.RandomKey(s.Seed,w.Id,i,988)*(2*Math.PI/4294967296.0);
                    var p=w.Centre+w.Radius*1.9*new Vector3D(Math.Cos(angle),.2,Math.Sin(angle));
                    s.Anchors.Add(new GalaxyAnchor{Owner=i,World=w.Id,Cell=-1,Position=p,Online=true});count++;
                }
            }
        }

        private struct FrontChoice
        {
            public GalaxyWorld World;
            public string Target;
            public int Cell,Defender,Cost,Turns,Progress,Neighbours;
            public long Commitment;
            public bool StartsWar,Recon,Responding,Productive;
            public double Score;
        }

        private static bool WarOpportunity(GalaxyCampaignSave s,GalaxyFaction team,GalaxyWorld w,int defender,
            int neighbours,bool recon,long commitment)
        {
            // Different factions can act differently in the same position. An
            // optional neutral front needs spare cash beyond the funded attack.
            if(team.Credits<commitment+60000)return false;
            int pressure=team.Profile==1?4:team.Profile==3||team.Profile==4?1:2;
            if(neighbours>=2)pressure++;
            if(recon)pressure++;
            if(s.Factions[defender].Power>team.Power)pressure=Math.Max(1,pressure-2);
            uint roll=GalaxyCampaignRules.RandomKey(s.Seed,w.Id,s.Turn,unchecked(team.NativeId*397L)^s.Factions[defender].NativeId^4813L);
            return roll%193<pressure;
        }

        private static int FrontUtility(int profile,FrontChoice choice,int defence)
        {
            int value=24*choice.Neighbours+(choice.Turns>=5?100:choice.Turns==4?75:15)
                -defence/250-(choice.StartsWar?30:0)+(choice.Recon?18:0)+(choice.Progress>0?170:0);
            if(choice.Productive)value+=profile==2?42:profile==3?27:13;
            if(choice.Responding)value+=profile==4?75:22;
            if(profile==1)value+=choice.Neighbours>=2?17:0;
            if(profile==5&&choice.Recon)value+=22;
            return value;
        }

        internal static void Advance(GalaxyCampaignSave s,Func<long,int,int,bool> physical,Func<long,int,int,bool> localSite,Action<string> audit=null)
        {
            int n=s.Factions.Count;
            s.Sieges.RemoveAll(x=>x.Updated<s.Turn-2);
            if(s.Winner>=0)return;
            // Keep native plant and grid ownership authoritative for player engagements.
            foreach(var w in s.Worlds)
            {
                for(int cell=0;cell<w.Control.Length;cell++)
                {
                    int d=w.Control[cell];
                    if(d<0)continue;
                    var at=Site(s,w.Id,cell);
                    for(int a=0;a<n;a++)
                    {
                        if(a==d||!s.Factions[a].Player||s.Factions[a].Defeated||!Supplied(s,a,w,cell))continue;
                        var anchor=Anchor(s,a,w.Id,cell);
                        bool tookBuilding=physical!=null&&physical(w.Id,cell,a);
                        if(at==null?(anchor==null||!anchor.Online)&&(!s.GroundRules||!tookBuilding):!tookBuilding)continue;
                        Push(s,w,cell,a,d,0);
                        break;
                    }
                }
            }
            for(int j=0;j<n;j++)
            {
                int a=(j+s.Turn)%n;
                var team=s.Factions[a];
                if(team.Player||team.Defeated||s.Turn<12)continue;
                FrontChoice best=new FrontChoice();
                int eligible=0;
                foreach(var w in s.Worlds)
                for(int i=0;i<w.Control.Length;i++)
                {
                    int d=w.Control[i];
                    if(d<0||d==a||s.Factions[d].Defeated)continue;
                    int relation=s.Diplomacy[a*n+d];
                    if(relation>=0&&GalaxyArmistice.Active(s,a,d))continue;
                    if(relation>0||relation==0&&(s.Turn<=28||s.Factions[d].Player))continue;
                    int neighbours=0;
                    foreach(int edge in GalaxyCampaignRules.Neighbours(i))if(edge>=0&&w.Control[edge]==a)neighbours++;
                    if(neighbours==0||!Supplied(s,a,w,i))continue;
                    var site=Site(s,w.Id,i);
                    if(site!=null)
                    {
                        if(localSite!=null&&localSite(w.Id,i,a))continue;
                        if(s.Factions[d].Player)
                        {
                            var anchor=Anchor(s,d,w.Id,i);
                            if(anchor!=null&&(anchor.Online||anchor.DownSince<0||s.Turn-anchor.DownSince<4))continue;
                        }
                        else if(neighbours<2&&s.Turn<35)continue;
                    }
                    var active=Conflict(s,w.Id,i);
                    if(active!=null&&(active.Attacker!=a||active.Defender!=d||active.Updated>=s.Turn))continue;
                    int progress=active!=null&&active.Updated==s.Turn-1?active.Progress:0;
                    var defence=GalaxyOperations.DefencePremium(s,w,d,i);
                    int cost=8000+defence-GalaxyAirPatrol.Support(s,w,a,i,true);
                    int turns=Math.Max(1,Hold+(site==null?0:site.Primary?2:1)-progress);
                    long commitment=(long)cost*turns;
                    if(team.Credits<commitment)continue;
                    var facility=s.GroundRules?GalaxyGroundControl.Site(s,w.Id,i,d):null;
                    bool needsPost=s.GroundRules&&site==null&&facility==null&&!GalaxyGroundControl.Building(s,w,i,a);
                    if(needsPost&&!GalaxyGroundControl.CanBuild(s,w,i,a,GalaxyGroundControl.OutpostCost+commitment))continue;
                    bool recon=GalaxyOperations.ReconBonus(s,w,a,i)>0;
                    bool responding=s.Sieges.Exists(z=>z.World==w.Id&&z.Attacker==d&&z.Defender==a&&z.Updated>=s.Turn-1);
                    bool productive=facility!=null&&GalaxyFacilityBalance.Active(s,w,facility)&&
                        (facility.Kind==(int)InstallationKind.Refinery||facility.Kind==(int)InstallationKind.Mine);
                    if(relation==0&&!WarOpportunity(s,team,w,d,neighbours,recon,commitment))continue;
                    eligible++;
                    var candidate=new FrontChoice
                    {
                        World=w,Cell=i,Defender=d,Cost=cost,Turns=turns,Progress=progress,
                        Commitment=commitment+(needsPost?GalaxyGroundControl.OutpostCost:0),StartsWar=relation==0,
                        Target=site!=null?(site.Primary?"primary HQ":"regional HQ"):facility!=null?GalaxyOperations.Name(facility):"frontier sector",
                        Neighbours=neighbours,Recon=recon,Responding=responding,Productive=productive
                    };
                    // Among legal targets use a keyed weighted draw. Last-turn
                    // progress outranks new fronts so funding isn't wasted thrashing.
                    uint bits=GalaxyCampaignRules.RandomKey(s.Seed,w.Id,i,team.NativeId^(s.Turn*37L));
                    double u=(bits+.5)/4294967296.0;
                    candidate.Score=FrontUtility(team.Profile,candidate,defence)-12*Math.Log(-Math.Log(u));
                    if(best.World==null||candidate.Progress>0&&best.Progress==0||
                        (candidate.Progress>0)==(best.Progress>0)&&candidate.Score>best.Score)best=candidate;
                }
                if(best.World!=null)
                {
                    if(best.StartsWar)s.Diplomacy[a*n+best.Defender]=s.Diplomacy[best.Defender*n+a]=-1;
                    Push(s,best.World,best.Cell,a,best.Defender,best.Cost);
                    if(audit!=null&&best.Progress==0)
                        audit("GALAXY FRONT "+team.Tag+" "+(best.StartsWar?"declared war on ":"opened siege against ")+
                            s.Factions[best.Defender].Tag+" at "+best.World.Name+" sector="+(best.Cell+1)+
                            " target="+best.Target+" profile="+GalaxyCampaignRules.Profiles[team.Profile]+
                            " candidates="+eligible+" supply-edges="+best.Neighbours+" fresh-intel="+best.Recon+
                            " counter-pressure="+best.Responding+" productive-target="+best.Productive+
                            " funded-plan="+best.Commitment+" rounds="+best.Turns);
                }
            }
            int standing=0,winner=-1;
            for(int i=0;i<n;i++)
            {
                var f=s.Factions[i];
                if(!f.Defeated&&s.Turn>=30&&f.Home==0&&!s.Worlds.Exists(w=>Array.IndexOf(w.Control,i)>=0)&&
                    !s.Anchors.Exists(a=>a.Owner==i&&a.Online&&(!s.GroundRules||a.Cell<0&&GalaxyGroundControl.RelayValid(s,a))))f.Defeated=true;
                if(!f.Defeated){standing++;winner=i;}
            }
            if(s.Turn>=30&&standing==1)s.Winner=winner;
        }
    }
}

using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    // Strategic X/Z chart cells. These are not land slots, and the map merely
    // renders them. A compact byte payload preserves claims and capture pressure.
    public sealed class GalaxySpaceMap
    {
        public double Left,Top,Span;
        public byte[] Cells;
    }

    internal static class GalaxySpaceControl
    {
        internal const int Width=144,Height=112,Empty=-1,Contested=-2;
        private const int BytesPerCell=5;
        private const double ReachThreshold=.15,LeadRatio=1.18;
        private struct Source {public int Owner;public double X,Z,Strength,Reach,BearingX,BearingZ;}
        internal struct Claim {public int Owner,Challenger,Turns;public bool Disputed;}

        internal static bool Valid(GalaxySpaceMap map)
        {return map!=null&&map.Span>0&&!double.IsInfinity(map.Span)&&map.Cells!=null&&map.Cells.Length==Width*Height*BytesPerCell;}

        internal static Claim Read(GalaxySpaceMap map,int x,int z)
        {
            if(!Valid(map)||x<0||x>=Width||z<0||z>=Height)return new Claim{Owner=Empty,Challenger=Empty};
            int i=(z*Width+x)*BytesPerCell;var p=map.Cells;
            return new Claim{Owner=(p[i]|p[i+1]<<8)-1,Challenger=(p[i+2]|p[i+3]<<8)-1,
                Turns=p[i+4]&127,Disputed=(p[i+4]&128)!=0};
        }

        private static void Write(GalaxySpaceMap map,int x,int z,Claim v)
        {
            int i=(z*Width+x)*BytesPerCell;var p=map.Cells;int a=v.Owner+1,b=v.Challenger+1;
            p[i]=(byte)(a&255);p[i+1]=(byte)(a>>8);p[i+2]=(byte)(b&255);p[i+3]=(byte)(b>>8);
            p[i+4]=(byte)(v.Turns|(v.Disputed?128:0));
        }

        internal static Claim At(GalaxySpaceMap map,double x,double z)
        {
            if(!Valid(map))return new Claim{Owner=Empty,Challenger=Empty};
            int i=(int)Math.Floor((x-map.Left)/map.Span*Width);
            int j=(int)Math.Floor((z-map.Top)/map.Span*Height);
            return Read(map,i,j);
        }

        internal static int Display(Claim v){return v.Disputed?Contested:v.Owner;}

        internal static Claim Resolve(Claim previous,int leader,double strongest,double runner,bool founding,bool advance)
        {
            bool supported=leader>=0&&strongest>=ReachThreshold;
            bool disputed=supported&&runner>=ReachThreshold&&strongest<runner*LeadRatio;
            if(disputed)return new Claim{Owner=previous.Owner,Challenger=Empty,Turns=0,Disputed=true};
            int challenger=supported?leader:Empty;
            if(founding||previous.Owner==challenger)
                return new Claim{Owner=challenger,Challenger=Empty};
            int turns=previous.Challenger==challenger?previous.Turns:0;
            if(advance)turns++;
            if(turns>=2)return new Claim{Owner=challenger,Challenger=Empty};
            return new Claim{Owner=previous.Owner,Challenger=challenger,Turns=turns,Disputed=supported};
        }

        private static GalaxySpaceMap Bounds(GalaxyCampaignSave s)
        {
            double left=double.MaxValue,top=double.MaxValue,right=double.MinValue,bottom=double.MinValue;
            foreach(var w in s.Worlds)
            {
                left=Math.Min(left,w.Centre.X);right=Math.Max(right,w.Centre.X);
                top=Math.Min(top,w.Centre.Z);bottom=Math.Max(bottom,w.Centre.Z);
            }
            double span=Math.Max(450000,Math.Max(right-left,bottom-top))*1.28;
            return new GalaxySpaceMap{Left=(left+right-span)*.5,Top=(top+bottom-span)*.5,Span=span,
                Cells=new byte[Width*Height*BytesPerCell]};
        }

        internal static GalaxySpaceMap Update(GalaxyCampaignSave s,bool advance)
        {
            if(s==null||s.Worlds.Count==0)return null;
            var old=s.Space;bool founding=!Valid(old);
            var map=Bounds(s);
            var list=new List<Source>();
            int n=s.Factions.Count;
            var ports=new int[n];var primary=new int[n];var holdings=new int[n];
            var headings=new Vector2D[n];
            foreach(var world in s.Worlds)
            {
                Array.Clear(ports,0,n);Array.Clear(primary,0,n);Array.Clear(holdings,0,n);Array.Clear(headings,0,n);
                foreach(var site in s.Sites)if(site.World==world.Id)
                {
                    ports[site.Owner]++;if(site.Primary)primary[site.Owner]++;
                    var up=Vector3D.Normalize(site.Position-world.Centre);
                    headings[site.Owner]+=new Vector2D(up.X,up.Z);
                }
                foreach(int owner in world.Control)if(owner>=0)holdings[owner]++;
                for(int i=0;i<n;i++)
                {
                    if(ports[i]==0)continue; // land holdings alone cannot project space power
                    double baseReach=.232+Math.Min(.077,ports[i]*.024+holdings[i]*.0031);
                    double economicSupport=Math.Min(.23,s.Factions[i].Credits/4500000.0);
                    var bearing=headings[i]/ports[i];
                    list.Add(new Source{Owner=i,X=world.Centre.X,Z=world.Centre.Z,BearingX=bearing.X,BearingZ=bearing.Y,
                        Reach=map.Span*baseReach,Strength=.69+ports[i]*.24+primary[i]*.14+Math.Min(.95,holdings[i]*.044)+economicSupport});
                }
            }
            if(s.PlayEnabled)
            {
                list.Clear();
                foreach(var a in s.Anchors)
                {
                    if(!GalaxyGroundControl.RelayValid(s,a)||s.Factions[a.Owner].Defeated)continue;
                    var w=GalaxyCampaignRules.Find(s,a.World);if(w==null)continue;
                    if(s.Factions[a.Owner].Player&&!GalaxyFronts.PoweredHead(s,a.Owner))continue;
                    double strength=.92+Math.Min(.32,s.Factions[a.Owner].Credits/6000000.0);
                    list.Add(new Source{Owner=a.Owner,X=a.Position.X,Z=a.Position.Z,Reach=map.Span*.23,Strength=strength,
                        BearingX=(a.Position.X-w.Centre.X)/(w.Radius*2),BearingZ=(a.Position.Z-w.Centre.Z)/(w.Radius*2)});
                }
                var guards=new HashSet<string>();
                foreach(var a in s.Operations)
                {
                    if(!GalaxyOrbitalGuard.Is(a)||a.GuardWorld==0||a.Ready>s.Turn||a.GuardTurn<s.Turn-1||
                        !GalaxyOperations.CanPay(s.Factions[a.Owner],GalaxyOrbitalGuard.Upkeep))continue;
                    var guardWorld=GalaxyCampaignRules.Find(s,a.GuardWorld);
                    if(!GalaxyOrbitalGuard.Supported(s,guardWorld,a.Owner)||!guards.Add(a.Owner+":"+a.GuardWorld))continue;
                    // Support the existing relay network. A cruiser alone can
                    // never project a claim onto an unsupported orbit.
                    bool tender=s.Operations.Exists(x=>GalaxyOrbitalGuard.Tender(x)&&x.Owner==a.Owner&&
                        x.GuardWorld==a.GuardWorld&&x.GuardDockOperation==a.Id&&x.Ready<=s.Turn&&x.GuardTurn>=s.Turn-1&&
                        GalaxyOperations.CanPay(s.Factions[x.Owner],GalaxyOrbitalGuard.TenderUpkeep)&&
                        Vector3D.DistanceSquared(x.GuardPosition,a.GuardPosition)<=20000*20000.0);
                    list.Add(new Source{Owner=a.Owner,X=a.GuardPosition.X,Z=a.GuardPosition.Z,
                        Reach=Math.Min(.086*map.Span,guardWorld.Radius*3.0),Strength=tender ? .22 : .16});
                }
                foreach(var m in s.Markets)
                {
                    if(m.Kind!="OrbitalStation"||m.World==0)continue;
                    int slot=GalaxyFronts.Slot(s,m.Faction);
                    if(slot<0||s.Factions[slot].Defeated||s.GroundRules&&!GalaxyGroundControl.Grounded(s,GalaxyCampaignRules.Find(s,m.World),slot))continue;
                    list.Add(new Source{Owner=slot,X=m.Position.X,Z=m.Position.Z,Reach=map.Span*.105,Strength=.29});
                }
            }
            var sources=list.ToArray();var weights=new double[n];
            const double tau=Math.PI*2;
            double phase=(GalaxyCampaignRules.RandomKey(s.Seed,12,23)%360)*Math.PI/180;
            double cellW=map.Span/Width,cellH=map.Span/Height;
            for(int z=0;z<Height;z++)for(int x=0;x<Width;x++)
            {
                double u=(x+.5)/Width,v=(z+.5)/Height;
                double ax=map.Left+(x+.5)*cellW,az=map.Top+(z+.5)*cellH;
                // This drift is fixed in world coordinates, not tied to view or turn.
                double nx=u+.012*Math.Sin(tau*(v*5+u*.83)+phase)+.008*Math.Sin(tau*(u*11-v*6));
                double nz=v+.014*Math.Sin(tau*(u*4-v*1.12)-phase)+.006*Math.Sin(tau*(v*13+u*7));
                double px=map.Left+nx*map.Span,pz=map.Top+nz*map.Span;
                Array.Clear(weights,0,n);
                foreach(var source in sources)
                {
                    double dx=px-source.X,dz=pz-source.Z;
                    double f=1-(dx*dx+dz*dz)/(source.Reach*source.Reach);
                    if(f>0)
                    {
                        // HQs on opposite sides of a contested planet project power
                        // into different approaches rather than tying over a whole disc.
                        double heading=(dx*source.BearingX+dz*source.BearingZ)/source.Reach;
                        weights[source.Owner]+=source.Strength*f*f*(1+.43*heading);
                    }
                }
                int best=Empty;
                double strength=0,second=0;
                for(int i=0;i<n;i++)
                {
                    double signal=weights[i];
                    if(signal>strength){second=strength;strength=signal;best=i;}
                    else if(signal>second)second=signal;
                }
                var existing=founding?new Claim{Owner=Empty,Challenger=Empty}:At(old,ax,az);
                Write(map,x,z,Resolve(existing,best,strength,second,founding,advance));
            }
            return map;
        }
    }
}

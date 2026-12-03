using System;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.ModAPI;
using VRageMath;

namespace Conquest
{
    // Isolated strategic forecast. No grid, bank, faction diplomacy or campaign-save writes.
    // History owns immutable completed snapshots; only a newly copied round may be modified.
    internal sealed class PoliticalSimulation
    {
        public const int MaxRounds=256;
        private const long StartingCredits=500000, HqIncome=50000, MineCost=250000, MineIncome=100000, FortCost=400000;
        private const int MineLimit=16,FortLimit=12;
        private const double MaxLink=20000;
        private static readonly double[] RingRadii={0,8500,12500,16500};
        private static readonly int[] RingCounts={0,4,4,8};
        private readonly CampaignData live;
        private readonly SphericalTerritories geometry;
        private readonly FactionRegistry factions;
        private readonly Func<bool> canAdmin;
        private readonly Action<string> log;
        private readonly List<RoundState> history=new List<RoundState>();
        private int cursor;
        public int Revision {get;private set;}
        public bool Started {get{return history.Count>0;}}
        public int Round {get{return cursor;}}
        public int Latest {get{return history.Count-1;}}
        public RoundState Current {get{return Started?history[cursor]:null;}}
        public bool Authorized {get{return canAdmin()&&live.Starter;}}
        public bool CanAdvance {get{return Authorized&&Started&&(cursor<Latest||Latest<MaxRounds);}}
        public bool CanBack {get{return Authorized&&cursor>0;}}

        internal sealed class Colony
        {
            public int Slot, Mines, Ring, MineRemaining, RingRemaining, RetiringForts, RetireRemaining;
            public long Id,Credits;
            public string Tag,Name,Type;
            public Vector3D Centre,U,V;
            public Vector3D[] Normals;
            public double CosRadius;
            public Colony Copy()
            {
                return new Colony{Slot=Slot,Id=Id,Tag=Tag,Name=Name,Type=Type,Centre=Centre,U=U,V=V,Credits=Credits,
                    Mines=Mines,Ring=Ring,MineRemaining=MineRemaining,RingRemaining=RingRemaining,
                    RetiringForts=RetiringForts,RetireRemaining=RetireRemaining,Normals=Normals,CosRadius=CosRadius};
            }
            public int Forts {get{return RingCounts[Ring]+RetiringForts;}}
            public int TargetForts {get{return RingRemaining>0?RingCounts[Ring+1]:0;}}
            public double Radius {get{return Ring==0?CampaignData.StarterRadius:RingRadii[Ring];}}
            public long Income {get{return HqIncome+Mines*MineIncome;}}
            public long Upkeep {get{return Mines*10000L+Forts*5000L;}}
        }
        internal sealed class RoundState
        {
            public readonly List<Colony> Colonies=new List<Colony>();
            public readonly List<string> Events=new List<string>();
            // Symmetric diplomatic state: -1 war, 0 neutral, 1 friendly.
            public int[,] Relations;
            public RoundState Copy()
            {
                var next=new RoundState();
                foreach(var c in Colonies)next.Colonies.Add(c.Copy());
                int n=Colonies.Count;next.Relations=new int[n,n];
                for(int i=0;i<n;i++)for(int j=0;j<n;j++)next.Relations[i,j]=Relations[i,j];
                return next;
            }
        }

        public PoliticalSimulation(CampaignData live,SphericalTerritories geometry,FactionRegistry factions,Func<bool> canAdmin,Action<string> log)
        {this.live=live;this.geometry=geometry;this.factions=factions;this.canAdmin=canAdmin;this.log=log;}

        public bool Reset()
        {
            if(!Authorized)return false;
            var initial=new RoundState();
            for(int i=0;i<live.Territories.Count;i++)
            {
                var record=live.Territories[i];
                if(!geometry.Claimed(i)||factions.Relationship(record)==Relation.Missing)continue;
                Vector3D d=geometry.Centre(i),axis=Math.Abs(d.Y)<.9?Vector3D.Up:Vector3D.Right;
                Vector3D u=Vector3D.Normalize(Vector3D.Cross(d,axis));
                initial.Colonies.Add(new Colony{Slot=i,Id=record.FactionId,Tag=record.AssignedTag,Name=factions.Label(record),
                    Type=factions.Details(record),Centre=d,U=u,V=Vector3D.Cross(d,u),Credits=StartingCredits});
            }
            int n=initial.Colonies.Count;
            if(n==0)return false;
            initial.Relations=new int[n,n];
            foreach(var c in initial.Colonies)PrepareGeometry(c);
            var native=MyAPIGateway.Session.Factions;
            for(int i=0;i<n;i++)for(int j=i+1;j<n;j++)
            {
                string relation=native.GetRelationBetweenFactions(initial.Colonies[i].Id,initial.Colonies[j].Id).ToString();
                int value=relation=="Enemies"?-1:relation=="Friends"?1:0;
                initial.Relations[i,j]=initial.Relations[j,i]=value;
            }
            initial.Events.Add("Forecast initialized from "+n+" commissioned HQs.");
            initial.Events.Add("500,000 SC assumed treasury per faction.");
            initial.Events.Add("Forecast only; live world is unchanged.");
            history.Clear();history.Add(initial);cursor=0;Revision++;
            log("FORECAST RESET | factions="+n);
            return true;
        }

        public bool Back()
        {if(!CanBack)return false;cursor--;Revision++;return true;}

        public bool Forward()
        {
            if(!CanAdvance)return false;
            if(cursor<Latest){cursor++;Revision++;return true;}
            var before=Current;var next=before.Copy();int round=cursor+1,n=next.Colonies.Count;
            var incomeEvents=new List<string>();
            // Phase 1: settle income from previously operational assets; advance projects.
            for(int i=0;i<n;i++)
            {
                var c=next.Colonies[i];long income=c.Income,upkeep=c.Upkeep;
                c.Credits+=income-upkeep;
                string completed="";
                if(c.MineRemaining>0&&--c.MineRemaining==0){c.Mines++;completed+="; mine completed";}
                if(c.RetireRemaining>0&&--c.RetireRemaining==0)
                {
                    int retired=c.RetiringForts;c.RetiringForts=0;
                    long salvage=retired*FortCost/4;c.Credits+=salvage;
                    completed+="; retired "+retired+" forts, +"+Money(salvage);
                }
                if(c.RingRemaining>0&&--c.RingRemaining==0)
                {
                    c.RetiringForts=RingCounts[c.Ring];c.Ring++;
                    PrepareGeometry(c);
                    if(c.RetiringForts>0)c.RetireRemaining=1;
                    completed+="; "+RingCounts[c.Ring]+" forts complete, frontier extended";
                }
                if(completed.Length>0)next.Events.Add(c.Tag+completed.Substring(1));
                incomeEvents.Add(c.Tag+" +"+Money(income-upkeep)+" net income");
            }
            // Phase 2: resolve decisions in a stable rotating priority order.
            // All expansion checks include reserved rings, so no simultaneous overlap.
            for(int step=0;step<n;step++)
            {
                int i=(round+step)%n;var c=next.Colonies[i];
                int desiredMines=Math.Min(MineLimit,2+c.Ring*2+(i%3));
                if(c.MineRemaining==0&&c.Mines<desiredMines&&c.Credits>=MineCost)
                {
                    c.Credits-=MineCost;c.MineRemaining=2;
                    next.Events.Add(c.Tag+" orders mine (-"+Money(MineCost)+", 2 rounds)");
                }
                if(c.RingRemaining==0&&c.RetireRemaining==0&&c.Ring<RingRadii.Length-1)
                {
                    int target=c.Ring+1;long cost=RingCounts[target]*FortCost;
                    if(c.Credits>=cost&&c.Forts+RingCounts[target]<=FortLimit&&CanReserve(next,i,target))
                    {
                        c.Credits-=cost;c.RingRemaining=3;
                        next.Events.Add(c.Tag+" orders "+RingCounts[target]+" frontier forts (-"+Money(cost)+", 3 rounds)");
                    }
                }
            }
            // Phase 3: bilateral decisions use the same completed/reserved snapshot.
            // No combat or territorial transfers are fabricated.
            for(int i=0;i<n;i++)for(int j=i+1;j<n;j++)
            {
                var a=next.Colonies[i];var b=next.Colonies[j];
                double gap=Distance(a.Centre,b.Centre)-a.Radius-b.Radius;
                int old=before.Relations[i,j],value=old;
                bool aggressive=a.Tag=="SPRT"||a.Tag=="FCTM"||b.Tag=="SPRT"||b.Tag=="FCTM"||
                    a.Type.StartsWith("Military",StringComparison.Ordinal)||b.Type.StartsWith("Military",StringComparison.Ordinal);
                int schedule=(i*17+j*31+round)%11;
                if(old>=0&&gap<30000&&aggressive&&schedule==0)value=-1;
                else if(old==-1&&gap>40000&&schedule==0)value=0;
                else if(old==0&&gap<50000&&!aggressive&&schedule==0)value=1;
                if(old!=value)
                {
                    next.Relations[i,j]=next.Relations[j,i]=value;
                    next.Events.Add(a.Tag+" / "+b.Tag+": "+(value<0?"declare war":value>0?"friendly pact":"make peace"));
                }
            }
            next.Events.AddRange(incomeEvents);
            history.Add(next);cursor++;Revision++;
            foreach(string message in next.Events)log("FORECAST ROUND "+round+" | "+message);
            return true;
        }

        private double Distance(Vector3D a,Vector3D b)
        {return Math.Acos(Math.Max(-1,Math.Min(1,Vector3D.Dot(a,b))))*live.Radius;}
        private Vector3D Vertex(Colony c,int ring,int vertex)
        {
            double theta=2*Math.PI*vertex/RingCounts[ring]+Math.PI/4;
            double radius=RingRadii[ring]/live.Radius;
            return c.Centre*Math.Cos(radius)+(c.U*Math.Cos(theta)+c.V*Math.Sin(theta))*Math.Sin(radius);
        }
        private bool CanReserve(RoundState state,int index,int ring)
        {
            var c=state.Colonies[index];
            if(RingRadii[ring]/live.Radius>=Math.PI/4)return false;
            // Regular rings are intentionally conservative. Their enclosing caps never
            // intersect other existing or pending caps; actual claims are geodesic polygons.
            for(int i=0;i<RingCounts[ring];i++)
            {
                Vector3D a=Vertex(c,ring,i),b=Vertex(c,ring,(i+1)%RingCounts[ring]);
                if(Distance(a,b)>MaxLink)return false;
                Vector3D normal=Vector3D.Normalize(Vector3D.Cross(a,b));
                if(Vector3D.Dot(normal,c.Centre)<0)normal=-normal;
                // All previous control points (or the original cap) must remain inside.
                if(c.Ring==0)
                {if(Vector3D.Dot(normal,c.Centre)<Math.Sin(CampaignData.StarterRadius/live.Radius))return false;}
                else for(int k=0;k<RingCounts[c.Ring];k++)
                    if(Vector3D.Dot(normal,Vertex(c,c.Ring,k))< -1e-8)return false;
            }
            for(int j=0;j<state.Colonies.Count;j++)
            {
                if(j==index)continue;
                var other=state.Colonies[j];
                double reserved=other.RingRemaining>0?RingRadii[other.Ring+1]:other.Radius;
                if(Distance(c.Centre,other.Centre)<RingRadii[ring]+reserved+500)return false;
            }
            return true;
        }
        // Cache immutable edge normals per completed ring, not per map pixel.
        private void PrepareGeometry(Colony c)
        {
            c.CosRadius=Math.Cos(c.Radius/live.Radius);
            c.Normals=new Vector3D[RingCounts[c.Ring]];
            for(int i=0;i<c.Normals.Length;i++)
            {
                Vector3D normal=Vector3D.Cross(Vertex(c,c.Ring,i),Vertex(c,c.Ring,(i+1)%c.Normals.Length));
                c.Normals[i]=Vector3D.Dot(normal,c.Centre)<0?-normal:normal;
            }
        }
        public int Classify(Vector3D direction)
        {
            if(!Started||direction.LengthSquared()<=0)return -1;
            Vector3D d=Vector3D.Normalize(direction);
            foreach(var c in Current.Colonies)
            {
                if(Vector3D.Dot(d,c.Centre)<c.CosRadius)continue;
                if(c.Ring==0)return c.Slot;
                bool inside=true;
                foreach(Vector3D normal in c.Normals)
                    if(Vector3D.Dot(normal,d)<0){inside=false;break;}
                if(inside)return c.Slot;
            }
            return -1;
        }
        public double Area(Colony c)
        {
            if(c.Ring==0)return 2*Math.PI*live.Radius*live.Radius*(1-Math.Cos(c.Radius/live.Radius))/1000000;
            double area=0;
            for(int i=0;i<RingCounts[c.Ring];i++)
            {
                Vector3D a=c.Centre,b=Vertex(c,c.Ring,i),d=Vertex(c,c.Ring,(i+1)%RingCounts[c.Ring]);
                area+=2*Math.Atan2(Math.Abs(Vector3D.Dot(a,Vector3D.Cross(b,d))),1+Vector3D.Dot(a,b)+Vector3D.Dot(b,d)+Vector3D.Dot(d,a));
            }
            return area*live.Radius*live.Radius/1000000;
        }
        public static string Money(long value){return value.ToString("N0",CultureInfo.InvariantCulture)+" SC";}
    }
}

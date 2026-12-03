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
        public const int MaxRounds=1024;
        private const long StartingCredits=500000, HqIncome=50000, MineCost=250000, MineIncome=100000, FortCost=400000;
        private const int MineLimit=16,FortLimit=12;
        private const double MaxLink=20000;
        private const double FrontierStep=2500, Clearance=500;
        private const int FrontierDuration=3;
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
            public int Slot, Mines, MineRemaining, FrontierRemaining, RetiringForts, RetireRemaining, PendingForts, PendingRetire;
            public long Id,Credits;
            public string Tag,Name,Type;
            public Vector3D Centre,U,V;
            public ForecastFrontier Holding, PendingHolding;
            public string FrontierStatus="Awaiting first decision";
            public Colony Copy()
            {
                return new Colony{Slot=Slot,Id=Id,Tag=Tag,Name=Name,Type=Type,Centre=Centre,U=U,V=V,Credits=Credits,
                    Mines=Mines,MineRemaining=MineRemaining,FrontierRemaining=FrontierRemaining,
                    RetiringForts=RetiringForts,RetireRemaining=RetireRemaining,PendingForts=PendingForts,PendingRetire=PendingRetire,
                    Holding=Holding,PendingHolding=PendingHolding,FrontierStatus=FrontierStatus};
            }
            public int Forts {get{return Holding.Points.Length+RetiringForts;}}
            public int TargetForts {get{return PendingForts;}}
            public double Radius {get{return Holding.Radius;}}
            public long Income {get{return HqIncome+Mines*MineIncome;}}
            public long Upkeep {get{return Mines*10000L+Forts*5000L;}}
        }
        internal sealed class RoundState
        {
            public readonly List<Colony> Colonies=new List<Colony>();
            public readonly List<string> Events=new List<string>();
            public readonly List<string> Decisions=new List<string>();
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
                    Type=factions.Details(record),Centre=d,U=u,V=Vector3D.Cross(d,u),Credits=StartingCredits,
                    Holding=ForecastFrontier.Starter(d,live.Radius)});
            }
            int n=initial.Colonies.Count;
            if(n==0)return false;
            initial.Relations=new int[n,n];
            var native=MyAPIGateway.Session.Factions;
            for(int i=0;i<n;i++)for(int j=i+1;j<n;j++)
            {
                string relation=native.GetRelationBetweenFactions(initial.Colonies[i].Id,initial.Colonies[j].Id).ToString();
                int value=relation=="Enemies"?-1:relation=="Friends"?1:0;
                initial.Relations[i,j]=initial.Relations[j,i]=value;
            }
            foreach(var c in initial.Colonies)
                initial.Decisions.Add(c.Tag+" id="+c.Id+" type="+c.Type+" HQ="+Coordinates(c.Centre)+" treasury="+c.Credits);
            for(int i=0;i<n;i++)for(int j=i+1;j<n;j++)
                initial.Decisions.Add("INITIAL DIPLOMACY "+initial.Colonies[i].Tag+"/"+initial.Colonies[j].Tag+" relation="+initial.Relations[i,j]);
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
                long opening=c.Credits;
                c.Credits+=income-upkeep;
                string completed="";
                if(c.MineRemaining>0&&--c.MineRemaining==0){c.Mines++;completed+="; mine completed";}
                if(c.RetireRemaining>0&&--c.RetireRemaining==0)
                {
                    int retired=c.RetiringForts;c.RetiringForts=0;
                    long salvage=retired*FortCost/4;c.Credits+=salvage;
                    completed+="; retired "+retired+" forts, +"+Money(salvage);
                }
                if(c.FrontierRemaining>0&&--c.FrontierRemaining==0)
                {
                    int built=c.PendingForts;
                    c.Holding=c.PendingHolding;c.PendingHolding=null;
                    c.RetiringForts=c.PendingRetire;c.PendingRetire=0;c.PendingForts=0;
                    if(c.RetiringForts>0)c.RetireRemaining=1;
                    completed+="; "+built+" forts complete, frontier "+c.Holding.Area.ToString("N1",CultureInfo.InvariantCulture)+" km2";
                }
                if(completed.Length>0)next.Events.Add(c.Tag+completed.Substring(1));
                incomeEvents.Add(c.Tag+" +"+Money(income-upkeep)+" net income");
                next.Decisions.Add(c.Tag+" SETTLE opening="+opening+" income="+income+" upkeep="+upkeep+
                    " balance="+c.Credits+" completed="+(completed.Length>0?completed:"none"));
            }
            // Phase 2: resolve decisions in a stable rotating priority order.
            // All expansion checks include reserved holdings, so no simultaneous overlap.
            for(int step=0;step<n;step++)
            {
                int i=(round+step)%n;var c=next.Colonies[i];
                // Save for expansion once a viable income base exists; no ring-dependent mine ceiling.
                int desiredMines=MineLimit;
                long reserve=c.Mines>=3&&c.FrontierRemaining==0&&c.RetireRemaining==0
                    ?(c.Holding.IsCap?4*FortCost:FortCost):0;
                string mineDecision=c.MineRemaining>0?"reject: construction active":c.Mines>=desiredMines?"reject: mine cap":
                    c.Credits<MineCost+reserve?"reject: treasury or expansion reserve":"accept: available capacity and funds";
                next.Decisions.Add(c.Tag+" MINE "+mineDecision+" count="+c.Mines+" remaining="+c.MineRemaining+
                    " cash="+c.Credits+" cost="+MineCost+" reserve="+reserve);
                if(c.MineRemaining==0&&c.Mines<desiredMines&&c.Credits>=MineCost+reserve)
                {
                    c.Credits-=MineCost;c.MineRemaining=2;
                    next.Events.Add(c.Tag+" orders mine (-"+Money(MineCost)+", 2 rounds)");
                }
                string previousStatus=c.FrontierStatus;
                if(c.FrontierRemaining>0)c.FrontierStatus="Building frontier";
                else if(c.RetireRemaining>0)c.FrontierStatus="Retiring replaced fort";
                else
                {
                    int build,retire;
                    ForecastFrontier target=ChooseExpansion(next,i,out build,out retire);
                    next.Decisions.Add(c.Tag+" FRONTIER SELECTION "+(target==null?"none":"best area="+Number(target.Area)+" build="+build+" retire="+retire+" vertices="+Vertices(target)));
                    if(target==null)c.FrontierStatus="Blocked: neighbours, link range or geometry";
                    else
                    {
                        long cost=build*FortCost;
                        if(c.Credits<cost)c.FrontierStatus="Saving "+Money(cost)+" for frontier";
                        else
                        {
                            c.Credits-=cost;c.FrontierRemaining=FrontierDuration;
                            c.PendingHolding=target;c.PendingForts=build;c.PendingRetire=retire;
                            c.FrontierStatus="Building frontier";
                            next.Events.Add(c.Tag+" orders "+(retire>0?"fort relocation":build+" new forts")+" (-"+Money(cost)+", "+FrontierDuration+" rounds)");
                        }
                    }
                }
                next.Decisions.Add(c.Tag+" FRONTIER "+c.FrontierStatus+" activeForts="+c.Holding.Points.Length+
                    " retiring="+c.RetiringForts+" pending="+c.PendingForts+" remaining="+c.FrontierRemaining+
                    " area="+Number(c.Holding.Area)+" pendingArea="+(c.PendingHolding==null?"none":Number(c.PendingHolding.Area))+
                    " cash="+c.Credits);
                if(c.FrontierStatus!=previousStatus&&c.FrontierStatus.StartsWith("Blocked",StringComparison.Ordinal))
                    next.Events.Add(c.Tag+" "+c.FrontierStatus);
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
                next.Decisions.Add("DIPLOMACY "+a.Tag+"/"+b.Tag+" old="+old+" new="+value+
                    " capGapM="+Number(gap)+" aggressive="+aggressive+" schedule="+schedule+
                    " decision="+(old!=value?"change":schedule!=0?"hold: decision interval":"hold: relation or distance threshold"));
                if(old!=value)
                {
                    next.Relations[i,j]=next.Relations[j,i]=value;
                    next.Events.Add(a.Tag+" / "+b.Tag+": "+(value<0?"declare war":value>0?"friendly pact":"make peace"));
                }
            }
            foreach(var c in next.Colonies)
                next.Decisions.Add(c.Tag+" END cash="+c.Credits+" mines="+c.Mines+" forts="+c.Forts+
                    " areaKm2="+Number(c.Holding.Area)+" military=NOT_IMPLEMENTED");
            next.Events.AddRange(incomeEvents);
            history.Add(next);cursor++;Revision++;
            foreach(string message in next.Events)log("FORECAST ROUND "+round+" | "+message);
            return true;
        }

        private double Distance(Vector3D a,Vector3D b)
        {return ForecastFrontier.Distance(a,b,live.Radius);}
        private bool Available(RoundState state,int index,ForecastFrontier target,string candidate)
        {
            string tag=state.Colonies[index].Tag;
            if(target==null)
            {state.Decisions.Add(tag+" CANDIDATE "+candidate+" reject: invalid geometry/link");return false;}
            if(!target.Encloses(state.Colonies[index].Holding,live.Radius))
            {state.Decisions.Add(tag+" CANDIDATE "+candidate+" reject: does not preserve/increase holding");return false;}
            for(int j=0;j<state.Colonies.Count;j++)
            {
                if(j==index)continue;
                var other=state.Colonies[j];
                if(!target.Disjoint(other.PendingHolding??other.Holding,live.Radius,Clearance))
                {state.Decisions.Add(tag+" CANDIDATE "+candidate+" reject: clearance against "+other.Tag);return false;}
            }
            state.Decisions.Add(tag+" CANDIDATE "+candidate+" valid areaKm2="+Number(target.Area));
            return true;
        }
        private ForecastFrontier ChooseExpansion(RoundState state,int index,out int build,out int retire)
        {
            var c=state.Colonies[index];var old=c.Holding;
            build=retire=0;
            ForecastFrontier best=null;
            if(old.IsCap)
            {
                // Initial four-point loop must enclose the 5 km HQ cap.
                // Try different orientations and sizes, not a single preset chain.
                for(int rotation=0;rotation<4;rotation++)
                for(int size=0;size<2;size++)
                {
                    var points=new Vector3D[4];
                    double extent=7500+size*1000;
                    for(int i=0;i<4;i++)
                    {
                        double t=(i+rotation/4.0)*Math.PI/2;
                        points[i]=ForecastFrontier.AtDistance(c.Centre,c.U*Math.Cos(t)+c.V*Math.Sin(t),extent,live.Radius);
                    }
                    var target=ForecastFrontier.Create(c.Centre,points,live.Radius,MaxLink);
                    if(Available(state,index,target,"initial rotation="+rotation+" extent="+extent)&&(best==null||target.Area>best.Area))best=target;
                }
                if(best!=null)build=4;
                return best;
            }
            int count=old.Points.Length;
            // Explicit ordered edits: replace one vertex or insert one along an
            // existing edge. No hull over unrelated bases or automatic annexation.
            for(int i=0;i<count;i++)
            for(int scale=0;scale<3;scale++)
            {
                double step=FrontierStep/(1<<scale);
                var moved=(Vector3D[])old.Points.Clone();
                moved[i]=ForecastFrontier.AtDistance(c.Centre,moved[i],Distance(c.Centre,moved[i])+step,live.Radius);
                var target=ForecastFrontier.Create(c.Centre,moved,live.Radius,MaxLink);
                if(Available(state,index,target,"relocate vertex="+i+" step="+step)&&(best==null||target.Area>best.Area))
                {best=target;build=1;retire=1;}
                if(count>=FortLimit)continue;
                // Split a frontier link with a new point slightly beyond its midpoint.
                var inserted=new Vector3D[count+1];
                for(int j=0;j<=i;j++)inserted[j]=old.Points[j];
                Vector3D mid=Vector3D.Normalize(old.Points[i]+old.Points[(i+1)%count]);
                inserted[i+1]=ForecastFrontier.AtDistance(c.Centre,mid,Distance(c.Centre,mid)+step,live.Radius);
                for(int j=i+1;j<count;j++)inserted[j+1]=old.Points[j];
                target=ForecastFrontier.Create(c.Centre,inserted,live.Radius,MaxLink);
                if(Available(state,index,target,"insert edge="+i+" step="+step)&&(best==null||target.Area>best.Area))
                {best=target;build=1;retire=0;}
            }
            // A single replacement reservation may temporarily exceed 12 by one.
            // No further work is ordered until the old point has been retired.
            return best;
        }
        public int Classify(Vector3D direction)
        {
            if(!Started||direction.LengthSquared()<=0)return -1;
            Vector3D d=Vector3D.Normalize(direction);
            foreach(var c in Current.Colonies)if(c.Holding.Contains(d))return c.Slot;
            return -1;
        }
        public double Area(Colony c){return c.Holding.Area;}
        private static string Number(double value){return value.ToString("R",CultureInfo.InvariantCulture);}
        private static string Coordinates(Vector3D d){return Number(d.X)+","+Number(d.Y)+","+Number(d.Z);}
        private static string Vertices(ForecastFrontier f)
        {
            var text=new System.Text.StringBuilder();
            foreach(var p in f.Points){if(text.Length>0)text.Append(";");text.Append(Coordinates(p));}
            return text.ToString();
        }
        // Export on explicit request only. Stream lines instead of building one giant clipboard string.
        public string ExportAudit()
        {
            if(!Authorized||!Started)return "No authorized forecast to export.";
            const string file="ConquestDecisionAudit.txt";
            try
            {
                using(var writer=MyAPIGateway.Utilities.WriteFileInLocalStorage(file,typeof(PoliticalSimulation)))
                {
                    writer.WriteLine("MES CONQUEST FORECAST AUDIT v1 | live world unchanged");
                    writer.WriteLine("planet="+live.PlanetId+" radiusM="+Number(live.Radius)+" viewedRound="+cursor+" latestRound="+Latest);
                    writer.WriteLine("rules: treasury=500000 HQ=50000 mineCost=250000 mineIncome=100000 mineUpkeep=10000 fortCost=400000 fortUpkeep=5000 mineCap=16 fortCap=12 clearance=500 maxLink=20000");
                    writer.WriteLine("Military, occupation and combat are NOT implemented. Relations are hypothetical.");
                    for(int i=0;i<history.Count;i++)
                    {
                        writer.WriteLine("=== ROUND "+i+" ===");
                        foreach(string line in history[i].Events)writer.WriteLine("EVENT "+line);
                        foreach(string line in history[i].Decisions)writer.WriteLine("AI "+line);
                    }
                }
                log("FORECAST AUDIT EXPORTED "+file+" rounds=0.."+Latest);
                return "Exported "+file+" (0-"+Latest+")";
            }
            catch(Exception ex){log("FORECAST AUDIT EXPORT FAILED "+ex);return "Export failed; see game log.";}
        }
        public static string Money(long value){return value.ToString("N0",CultureInfo.InvariantCulture)+" SC";}
    }
}

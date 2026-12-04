using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRageMath;

namespace Conquest
{
    // One session clock; each body reuses the established strategic engine and
    // stores a separate immutable starting roster. Existing primary saves stay v1.
    public sealed class SystemFrontRecord
    {
        public int Version=1, Origin;
        public LiveCampaignJournal Journal;
        public double Radius, X, Y, Z;
    }

    internal sealed class SystemCampaign
    {
        internal sealed class Front
        {
            public SystemFrontRecord Save;
            public CampaignData Data;
            public SphericalTerritories Geometry;
            public PoliticalSimulation Simulation;
        }

        internal sealed class Actor
        {
            public readonly string Tag,Name,Type;
            public readonly long Id;
            public Actor(string tag,string name,string type,long id=0)
            {Tag=tag;Name=name;Type=type;Id=id==0?AbstractId(tag):id;}
        }

        private readonly SystemConquestCatalog catalog=new SystemConquestCatalog();
        private readonly Dictionary<long,Front> fronts=new Dictionary<long,Front>();
        private readonly List<Front> active=new List<Front>();
        private readonly HashSet<long> suspended=new HashSet<long>();
        private readonly CampaignData mainData;
        private readonly PoliticalSimulation main;
        private readonly FactionRegistry factions;
        private readonly Func<bool> admin;
        private readonly Action<string> log;
        private int nextRefresh,youngest,nextWorker;
        internal const int AutoPeriod=3600;
        private const int DiscoveryPeriod=300;
        internal int Turn {get{return main.Latest;}}
        internal int FrontCount {get{return active.Count+(main.Started?1:0);}}

        public SystemCampaign(CampaignData data,PoliticalSimulation main,FactionRegistry factions,Func<bool> admin,Action<string> log)
        {mainData=data;this.main=main;this.factions=factions;this.admin=admin;this.log=log;}

        internal Front Find(long body)
        {Front f;return fronts.TryGetValue(body,out f)?f:null;}
        internal PoliticalSimulation Simulation(long body)
        {if(body==mainData.PlanetId)return main;var f=Find(body);return f==null?null:f.Simulation;}
        internal CampaignData Data(long body)
        {if(body==mainData.PlanetId)return mainData;var f=Find(body);return f==null?null:f.Data;}

        internal void Step(int frame)
        {
            if(!main.Available){youngest=frame;return;}
            if(frame>=nextRefresh){nextRefresh=frame+DiscoveryPeriod;Discover();}
            if(frame-youngest>=AutoPeriod)
            {
                youngest=frame;
                main.AdvanceClock();
            }
            if(frame%6!=0||active.Count==0)return;
            for(int i=0;i<active.Count;i++)
            {
                var f=active[nextWorker];
                nextWorker=(nextWorker+1)%active.Count;
                if(f.Simulation.Restoring){f.Simulation.RestoreStep();return;}
                if(FrontTarget(Turn,f.Save.Origin)>f.Simulation.Latest&&f.Simulation.AdvanceClock())return;
            }
        }

        internal static int FrontTarget(int turn,int origin){return Math.Max(0,turn-origin);}
        private static string Key(long body){return "MES_CONQUEST_SYSTEM_FRONT_V1_"+body;}
        private static void Persist(SystemFrontRecord record)
        {MyAPIGateway.Utilities.SetVariable<string>(Key(record.Journal.Planet),MyAPIGateway.Utilities.SerializeToXML(record));}

        private void Discover()
        {
            catalog.Refresh();active.Clear();
            foreach(var body in catalog.Bodies)
            {
                if(body.Id==mainData.PlanetId||suspended.Contains(body.Id))continue;
                try
                {
                    var existing=Find(body.Id);
                    if(existing==null)
                    {
                        string xml;
                        bool saved=MyAPIGateway.Utilities.GetVariable<string>(Key(body.Id),out xml);
                        var record=saved?MyAPIGateway.Utilities.SerializeFromXML<SystemFrontRecord>(xml):
                            Build(body.Id,body.Name,body.Centre,body.Radius,Turn,Pool(),main.Committed.DecisionSeed);
                        if(record==null||record.Journal==null||record.Version!=1||record.Journal.Planet!=body.Id||
                            !(Math.Abs(record.Radius-body.Radius)<1)||
                            !(Vector3D.DistanceSquared(body.Centre,new Vector3D(record.X,record.Y,record.Z))<25)||
                            record.Origin<0||record.Origin>Turn||record.Journal.Round>FrontTarget(Turn,record.Origin))
                            throw new InvalidOperationException("System front is incompatible with the current body or clock.");
                        existing=Open(record);
                        if(!saved)Persist(record);
                        fronts.Add(body.Id,existing);
                        log("SYSTEM FRONT "+(saved?"restored":"commissioned")+" "+body.Name+" id="+body.Id+
                            " origin="+record.Origin+" roster="+string.Join(",",Tags(record.Journal)));
                    }
                    active.Add(existing);
                }
                catch(Exception e){suspended.Add(body.Id);log("SYSTEM FRONT preserved but unavailable "+body.Name+" | "+e);}
            }
            if(nextWorker>=active.Count)nextWorker=0;
        }

        internal static string[] Tags(LiveCampaignJournal journal)
        {
            var result=new string[journal.Participants.Count];
            for(int i=0;i<result.Length;i++)result[i]=journal.Participants[i].Tag;
            return result;
        }

        private Front Open(SystemFrontRecord record)
        {
            var data=FrontData(record);
            var geometry=new SphericalTerritories(data.Territories,data.Radius,true);
            var simulation=new PoliticalSimulation(data,geometry,factions,admin,log,true);
            var front=new Front{Save=record,Data=data,Geometry=geometry,Simulation=simulation};
            simulation.BeginSystemFront(record.Journal,()=>Persist(record),
                ()=>!main.Restoring&&main.Available&&Turn<CampaignRules.MaxHistoryHours&&
                    simulation.Latest==FrontTarget(Turn,record.Origin),
                ()=>
                {
                    if(!main.AdvanceClock())return false;
                    return simulation.AdvanceClock();
                });
            return front;
        }

        internal static Actor[] Defaults()
        {
            return new[]{
                new Actor("SPRT","Space Pirates","Pirate"),new Actor("FSTC","First Colony","Military"),
                new Actor("FCTM","The Factorum","None"),new Actor("REAV","Reavers","Pirate"),
                new Actor("MCRN","Martian Congressional Republic Navy","Military"),
                new Actor("DVSR","Divine Sappers","Miner"),new Actor("UVEX","Universal Excavators","Miner"),
                new Actor("ISMC","Interstellar Merchants","Trader"),new Actor("SMCM","Supreme Conglomerate","Trader"),
                new Actor("SOCM","Sovereign Conglomerate","Trader"),new Actor("SPHI","Specialized Heavy Industry","Builder"),
                new Actor("TFHI","The First Heavy Industry","Builder"),new Actor("GCEG","Galactic Engineering","Builder"),
                new Actor("RLIF","Royal Infantry","Military"),new Actor("RTMU","Righteous Munitions","Military")
            };
        }

        private Dictionary<string,Actor> Pool()
        {
            var actors=new Dictionary<string,Actor>(StringComparer.OrdinalIgnoreCase);
            foreach(var f in Defaults())actors.Add(f.Tag,f);
            factions.AddSystemActors(actors);
            return actors;
        }
        private static long AbstractId(string tag)
        {
            unchecked
            {
                ulong x=14695981039346656037UL;
                foreach(char c in tag){x^=char.ToUpperInvariant(c);x*=1099511628211UL;}
                return (long)(x|0x8000000000000000UL);
            }
        }
        private static ulong Rank(long body,Actor actor)
        {
            unchecked
            {
                ulong v=(ulong)(body^AbstractId(actor.Tag));
                v^=v>>30;v*=0xbf58476d1ce4e5b9UL;v^=v>>27;v*=0x94d049bb133111ebUL;return v^(v>>31);
            }
        }
        private static bool Take(List<Actor> roster,Dictionary<string,Actor> pool,string tag)
        {
            Actor a;if(!pool.TryGetValue(tag,out a))return false;
            foreach(var used in roster)if(used.Id==a.Id||string.Equals(a.Tag,used.Tag,StringComparison.OrdinalIgnoreCase))return false;
            roster.Add(a);return true;
        }

        internal static SystemFrontRecord Build(long body,string name,Vector3D centre,double radius,int origin,Dictionary<string,Actor> pool,long campaignSeed=0)
        {
            if(!(radius>0)||body==0)throw new InvalidOperationException("Invalid body.");
            var list=new List<Actor>(pool.Values);
            list.Sort((a,b)=>{int n=Rank(body^campaignSeed,a).CompareTo(Rank(body^campaignSeed,b));return n!=0?n:string.CompareOrdinal(a.Tag,b.Tag);});
            var roster=new List<Actor>();
            bool mars=string.Equals(name,"Mars",StringComparison.OrdinalIgnoreCase);
            bool earth=string.Equals(name,"EarthLike",StringComparison.OrdinalIgnoreCase);
            if(mars){Take(roster,pool,"REAV");Take(roster,pool,"MCRN");}
            else if(earth){Take(roster,pool,"SPRT");Take(roster,pool,"FSTC");}
            else
            {
                foreach(var a in list)if(a.Type=="Pirate"&&a.Tag!="FCTM"&&Take(roster,pool,a.Tag))break;
                foreach(var a in list)if((a.Type=="Military"||a.Tag=="FSTC")&&Take(roster,pool,a.Tag))break;
            }
            foreach(string role in new[]{"Miner","Trader","Builder"})
                foreach(var a in list)if(a.Type==role&&Take(roster,pool,a.Tag))break;
            // Prefer a registered pack faction in the flexible slot. Curated actors
            // fill the roster when the necessary pack is absent.
            var defaults=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var a in Defaults())defaults.Add(a.Tag);
            foreach(var a in list)if(roster.Count<6&&!defaults.Contains(a.Tag))Take(roster,pool,a.Tag);
            foreach(var a in list)if(roster.Count<6&&a.Tag!="FCTM")Take(roster,pool,a.Tag);
            if(roster.Count<2)throw new InvalidOperationException("No eligible opposing factions.");
            var journal=new LiveCampaignJournal{Planet=body,DecisionSeed=unchecked((body^campaignSeed)*6364136223846793005L+1442695040888963407L)};
            var points=SphericalTerritories.Generate(roster.Count);
            var phase=(double)((ulong)body%360)*Math.PI/180;
            double s=Math.Sin(phase),c=Math.Cos(phase);
            for(int i=0;i<roster.Count;i++)
            {
                var a=roster[i];var d=points[i].Seed();
                d=new Vector3D(d.X*c-d.Z*s,d.Y,d.X*s+d.Z*c);
                // Orbital/secondary fronts use virtual sites until physical survey commissions them.
                journal.Participants.Add(new LiveCampaignParticipant{Faction=a.Id,Tag=a.Tag,Name=a.Name,Type=a.Type,
                    Slot=i,Direction=d,Headquarters=centre+d*radius});
            }
            for(int i=0;i<roster.Count;i++)for(int j=0;j<roster.Count;j++)
                journal.Relations.Add(i!=j&&(i==0&&j==1||i==1&&j==0)?-1:0);
            return new SystemFrontRecord{Origin=origin,Journal=journal,Radius=radius,X=centre.X,Y=centre.Y,Z=centre.Z};
        }

        internal static CampaignData FrontData(SystemFrontRecord record)
        {
            var data=new CampaignData{Version=CampaignData.StarterVersion,PlanetId=record.Journal.Planet,Radius=record.Radius,
                CentreX=record.X,CentreY=record.Y,CentreZ=record.Z};
            foreach(var row in record.Journal.Participants)
                data.Territories.Add(new TerritoryRecord{Id=row.Slot+1,AssignedTag=row.Tag,FactionId=row.Faction,
                    PrimaryEnemy=row.Slot==0,StrategicHeadquarters=row.Slot<2,
                    HasHeadquarters=true,HqX=row.Headquarters.X,HqY=row.Headquarters.Y,HqZ=row.Headquarters.Z,
                    X=row.Direction.X,Y=row.Direction.Y,Z=row.Direction.Z,
                    ClaimX=row.Direction.X,ClaimY=row.Direction.Y,ClaimZ=row.Direction.Z});
            return data;
        }

        internal static int OrbitalController(CampaignState state)
        {
            if(state==null)return -1;
            int owner=-1;
            foreach(var c in state.Colonies)
            {
                if(c.Defeated)continue;
                foreach(var site in c.Assets)
                {
                    if(site.Kind!=InstallationKind.OrbitalPort||!site.Serviceable)continue;
                    if(owner>=0&&owner!=c.Slot)return -2;
                    owner=c.Slot;break;
                }
            }
            return owner;
        }
    }
}

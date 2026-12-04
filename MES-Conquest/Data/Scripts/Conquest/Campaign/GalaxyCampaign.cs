using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    // One world save owns the faction roster, diplomacy, turn and every world's
    // territory. Planet views are projections, not independent simulations.
    public sealed class GalaxyCampaignSave
    {
        public int Version=2,Turn,OpeningPlayerRoster,Winner=-1;
        public bool PlayEnabled;
        public bool SpawnPolicyMigrated;
        public bool OperationsInitialized,GroundRules,NpcExpeditionsEnabled,NativeNpcLaunch;
        public int ClockTicks;
        public long NextOperation=1;
        public List<GalaxyOperation> Operations=new List<GalaxyOperation>();
        public List<GalaxyExpedition> Expeditions=new List<GalaxyExpedition>();
        public List<GalaxyReconReport> Recon=new List<GalaxyReconReport>();
        public List<GalaxyMarket> Markets=new List<GalaxyMarket>();
        public List<GalaxyAnchor> Anchors=new List<GalaxyAnchor>();
        public List<GalaxySiege> Sieges=new List<GalaxySiege>();
        public List<GalaxyArmisticeTerms> Armistices=new List<GalaxyArmisticeTerms>();
        public bool RegionalOpeningPlanned,OpeningRivalriesPlanned;
        public long Seed,OpeningPlayerIdentity;
        public bool AutoAdvance=true;
        public List<GalaxyFaction> Factions=new List<GalaxyFaction>();
        public List<GalaxyWorld> Worlds=new List<GalaxyWorld>();
        public List<int> Diplomacy=new List<int>();
        public List<GalaxyHeadquarters> Sites=new List<GalaxyHeadquarters>();
        public GalaxySpaceMap Space;
    }

    public sealed class GalaxyFaction
    {
        public string Tag,Name,Type;
        public long NativeId,Home,Credits;
        public int Profile,Power,Capital=-1,IndustryResearch,StarterScoutAirframe;
        public int DiplomacyGiftReady;
        public bool PowerAssigned,Player,Defeated,StarterScoutIssued;
        public Vector3D Headquarters;
    }

    public sealed class GalaxyHeadquarters
    {
        public int Owner,Cell,Level=1,UpgradeReady;
        public long World;
        public Vector3D Position;
        public bool Primary,Legacy,SpawnAuthorized,StarterCore;
        public long SpawnCost;
        internal GalaxyHeadquarters Copy(){return new GalaxyHeadquarters{Owner=Owner,Cell=Cell,World=World,
            Position=Position,Primary=Primary,Legacy=Legacy,SpawnAuthorized=SpawnAuthorized,StarterCore=StarterCore,SpawnCost=SpawnCost,Level=Level,UpgradeReady=UpgradeReady};}
    }

    public sealed class GalaxyWorld
    {
        public long Id;
        public string Name;
        public Vector3D Centre;
        public double Radius;
        public int[] Control,Influence,Deposits,MineSurveyRetry; // zero=unsurveyed; otherwise remaining ore + 1
        public bool OpeningPopulationSeeded,AtmosphericWings;
        internal GalaxyWorld Copy()
        {return new GalaxyWorld{Id=Id,Name=Name,Centre=Centre,Radius=Radius,Control=(int[])Control.Clone(),Deposits=Deposits==null?null:(int[])Deposits.Clone(),MineSurveyRetry=MineSurveyRetry==null?null:(int[])MineSurveyRetry.Clone(),Influence=Influence==null?null:(int[])Influence.Clone(),OpeningPopulationSeeded=OpeningPopulationSeeded,AtmosphericWings=AtmosphericWings};}
    }

    internal static class GalaxyCampaignRules
    {
        internal static double HeadquartersGap(GalaxyWorld world)
        {return Math.Max(8000,Math.Min(50000,world.Radius*(5.0/6)));}
        internal static readonly string[] Profiles={"Balanced","Expansion","Industry","Commerce","Defence","Recon"};
        internal static GalaxyWorld MakeWorld(long id,string name,Vector3D centre,double radius)
        {
            var w=new GalaxyWorld{Id=id,Name=name,Centre=centre,Radius=radius,Control=new int[TerritorialControl.Count]};
            for(int i=0;i<w.Control.Length;i++)w.Control[i]=-1;
            return w;
        }
        internal static GalaxyWorld Find(GalaxyCampaignSave s,long id)
        {return s.Worlds.Find(w=>w.Id==id);}

        internal static uint RandomKey(long seed,long a,long b,long c=0)
        {
            unchecked
            {
                ulong x=(ulong)seed+(ulong)a*0x9E3779B97F4A7C15UL+(ulong)b*0xC2B2AE3D27D4EB4FUL+(ulong)c*0x165667B19E3779F9UL;
                x^=x>>30;x*=0xBF58476D1CE4E5B9UL;x^=x>>27;x*=0x94D049BB133111EBUL;x^=x>>31;
                return (uint)(x^(x>>32));
            }
        }

        internal static bool SpecialEnemy(GalaxyFaction faction)
        {return string.Equals(faction.Tag,"FCTM",StringComparison.OrdinalIgnoreCase);}

        internal static List<GalaxyFaction> Roster(List<SystemCampaign.Actor> actors,long seed)
        {
            var sorted=new List<SystemCampaign.Actor>(actors);
            sorted.Sort((a,b)=>{int n=RandomKey(seed,a.Id,0).CompareTo(RandomKey(seed,b.Id,0));return n!=0?n:string.CompareOrdinal(a.Tag,b.Tag);});
            var tags=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ids=new HashSet<long>();
            var result=new List<GalaxyFaction>();
            foreach(var a in sorted)
            {
                if(string.IsNullOrEmpty(a.Tag)||a.Tag=="UNKN"||a.Tag=="SPID"||a.Tag=="WOLF"||tags.Contains(a.Tag)||ids.Contains(a.Id))continue;
                tags.Add(a.Tag);ids.Add(a.Id);
                result.Add(new GalaxyFaction{Tag=a.Tag,Name=a.Name,Type=a.Type,NativeId=a.Id,Credits=CampaignRules.StartingCredits,
                    Profile=(int)(RandomKey(seed,a.Id,885)%Profiles.Length)});
            }
            return result;
        }

        internal static int[] Neighbours(int cell)
        {
            int x=cell%TerritorialControl.Columns,y=cell/TerritorialControl.Columns,c=TerritorialControl.Columns;
            return new[]{y*c+(x+c-1)%c,y*c+(x+1)%c,y==0?-1:cell-c,
                y==TerritorialControl.Rows-1?-1:cell+c};
        }

        internal static double Distance(GalaxyWorld w,Vector3D p,Vector3D q)
        {
            var a=Vector3D.Normalize(p-w.Centre);var b=Vector3D.Normalize(q-w.Centre);
            return Math.Acos(Math.Max(-1,Math.Min(1,Vector3D.Dot(a,b))))*w.Radius;
        }

        // A ground starter in neutral territory needs local clearance, not
        // the strategic spacing we use to distribute NPC capitals.
        internal static double StarterCoreGap(GalaxyWorld world)
        {return Math.Max(4000,Math.Min(15000,world.Radius*.2));}

        internal static bool Separated(GalaxyCampaignSave state,GalaxyWorld world,Vector3D point,bool starterCore=false)
        {
            foreach(var existing in state.Sites)
                if(existing.World==world.Id&&Distance(world,existing.Position,point)<(starterCore?StarterCoreGap(world):HeadquartersGap(world))-1e-6)return false;
            return true;
        }

        internal static bool Place(GalaxyCampaignSave s,int slot,GalaxyWorld w,int cell,Vector3D point,bool primary=true,bool starterCore=false)
        {
            if(slot<0||slot>=s.Factions.Count||cell<0||cell>=TerritorialControl.Count||w.Control[cell]>=0&&w.Control[cell]!=slot||
                primary&&s.Factions[slot].Home!=0||!primary&&s.Factions[slot].Home==0)return false;
            var direction=point-w.Centre;
            double distance=direction.Length();
            bool within=distance>w.Radius*.5&&distance<w.Radius*1.6;
            if(!within||TerritorialControl.Region(direction/distance)!=cell||!Separated(s,w,point,starterCore))return false;
            foreach(var h in s.Sites)if(h.World==w.Id&&h.Cell==cell)return false;
            var f=s.Factions[slot];
            if(primary){f.Home=w.Id;f.Capital=cell;f.Headquarters=point;}
            w.Control[cell]=slot;
            s.Sites.Add(new GalaxyHeadquarters{Owner=slot,World=w.Id,Cell=cell,Position=point,Primary=primary,StarterCore=starterCore});
            return true;
        }

        internal static void Establish(GalaxyCampaignSave draft,int previousCount=0)
        {
            GalaxyOpeningDiplomacy.Establish(draft,previousCount);
            Validate(draft);
            draft.Space=GalaxySpaceControl.Update(draft,false);
        }

        internal static void Upgrade(GalaxyCampaignSave save)
        {
            if(save==null||save.Version!=1)return;
            save.Sites=new List<GalaxyHeadquarters>();
            for(int i=0;i<save.Factions.Count;i++)
            {
                var faction=save.Factions[i];
                if(faction.Home!=0)save.Sites.Add(new GalaxyHeadquarters{Owner=i,World=faction.Home,
                    Cell=faction.Capital,Position=faction.Headquarters,Primary=true,Legacy=true});
            }
            save.Version=2;
            Establish(save,save.Factions.Count);
        }

        internal static void Validate(GalaxyCampaignSave s)
        {
            if(s==null||s.Version!=2||s.Turn<0||s.Factions==null||s.Factions.Count==0||s.Sites==null||
                s.Worlds==null||s.Worlds.Count==0||s.Anchors==null||s.Sieges==null||s.Markets==null||s.Diplomacy==null||s.Diplomacy.Count!=(long)s.Factions.Count*s.Factions.Count)
                throw new InvalidOperationException("Invalid system campaign header.");
            var tags=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var natives=new HashSet<long>();
            var planets=new HashSet<long>();
            int n=s.Factions.Count;
            foreach(var w in s.Worlds)
            {
                if(w==null||w.Id==0||!planets.Add(w.Id)||!(w.Radius>0)||w.Control==null||w.Control.Length!=TerritorialControl.Count)
                    throw new InvalidOperationException("Invalid or duplicate campaign world.");
                if(w.Deposits!=null&&(w.Deposits.Length!=w.Control.Length||Array.Exists(w.Deposits,x=>x<0||x>541)))
                    throw new InvalidOperationException("Invalid sector mineral reserves.");
                if(w.MineSurveyRetry!=null&&(w.MineSurveyRetry.Length!=w.Control.Length||Array.Exists(w.MineSurveyRetry,x=>x<0)))
                    throw new InvalidOperationException("Invalid ore survey calendar.");
                foreach(int owner in w.Control)if(owner< -1||owner>=n)throw new InvalidOperationException("Invalid global territory owner.");
            }
            if(s.Winner< -1||s.Winner>=n)throw new InvalidOperationException("Invalid campaign winner.");
            var marketIds=new HashSet<long>();
            foreach(var m in s.Markets)
                if(m==null||m.Id==0||!marketIds.Add(m.Id)||m.Faction==0||m.Cell< -1||m.Cell>=TerritorialControl.Count||
                    m.Cell>=0&&!planets.Contains(m.World))throw new InvalidOperationException("Invalid native trade station.");
            var cores=new HashSet<long>();var locations=new HashSet<string>();
            foreach(var a in s.Anchors)
                if(a==null||a.Owner<0||a.Owner>=n||!planets.Contains(a.World)||a.Cell< -1||a.Cell>=TerritorialControl.Count||
                    !locations.Add(a.Owner+":"+a.World+":"+a.Cell)||a.Core!=0&&!cores.Add(a.Core))
                    throw new InvalidOperationException("Invalid campaign Core or orbital relay.");
            locations.Clear();
            foreach(var siege in s.Sieges)
                if(siege==null||siege.Attacker<0||siege.Attacker>=n||siege.Defender<0||siege.Defender>=n||
                    siege.Attacker==siege.Defender||!planets.Contains(siege.World)||siege.Cell<0||siege.Cell>=TerritorialControl.Count||
                    !locations.Add(siege.World+":"+siege.Cell)||siege.Updated>s.Turn||siege.Progress<1)
                    throw new InvalidOperationException("Invalid saved capture.");
                        if(s.Recon==null)throw new InvalidOperationException("Missing recon reports.");
            var surveyKeys=new HashSet<string>();
            foreach(var r in s.Recon)
                if(r==null||r.Owner<0||r.Owner>=s.Factions.Count||Find(s,r.World)==null||r.Cell<0||r.Cell>=TerritorialControl.Count||
                    r.Scout<=0||r.Turn<0||r.Turn>s.Turn||r.Expires<r.Turn||r.Occupier< -1||r.Occupier>=s.Factions.Count||
                    r.Facilities<0||r.Units<0||!surveyKeys.Add(r.World+"/"+r.Owner+"/"+r.Cell))
                    throw new InvalidOperationException("Invalid scout observation.");
            GalaxyOperations.Validate(s);
            GalaxyExpeditions.Validate(s);
            GalaxyArmistice.Validate(s);
            if(s.GroundRules)foreach(var w in s.Worlds)
            {
                if(w.Influence==null||w.Influence.Length!=w.Control.Length)throw new InvalidOperationException("Missing influence layer.");
                for(int i=0;i<w.Control.Length;i++)
                    if(w.Influence[i]<-1||w.Influence[i]>=n||w.Control[i]>=0&&!GalaxyGroundControl.Building(s,w,i,w.Control[i]))
                        throw new InvalidOperationException("Surface control without a ground site.");
            }
            var primary=new bool[n];
            for(int i=0;i<s.Sites.Count;i++)
            {
                var h=s.Sites[i];var w=Find(s,h.World);
                if(w==null||h.Owner<0||h.Owner>=n||h.Cell<0||h.Cell>=TerritorialControl.Count||w.Control[h.Cell]!=h.Owner)
                    throw new InvalidOperationException("Campaign HQ and ownership disagree.");
                var offset=h.Position-w.Centre;double mag=offset.Length();
                if(!(mag>w.Radius*.5&&mag<w.Radius*1.6)||TerritorialControl.Region(offset/mag)!=h.Cell)
                    throw new InvalidOperationException("Invalid campaign HQ surface position.");
                if(h.Primary)
                {
                    var f=s.Factions[h.Owner];
                    if(primary[h.Owner]||f.Home!=h.World||f.Capital!=h.Cell||Vector3D.DistanceSquared(f.Headquarters,h.Position)>1e-6)
                        throw new InvalidOperationException("Inconsistent primary HQ.");
                    primary[h.Owner]=true;
                }
                for(int j=0;j<i;j++)
                {
                    var old=s.Sites[j];
                    if(old.World==h.World&&(old.Cell==h.Cell||!(old.Legacy&&h.Legacy)&&Distance(w,old.Position,h.Position)<(old.StarterCore||h.StarterCore?StarterCoreGap(w):HeadquartersGap(w))-1e-6))
                        throw new InvalidOperationException("Overlapping campaign headquarters.");
                }
            }
            for(int i=0;i<n;i++)
            {
                var f=s.Factions[i];
                if(f==null||string.IsNullOrEmpty(f.Tag)||string.IsNullOrEmpty(f.Name)||!tags.Add(f.Tag)||
                    f.NativeId!=0&&!natives.Add(f.NativeId)||f.Profile<0||f.Profile>=Profiles.Length||f.Power<0||f.Power>GalaxyOpeningPower.Special||
                    f.Home!=0&&!primary[i]||f.Home==0&&f.Capital!=-1)
                    throw new InvalidOperationException("Invalid or duplicate participant.");
                for(int j=0;j<n;j++)
                {
                    int d=s.Diplomacy[i*n+j];
                    if(d!=s.Diplomacy[j*n+i]||d< -1||d>1||i==j&&d!=0)
                        throw new InvalidOperationException("Invalid system diplomacy.");
                }
            }
        }

        internal static GalaxyCampaignSave Copy(GalaxyCampaignSave before)
        {
            var next=new GalaxyCampaignSave{Seed=before.Seed,Turn=before.Turn,AutoAdvance=before.AutoAdvance,
                Diplomacy=before.PlayEnabled?new List<int>(before.Diplomacy):before.Diplomacy,RegionalOpeningPlanned=before.RegionalOpeningPlanned,Space=before.Space,
                PlayEnabled=before.PlayEnabled,Winner=before.Winner,SpawnPolicyMigrated=before.SpawnPolicyMigrated,
                OpeningRivalriesPlanned=before.OpeningRivalriesPlanned,OpeningPlayerIdentity=before.OpeningPlayerIdentity,
                OpeningPlayerRoster=before.OpeningPlayerRoster,
                OperationsInitialized=before.OperationsInitialized,GroundRules=before.GroundRules,NpcExpeditionsEnabled=before.NpcExpeditionsEnabled,NativeNpcLaunch=before.NativeNpcLaunch,NextOperation=before.NextOperation,Sites=new List<GalaxyHeadquarters>()};
            foreach(var h in before.Sites)next.Sites.Add(before.PlayEnabled?h.Copy():h);
            foreach(var a in before.Anchors)next.Anchors.Add(a.Copy());
            foreach(var z in before.Sieges)next.Sieges.Add(z.Copy());
            if(before.Armistices!=null)foreach(var x in before.Armistices)next.Armistices.Add(x.Copy());
            foreach(var a in before.Operations)next.Operations.Add(a.Copy());
            GalaxyExpeditions.Copy(before,next);
            if(before.Recon!=null)foreach(var a in before.Recon)next.Recon.Add(a.Copy());
            foreach(var m in before.Markets)next.Markets.Add(m.Copy());
            foreach(var f in before.Factions)next.Factions.Add(new GalaxyFaction{Tag=f.Tag,Name=f.Name,Type=f.Type,
                NativeId=f.NativeId,Home=f.Home,Credits=f.Credits,Profile=f.Profile,Power=f.Power,IndustryResearch=f.IndustryResearch,PowerAssigned=f.PowerAssigned,Player=f.Player,Defeated=f.Defeated,StarterScoutIssued=f.StarterScoutIssued,StarterScoutAirframe=f.StarterScoutAirframe,DiplomacyGiftReady=f.DiplomacyGiftReady,
                Capital=f.Capital,Headquarters=f.Headquarters});
            foreach(var w in before.Worlds)next.Worlds.Add(w.Copy());
            return next;
        }

        // Opening expansion only: land and economics are global, but sieges,
        // orbital movement and faction elimination belong to the next stages.
        internal static GalaxyCampaignSave Advance(GalaxyCampaignSave before,Func<long,int,int,bool> physical=null,Func<long,int,int,bool> localSite=null,Func<long,bool> liveScout=null,Action<string> audit=null,Func<long,bool> localVoyage=null)
        {
            var next=Copy(before);if(next.Winner>=0)return next;
            next.Turn=checked(before.Turn+1);
            GalaxyArmistice.Advance(next);
            if(next.PlayEnabled)
            {
                // Missing native colony capability pauses new offworld claims; it never falls back to instant ownership.
                GalaxyFronts.Relays(next);
            }
            int n=next.Factions.Count;
            for(int j=0;j<n;j++)
            {
                int slot=(j+next.Turn)%n;
                var f=next.Factions[slot];if(f.Defeated)continue;
                int best=-1;GalaxyWorld target=null;uint rank=0;int owned=0;
                foreach(var w in next.Worlds)
                {
                    for(int cell=0;cell<w.Control.Length;cell++)
                    {
                        if(w.Control[cell]==slot){owned++;continue;}
                        if(w.Control[cell]>=0)continue;
                        bool adjacent=false;
                        foreach(int neighbour in Neighbours(cell))
                            if(neighbour>=0&&w.Control[neighbour]==slot){adjacent=true;break;}
                        if(!adjacent||f.Player||next.PlayEnabled&&!GalaxyFronts.Supplied(next,slot,w,cell)||next.GroundRules&&!GalaxyGroundControl.CanBuild(next,w,cell,slot))continue;
                        uint r=RandomKey(next.Seed,w.Id,cell,slot+next.Turn*37L);
                        if(target==null||r>rank){rank=r;target=w;best=cell;}
                    }
                }
                int headquarters=0,commandUpkeep=0;
                foreach(var h in next.Sites)if(h.Owner==slot){headquarters++;commandUpkeep+=1000*Math.Max(0,h.Level-1);}
                f.Credits+=Math.Max(0,GalaxyOperations.TreasuryIncome(owned,headquarters)-commandUpkeep);
                int cadence=f.Profile==1?3:f.Profile==4?5:4;
                if((slot+next.Turn)%cadence!=0||target==null||f.Credits<20000)continue;
                if(next.GroundRules)GalaxyGroundControl.BuildOutpost(next,target,best,slot);
                else {target.Control[best]=slot;f.Credits-=20000;}
            }
            if(next.PlayEnabled){GalaxyFronts.Advance(next,physical,localSite,audit);GalaxyOperations.Advance(next,liveScout,audit);GalaxyExpeditions.Advance(next,audit,localVoyage);}
            if(next.SpawnPolicyMigrated)GalaxyProcurement.Authorize(next,false);
            if(next.GroundRules)GalaxyGroundControl.Reconcile(next);
            next.Space=GalaxySpaceControl.Update(next,true);
            return next;
        }

        // Adapter for the shared border classifier only; no local clock, AI or
        // competing save, and global slots map to the same colours everywhere.
        internal static CampaignState Cartography(GalaxyCampaignSave state,GalaxyWorld world)
        {
            var atlas=new CampaignState(state.Turn,world.Id,world.Radius);
            Array.Copy(world.Control,atlas.Control,atlas.Control.Length);
            return atlas;
        }
    }
}

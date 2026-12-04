using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed class FactionRegistry
    {
        private long localIdentity;
        private readonly Dictionary<long, Entry> entries = new Dictionary<long, Entry>();
        public int HostileCount { get; private set; }
        public int FriendlyCount { get; private set; }
        public int NeutralCount { get; private set; }
        public int Count { get { return entries.Count; } }

        internal sealed class Entry
        {
            public long Id;
            public string Tag, Name, Type;
            public Relation Relation;
            public int Reputation;
            public bool Npc, NpcOnly;
            public long Founder;
        }

        public void Refresh(long player)
        {
            localIdentity = player;
            entries.Clear(); HostileCount = FriendlyCount = NeutralCount = 0;
            var factions = MyAPIGateway.Session.Factions;
            foreach (var f in factions.Factions.Values)
            {
                if (f == null) continue;
                Relation relation = f.IsMember(player) ? Relation.Player :
                    f.IsEnemy(player) ? Relation.Hostile :
                    f.IsFriendly(player) ? Relation.Friendly : Relation.Neutral;
                var entry = new Entry { Id = f.FactionId, Tag = f.Tag, Name = f.Name,
                    Npc = f.IsEveryoneNpc() && f.FounderId != 0, NpcOnly=f.IsEveryoneNpc(), Founder=f.FounderId, Type=f.FactionType.ToString(), Relation = relation,
                    Reputation = factions.GetReputationBetweenPlayerAndFaction(player, f.FactionId) };
                entries[entry.Id] = entry;
                if (!entry.Npc) continue;
                if (relation == Relation.Hostile) HostileCount++;
                if (relation == Relation.Friendly) FriendlyCount++;
                if (relation == Relation.Neutral) NeutralCount++;
            }
        }

        internal void AddSystemActors(Dictionary<string,SystemCampaign.Actor> actors)
        {
            foreach(var e in entries.Values)
            {
                if(!StarterEligible(e)||string.IsNullOrEmpty(e.Tag))continue;
                SystemCampaign.Actor known;
                string type=actors.TryGetValue(e.Tag,out known)&&e.Type=="None"?known.Type:e.Type;
                actors[e.Tag]=new SystemCampaign.Actor(e.Tag,e.Name,GalaxyOpeningPopulation.NativeType(e.Tag,type),e.Id);
            }
        }

        internal bool EnsureConquestFactions(HashSet<string> attempted,Action<string> log)
        {
            bool requested=false;
            var factions=MyAPIGateway.Session.Factions;
            foreach(var charter in GalaxyOpeningPopulation.Charters)
            {
                if(factions.TryGetFactionByTag(charter.Tag)!=null||!attempted.Add(charter.Tag))continue;
                try
                {
                    factions.CreateNPCFaction(charter.Tag,charter.Name,charter.Description,"");
                    requested=true;log("GALAXY CHARTER REGISTERING "+charter.Tag+" "+charter.Name);
                }
                catch(Exception e){log("GALAXY CHARTER FAILED "+charter.Tag+" "+e.Message);}
            }
            return requested;
        }

        internal Relation PlayerRelation(GalaxyFaction actor)
        {
            Entry e;
            return entries.TryGetValue(actor.NativeId,out e)&&StarterEligible(e)?e.Relation:Relation.Missing;
        }

        internal int PlayerReputation(GalaxyFaction actor)
        {
            Entry e;return entries.TryGetValue(actor.NativeId,out e)?e.Reputation:0;
        }

        private bool CanSeedPlayerHostility(GalaxyFaction actor,long identity)
        {
            var f=MyAPIGateway.Session.Factions;
            var npc=f.TryGetFactionById(actor.NativeId);
            return npc!=null&&npc.IsEveryoneNpc()&&!npc.IsMember(identity)&&!npc.IsEnemy(identity)&&
                !npc.IsFriendly(identity)&&f.GetReputationBetweenPlayerAndFaction(identity,actor.NativeId)==0;
        }

        internal bool SeedPlayerHostility(GalaxyFaction actor,long identity)
        {
            if(!CanSeedPlayerHostility(actor,identity))return false;
            var f=MyAPIGateway.Session.Factions;
            f.SetReputationBetweenPlayerAndFaction(identity,actor.NativeId,GalaxyOpeningDiplomacy.OpeningReputation);
            var npc=f.TryGetFactionById(actor.NativeId);
            return npc!=null&&npc.IsEnemy(identity);
        }

        public Relation Relationship(TerritoryRecord record)
        {
            Entry f;
            if (record.CapturedBy != 0)
            {
                if (record.CapturedFaction != 0)
                    return entries.TryGetValue(record.CapturedFaction, out f) ? f.Relation : Relation.Missing;
                return record.CapturedBy == localIdentity ? Relation.Player : Relation.Neutral;
            }
            if (record.FactionId == 0) return Relation.Unassigned;
            return entries.TryGetValue(record.FactionId, out f) ? f.Relation : Relation.Missing;
        }

        public string Label(TerritoryRecord record)
        {
            Entry f;
            if (record.CapturedBy != 0)
                return record.CapturedFaction != 0 && entries.TryGetValue(record.CapturedFaction, out f) ?
                    f.Tag + " - " + f.Name : record.CapturedTag;
            return entries.TryGetValue(record.FactionId, out f) ? f.Tag + " - " + f.Name :
                record.FactionId == 0 ? "Unassigned" : record.AssignedTag + " (missing)";
        }

        private List<Entry> Candidates(Relation relation)
        {
            var result = new List<Entry>();
            foreach (var f in entries.Values)
                if (f.Npc && f.Relation == relation) result.Add(f);
            result.Sort((a, b) => {
                int cmp = relation == Relation.Hostile ? a.Reputation.CompareTo(b.Reputation) : b.Reputation.CompareTo(a.Reputation);
                return cmp != 0 ? cmp : a.Id.CompareTo(b.Id);
            });
            return result;
        }

        public void Assign(List<TerritoryRecord> records, SphericalTerritories geometry)
        {
            var hostile = Candidates(Relation.Hostile);
            var friendly = Candidates(Relation.Friendly);
            var neutral = Candidates(Relation.Neutral);
            var used = new bool[records.Count];
            Entry major = hostile.Count > 0 ? hostile[0] : null;
            Entry minor = hostile.Count > 1 ? hostile[1] : major;
            PlaceGroup(records, geometry, used, major, 3, true);
            PlaceGroup(records, geometry, used, minor, 2, major != null && minor == major);
            PlaceGroup(records, geometry, used, friendly.Count > 0 ? friendly[0] : neutral.Count > 0 ? neutral[0] : null, 2, false);
            PlaceGroup(records, geometry, used, neutral.Count > 0 ? neutral[neutral.Count - 1] : friendly.Count > 0 ? friendly[friendly.Count - 1] : null, 1, false);
        }

        // No diplomatic quotas; reserve at most one starter HQ per eligible native faction.
        public bool AssignStarter(List<TerritoryRecord> records, Action<string> log)
        {
            var candidates=new List<Entry>();var used=new HashSet<long>();
            foreach(var r in records)if(r.FactionId!=0)used.Add(r.FactionId);
            foreach(var f in entries.Values)
                if(StarterEligible(f)&&!used.Contains(f.Id))candidates.Add(f);
            candidates.Sort((a,b)=>{int c=StarterPriority(a).CompareTo(StarterPriority(b));if(c!=0)return c;c=string.CompareOrdinal(a.Tag,b.Tag);return c!=0?c:a.Id.CompareTo(b.Id);});
            bool changed=false;
            foreach(var r in records)
            {
                if(r.FactionId!=0||candidates.Count==0)continue;
                Entry f=candidates[0];candidates.RemoveAt(0);
                r.FactionId=f.Id;r.AssignedTag=f.Tag;changed=true;
                log("STARTER ASSIGNED "+f.Tag+" | "+f.Name+" | "+f.Type+" | slot="+r.Id);
            }
            return changed;
        }
        private static bool StarterEligible(Entry e){return StarterExclusion(e)==null;}
        private static string StarterExclusion(Entry e)
        {
            if(e.Tag=="SPID"||e.Tag=="WOLF"||e.Tag=="UNKN")return "nonterritorial faction";
            if(!e.NpcOnly)return "human or mixed membership";
            if(e.Founder==0)return "no native founder for grid ownership";
            return null;
        }
        private static int StarterPriority(Entry e){return e.Tag=="SPRT"?0:e.Tag=="FCTM"?1:2;}
        public string StarterInventory(List<TerritoryRecord> records)
        {
            var lines=new List<string>();var assigned=new HashSet<long>();
            foreach(var r in records)if(r.FactionId!=0)assigned.Add(r.FactionId);
            foreach(var e in entries.Values)
                lines.Add(e.Tag+" | "+e.Name+" | "+e.Type+" | "+(assigned.Contains(e.Id)?"participating":!StarterEligible(e)?"excluded ("+StarterExclusion(e)+")":"eligible / waiting for slot"));
            lines.Sort(StringComparer.Ordinal);return string.Join("\n",lines);
        }
        private static readonly Color[] StarterPalette={new Color(243,100,86),new Color(110,174,255),new Color(101,221,134),new Color(247,195,74),new Color(195,133,250),new Color(61,218,213),new Color(244,146,65),new Color(242,125,183),new Color(160,220,75),new Color(143,152,248),new Color(223,216,119),new Color(104,199,166)};
        private static readonly string[] StablePaletteTags={"SPRT","FCTM","DVSR","GCEG","ISMC","RLIF","RTMU","SMCM","SOCM","SPHI","TFHI","UVEX"};
        public Color StarterColor(TerritoryRecord r)
        {
            int index=Array.IndexOf(StablePaletteTags,r.AssignedTag);
            if(index>=0)return StarterPalette[index];
            if(r.AssignedTag=="FSTC")return new Color(238,237,175);
            if(r.AssignedTag=="REAV")return new Color(239,98,152);
            if(r.AssignedTag=="MCRN")return new Color(245,179,128);
            if(string.IsNullOrEmpty(r.AssignedTag))return StarterPalette[(r.Id-1)%StarterPalette.Length];
            uint hash=2166136261;
            foreach(char c in r.AssignedTag)hash=unchecked((hash^char.ToUpperInvariant(c))*16777619);
            return StarterPalette[(int)(hash%(uint)StarterPalette.Length)];
        }
        public string Details(TerritoryRecord r)
        {Entry f;return entries.TryGetValue(r.FactionId,out f)?f.Type+" | reputation "+f.Reputation:"Native faction unavailable";}

        private static void PlaceGroup(List<TerritoryRecord> records, SphericalTerritories geometry,
            bool[] used, Entry faction, int count, bool primary)
        {
            var group = new List<int>();
            if (faction != null)
                for (int i = 0; i < records.Count; i++)
                    if (used[i] && records[i].FactionId == faction.Id) group.Add(i);
            for (int n = 0; n < count; n++)
            {
                int best = -1;
                double bestScore = double.NegativeInfinity;
                for (int i = 0; i < used.Length; i++)
                {
                    if (used[i]) continue;
                    double score = group.Count == 0 ? 0 : -2;
                    foreach (int j in group) score = Math.Max(score, Vector3D.Dot(geometry.Seed(i), geometry.Seed(j)));
                    if (best < 0 || score > bestScore) { best = i; bestScore = score; }
                }
                if (best < 0) throw new InvalidOperationException("Assignment exhausted territories.");
                used[best] = true; group.Add(best);
                var r = records[best];
                if (faction == null) continue;
                r.FactionId = faction.Id; r.AssignedTag = faction.Tag; r.PrimaryEnemy = primary;
            }
        }

        public string Shortfall()
        {
            var notes = new List<string>();
            if (HostileCount == 0) notes.Add("no hostile NPC faction");
            else if (HostileCount == 1) notes.Add("only one hostile NPC faction");
            if (FriendlyCount == 0) notes.Add("no friendly NPC faction; peaceful slots use neutral if available");
            if (NeutralCount == 0) notes.Add("no neutral NPC faction");
            return notes.Count == 0 ? "Faction pool available" : string.Join("; ", notes);
        }

        public static Color PoliticalColor(Relation relation)
        {
            switch (relation)
            {
                case Relation.Hostile: return new Color(255, 40, 40);
                case Relation.Friendly: return new Color(35, 255, 95);
                case Relation.Neutral: return new Color(30, 235, 255);
                case Relation.Player: return new Color(70, 125, 255);
                default: return new Color(185, 190, 200);
            }
        }
    }
}

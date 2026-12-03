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
            public string Tag, Name;
            public Relation Relation;
            public int Reputation;
            public bool Npc;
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
                    Npc = f.IsEveryoneNpc() && f.FounderId != 0, Relation = relation,
                    Reputation = factions.GetReputationBetweenPlayerAndFaction(player, f.FactionId) };
                entries[entry.Id] = entry;
                if (!entry.Npc) continue;
                if (relation == Relation.Hostile) HostileCount++;
                if (relation == Relation.Friendly) FriendlyCount++;
                if (relation == Relation.Neutral) NeutralCount++;
            }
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

using System;

namespace Conquest
{
    // Campaign-level victory is independent of grid streaming and current diplomacy.
    internal sealed class CampaignVictory
    {
        private readonly CampaignData data;
        private readonly FactionRegistry factions;
        public int Objectives { get; private set; }
        public int Secured { get; private set; }
        public int Hostile { get; private set; }
        public int Unassigned { get; private set; }
        public int Controlled { get; private set; }
        public int Missing { get; private set; }

        public CampaignVictory(CampaignData data, FactionRegistry factions)
        { this.data = data; this.factions = factions; }

        // Called after faction refresh and capture ownership verification on the game thread.
        // Returns true only for the durable transition into victory.
        public bool Evaluate()
        {
            bool changed = !data.VictoryObjectivesInitialized;
            data.VictoryObjectivesInitialized = true;
            Objectives = Secured = Hostile = Unassigned = Controlled = Missing = 0;
            string winner = "";
            foreach (var r in data.Territories)
            {
                Relation relation = factions.Relationship(r);
                // Old saves lack initial objective flags. Captures and the existing enemy
                // designations are durable evidence; current hostility adds new objectives.
                if (!data.VictoryAchieved && !r.VictoryObjective && r.FactionId != 0 &&
                    (r.CapturedBy != 0 || r.PrimaryEnemy || r.StrategicHeadquarters || relation == Relation.Hostile))
                { r.VictoryObjective = true; changed = true; }
                if (relation == Relation.Hostile) Hostile++;
                if (relation == Relation.Unassigned) Unassigned++;
                if (relation == Relation.Missing) Missing++;
                if (relation == Relation.Player) Controlled++;
                if (!r.VictoryObjective) continue;
                Objectives++;
                if (r.CapturedBy != 0 && r.CapturePendingBy == 0 && relation == Relation.Player)
                {
                    Secured++;
                    if (string.IsNullOrEmpty(winner)) winner = factions.Label(r);
                }
            }
            bool won = !data.VictoryAchieved && Objectives > 0 && Secured == Objectives &&
                Hostile == 0 && Missing == 0;
            if (won)
            {
                data.VictoryAchieved = true;
                data.VictoryObjectiveCount = Objectives;
                data.VictoryControlledCount = Controlled;
                data.VictoryUnassignedCount = Unassigned;
                data.VictoryWinner = string.IsNullOrEmpty(winner) ? "PLAYER" : winner;
                changed = true;
            }
            if (changed) CampaignStorage.Save(data);
            return won;
        }
    }
}

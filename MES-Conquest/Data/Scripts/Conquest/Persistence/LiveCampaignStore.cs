using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRageMath;

namespace Conquest
{
    // Store an immutable scenario and committed tick count. Replay uses the same
    // deterministic transition as the forecast, without ever restoring a grid.
    public sealed class LiveCampaignJournal
    {
        public int Version=1,Round;
        public long Planet,DecisionSeed;
        public List<LiveCampaignParticipant> Participants=new List<LiveCampaignParticipant>();
        public List<int> Relations=new List<int>();
    }

    public sealed class LiveCampaignParticipant
    {
        public long Faction;
        public int Slot;
        public string Name,Tag,Type;
        public Vector3D Direction,Headquarters;
    }

    internal static class LiveCampaignStore
    {
        private const string Key="MES_CONQUEST_LIVE_V1";
        public static LiveCampaignJournal Read(CampaignData data)
        {
            string xml;
            if(!MyAPIGateway.Utilities.GetVariable<string>(Key,out xml))return null;
            var journal=MyAPIGateway.Utilities.SerializeFromXML<LiveCampaignJournal>(xml);
            if(journal==null)throw new InvalidOperationException("Empty live campaign journal.");
            Validate(journal,data);
            return journal;
        }

        public static void Validate(LiveCampaignJournal journal,CampaignData data)
        {
            int n=journal.Participants==null?0:journal.Participants.Count;
            if(journal.Version!=1||journal.Planet!=data.PlanetId||n<2||n>data.Territories.Count||
                journal.Relations==null||journal.Relations.Count!=n*n||journal.Round<0||journal.Round>CampaignRules.MaxHistoryHours)
                throw new InvalidOperationException("Live journal belongs to another world, or its format is unsupported.");
            var slots=new HashSet<int>();var ids=new HashSet<long>();
            foreach(var entry in journal.Participants)
                if(entry==null||entry.Slot<0||entry.Slot>=data.Territories.Count||!slots.Add(entry.Slot)||
                    entry.Faction==0||!ids.Add(entry.Faction)||data.Territories[entry.Slot].FactionId!=entry.Faction||
                    string.IsNullOrEmpty(entry.Tag)||string.IsNullOrEmpty(entry.Type)||
                    !(Math.Abs(entry.Direction.LengthSquared()-1)<1e-6)||
                    !(Vector3D.DistanceSquared(entry.Headquarters,data.Territories[entry.Slot].Headquarters())<25))
                    throw new InvalidOperationException("Live campaign HQ or faction does not match the saved roster.");
            for(int i=0;i<n;i++)for(int j=0;j<n;j++)
                if(Math.Abs(journal.Relations[i*n+j])>1||journal.Relations[i*n+j]!=journal.Relations[j*n+i])
                    throw new InvalidOperationException("Invalid live diplomacy baseline.");
        }

        public static void Write(LiveCampaignJournal journal)
        {MyAPIGateway.Utilities.SetVariable<string>(Key,MyAPIGateway.Utilities.SerializeToXML(journal));}

        public static CampaignState Initial(LiveCampaignJournal journal,CampaignData data)
        {
            Validate(journal,data);
            var initial=new CampaignState(0,journal.Planet,data.Radius,decisionSeed:journal.DecisionSeed);
            foreach(var row in journal.Participants)
            {
                var d=row.Direction;var axis=Math.Abs(d.Y)<.9?Vector3D.Up:Vector3D.Right;
                var u=Vector3D.Normalize(Vector3D.Cross(d,axis));
                var c=new CampaignColony{PlanetRadius=data.Radius,Slot=row.Slot,Id=row.Faction,Tag=row.Tag,Name=row.Name,
                    Type=row.Type,Centre=d,U=u,V=Vector3D.Cross(d,u),Holding=ForecastFrontier.Starter(d,data.Radius),
                    CapitalId=initial.NextAssetId,Doctrine=new FactionDoctrine(row.Type,row.Tag,row.Faction,journal.Planet)};
                c.Assets.Add(new Installation(initial.NextAssetId++,c.Id,InstallationKind.Headquarters,d,row.Headquarters,1,1,0,0,0));
                initial.Colonies.Add(c);
                TreasuryLedger.Post(initial,c,CampaignTransactionKind.OpeningGrant,CampaignRules.StartingCredits);
            }
            int n=initial.Colonies.Count;
            initial.Relations=new int[n,n];initial.TruceUntil=new int[n,n];initial.WarIds=new long[n,n];initial.Grievances=new BorderGrievance[n,n];
            for(int i=0;i<n;i++)for(int j=0;j<n;j++)initial.Relations[i,j]=journal.Relations[i*n+j];
            TreasuryLedger.Validate(null,initial);initial.Record(CampaignEventKind.Initialized,count:n);TerritorialControl.Initialize(initial);
            return initial;
        }
    }
}

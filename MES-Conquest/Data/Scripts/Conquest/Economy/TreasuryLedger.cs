using System;
using System.Collections.Generic;

namespace Conquest
{
    internal enum CampaignTransactionKind { OpeningGrant, Income, Upkeep, InstallationConstruction, InstallationUpgrade, Salvage, ScoutConstruction, FormationRecruitment, WarMobilization, ExpeditionSupply, InstallationRepair, ScoutRepair, Prospecting, Freight, TradePurchase, TradeSale, FormationRefit, FacilityService }
    internal sealed class CampaignTransaction
    {
        public readonly string Id;
        public readonly long ActorId,Delta,Before,After;
        public readonly CampaignTransactionKind Kind;
        public CampaignTransaction(string id,long actor,CampaignTransactionKind kind,long delta,long before,long after)
        {Id=id;ActorId=actor;Kind=kind;Delta=delta;Before=before;After=after;}
        public string AuditLine(){return "id="+Id+" actor="+ActorId+" kind="+Kind+" delta="+Delta+" before="+Before+" after="+After;}
    }

    // All treasury changes enter here. Installation transactions include the stable asset ID.
    internal static class TreasuryLedger
    {
        public static string TransactionId(int hour,long actor,CampaignTransactionKind kind,long subject=0)
        {return hour+":"+actor+":"+kind+(subject==0?"":":"+subject);}
        public static void Post(CampaignState state,CampaignColony colony,CampaignTransactionKind kind,long delta,long subject=0)
        {
            string id=TransactionId(state.Hour,colony.Id,kind,subject);
            foreach(var t in state.Transactions)if(t.Id==id)throw new InvalidOperationException("Duplicate treasury transaction "+id);
            long before=colony.Credits,after=checked(before+delta);
            if(after<0)throw new InvalidOperationException("Insufficient funds "+id);
            state.Transactions.Add(new CampaignTransaction(id,colony.Id,kind,delta,before,after));
            colony.Credits=after;
        }
        public static void Validate(CampaignState before,CampaignState after)
        {
            var balances=new Dictionary<long,long>();
            foreach(var c in after.Colonies)balances.Add(c.Id,0);
            if(before!=null)foreach(var c in before.Colonies)balances[c.Id]=c.Credits;
            var ids=new HashSet<string>();
            foreach(var t in after.Transactions)
            {
                if(!ids.Add(t.Id)||!balances.ContainsKey(t.ActorId)||balances[t.ActorId]!=t.Before||
                    checked(t.Before+t.Delta)!=t.After||t.After<0)
                    throw new InvalidOperationException("Invalid treasury journal "+t.Id);
                balances[t.ActorId]=t.After;
            }
            foreach(var c in after.Colonies)if(balances[c.Id]!=c.Credits)
                throw new InvalidOperationException("Treasury reconciliation failed "+c.Tag);
        }
    }
}

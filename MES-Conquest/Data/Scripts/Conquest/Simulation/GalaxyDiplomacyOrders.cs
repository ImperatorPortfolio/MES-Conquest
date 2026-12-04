using System;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;

namespace Conquest
{
    internal sealed partial class GalaxyCampaignRuntime
    {
        private const long DiplomacyGiftCost=60000;
        private const int DiplomacyGiftGain=100,DiplomacyGiftCap=600,DiplomacyGiftInterval=6;

        // Native player-to-NPC reputation, not a bilateral alliance or a
        // faction treaty. The campaign already follows the host's reputation.
        private void DiplomacyOrders(string[] args)
        {
            if(args.Length<3||args.Length>4||args.Length==4&&
                !string.Equals(args[3],"gift",StringComparison.OrdinalIgnoreCase))
            {
                say("Use /cq diplomacy TAG to inspect relations, or /cq diplomacy TAG gift for a 60,000 SC goodwill gift.");
                return;
            }

            var session=MyAPIGateway.Session;
            var player=session==null?null:session.Player;
            if(State==null||session==null||session.Factions==null||player==null)
            {say("Diplomacy needs an active campaign and a player character.");return;}

            int opponent=State.Factions.FindIndex(x=>string.Equals(x.Tag,args[2],StringComparison.OrdinalIgnoreCase));
            if(opponent<0){say("No campaign faction with that tag.");return;}
            var actor=State.Factions[opponent];
            if(GalaxyCampaignRules.SpecialEnemy(actor)){say(actor.Tag+" is hostile and does not accept gifts.");return;}
            var native=session.Factions;
            var npc=native.TryGetFactionById(actor.NativeId);
            if(actor.Player||actor.Defeated||npc==null||!npc.IsEveryoneNpc())
            {say("Only active NPC campaign factions use this diplomacy channel.");return;}

            long identity=player.IdentityId;
            int before=native.GetReputationBetweenPlayerAndFaction(identity,actor.NativeId);
            int relation=NativeRelation(actor,identity);
            if(args.Length==3)
            {
                say(actor.Tag+" | "+DiplomacyLabel(relation)+" | Your native reputation: "+before+
                    " | Gift: 60,000 campaign SC, up to +100 reputation (cap +600).");
                return;
            }

            int owner=ReconOwner();
            if(!ReconCanOrder(owner)||State.Factions[owner].Defeated)
            {say("Goodwill gifts require an active player faction and the campaign host.");return;}
            var mine=native.TryGetPlayerFaction(identity);
            if(mine==null||mine.FactionId==actor.NativeId||mine.FounderId!=identity)
            {say("Only your faction's founder can spend its campaign treasury on gifts.");return;}
            var patron=State.Factions[owner];
            if(State.Turn<patron.DiplomacyGiftReady)
            {say("Another gift can be sent in "+(patron.DiplomacyGiftReady-State.Turn)+" rounds.");return;}
            if(before>=DiplomacyGiftCap)
            {say(actor.Tag+" already has the maximum reputation this gift can grant. No charge.");return;}
            if(!GalaxyOperations.CanPay(patron,DiplomacyGiftCost))
            {say("The gift needs 60,000 campaign SC above your faction's operating reserve.");return;}
            if(actor.Credits>long.MaxValue-DiplomacyGiftCost||State.Turn>int.MaxValue-DiplomacyGiftInterval)
            {say("This campaign cannot record the gift. No charge.");return;}

            var next=GalaxyCampaignRules.Copy(State);
            int requested=Math.Min(DiplomacyGiftCap,before+DiplomacyGiftGain);
            int applied=before;
            try
            {
                native.SetReputationBetweenPlayerAndFaction(identity,actor.NativeId,requested);
                applied=native.GetReputationBetweenPlayerAndFaction(identity,actor.NativeId);
                if(applied<=before||applied>requested)
                {
                    if(applied!=before)native.SetReputationBetweenPlayerAndFaction(identity,actor.NativeId,before);
                    say("The game did not accept the goodwill increase. No charge.");return;
                }
                next.Factions[owner].Credits-=DiplomacyGiftCost;
                next.Factions[opponent].Credits+=DiplomacyGiftCost;
                next.Factions[owner].DiplomacyGiftReady=next.Turn+DiplomacyGiftInterval;
                relation=NativeRelation(actor,identity);
                int n=next.Factions.Count;
                next.Diplomacy[owner*n+opponent]=next.Diplomacy[opponent*n+owner]=relation;
                if(relation>=0)next.Sieges.RemoveAll(z=>z.Attacker==owner&&z.Defender==opponent||z.Attacker==opponent&&z.Defender==owner);
                GalaxyCampaignRules.Validate(next);
                Persist(next);
                State=next;
            }
            catch(Exception e)
            {
                try {native.SetReputationBetweenPlayerAndFaction(identity,actor.NativeId,before);}
                catch(Exception rollback) {log("GALAXY DIPLOMACY rollback failed for "+actor.Tag+": "+rollback.Message);}
                log("GALAXY DIPLOMACY gift failed for "+actor.Tag+": "+e.Message);
                say("The gift could not be recorded. No campaign credits were charged.");return;
            }
            try {factions.Refresh(identity);}
            catch(Exception e) {log("GALAXY DIPLOMACY map refresh for "+actor.Tag+": "+e.Message);}
            log("GALAXY DIPLOMACY "+patron.Tag+" gifted "+DiplomacyGiftCost+" to "+actor.Tag+
                " reputation="+before+"->"+applied+" relation="+DiplomacyLabel(relation)+" turn="+next.Turn);
            say(actor.Tag+" | "+DiplomacyLabel(relation)+" | Native reputation "+before+" to "+applied+
                ". Paid 60,000 campaign SC.");
        }

        private static string DiplomacyLabel(int relation)
        {return relation<0?"Hostile":relation>0?"Friendly":"Neutral";}
    }
}

using System;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;

namespace Conquest
{
    internal sealed partial class GalaxyCampaignRuntime
    {
        private struct CeasefireTerms
        {
            public int Chance,Border,PlayerSiegeRounds,NpcSiegeRounds,Reputation;
            public bool Stretched;
            public string Describe()
            {
                return Chance+"% willingness | reputation "+Reputation+" | shared frontier "+Border+
                    " | current siege rounds "+PlayerSiegeRounds+"/"+NpcSiegeRounds+
                    (Stretched?" | rival treasury under pressure":"");
            }
        }

        private void CeasefireOrders(string[] args)
        {
            bool preview=args.Length==4&&string.Equals(args[3],"status",StringComparison.OrdinalIgnoreCase);
            if(args.Length<3||args.Length>4||args.Length==4&&!preview)
            {say("Use /cq ceasefire TAG to propose peace or /cq ceasefire TAG status to see the terms.");return;}
            var session=MyAPIGateway.Session;
            var player=session==null?null:session.Player;
            if(State==null||session==null||session.Factions==null||player==null)
            {say("Ceasefire talks need an active local campaign and player.");return;}

            var native=session.Factions;
            var mine=native.TryGetPlayerFaction(player.IdentityId);
            int owner=ReconOwner();
            if(mine==null||owner<0||!State.Factions[owner].Player||State.Factions[owner].Defeated)
            {say("Establish your faction in the campaign before proposing peace.");return;}
            int rival=State.Factions.FindIndex(x=>string.Equals(x.Tag,args[2],StringComparison.OrdinalIgnoreCase));
            if(rival<0||owner==rival){say("Specify an opposing NPC campaign faction tag.");return;}
            var actor=State.Factions[rival];
            if(GalaxyCampaignRules.SpecialEnemy(actor)){say(actor.Tag+" does not negotiate ceasefires.");return;}
            var npc=native.TryGetFactionById(actor.NativeId);
            if(actor.Player||actor.Defeated||npc==null||!npc.IsEveryoneNpc())
            {say("Only active NPC campaign factions use this ceasefire channel.");return;}

            long from=mine.FactionId,to=npc.FactionId;
            bool factionsAtWar=native.GetRelationBetweenFactions(from,to)==MyRelationsBetweenFactions.Enemies;
            int blocked=HostileCeasefireMembers(mine,npc);
            var terms=ReviewCeasefire(State,owner,rival,native.GetReputationBetweenPlayerAndFaction(player.IdentityId,to));
            bool incoming=native.IsPeaceRequestStateSent(to,from),outgoing=native.IsPeaceRequestStateSent(from,to);
            if(preview)
            {
                say(actor.Tag+" | native faction state: "+(factionsAtWar?"war":"not at war")+" | individually hostile engineers: "+blocked+
                    (incoming?" | rival has an open peace offer":outgoing?" | your offer is pending":"")+
                    (factionsAtWar&&!incoming?" | "+terms.Describe():""));
                return;
            }
            if(!ReconCanOrder(owner)||mine.FounderId!=player.IdentityId)
            {say("Only your faction's founder on the campaign host can propose a ceasefire.");return;}
            if(!factionsAtWar)
            {
                if(blocked>0)
                {say("There is no native faction war to end. "+blocked+" engineer(s) still have hostile standing with "+actor.Tag+
                    ". Use /cq diplomacy "+actor.Tag+" to inspect goodwill options. No relations changed.");return;}
                ApplyConfirmedCeasefire(owner,rival,player.IdentityId);
                say(actor.Tag+" is already at peace with your faction. No credits spent.");return;
            }

            // Same faction pair and turn yield the same roll; a failed offer
            // cannot be retried repeatedly for a different random result.
            uint draw=GalaxyCampaignRules.RandomKey(State.Seed,from,to,State.Turn+168701L)%100;
            if(!incoming&&draw>=terms.Chance)
            {
                log("GALAXY CEASEFIRE "+mine.Tag+" -> "+actor.Tag+" declined turn="+State.Turn+
                    " chance="+terms.Chance+" border="+terms.Border+" pressure="+terms.Stretched);
                say(actor.Tag+" declined the ceasefire | "+terms.Describe()+". No credits spent.");return;
            }

            try
            {
                if(incoming)native.AcceptPeace(to,from);
                else
                {
                    if(!outgoing)native.SendPeaceRequest(from,to);
                    // The game's NPC may auto-accept. Otherwise only accept
                    // the exact visible native request once policy approves it.
                    if(native.GetRelationBetweenFactions(from,to)==MyRelationsBetweenFactions.Enemies&&
                        native.IsPeaceRequestStateSent(from,to))native.AcceptPeace(from,to);
                }
            }
            catch(Exception e)
            {
                log("GALAXY CEASEFIRE native request for "+actor.Tag+" reported: "+e.Message);
            }

            if(native.GetRelationBetweenFactions(from,to)==MyRelationsBetweenFactions.Enemies)
            {
                bool pending=native.IsPeaceRequestStateSent(from,to)||native.IsPeaceRequestStateSent(to,from);
                say(actor.Tag+" | "+(pending?"native peace request is pending":"the game has not confirmed peace")+
                    ". No campaign ceasefire recorded or credits spent.");return;
            }
            blocked=HostileCeasefireMembers(mine,npc);
            if(blocked>0)
            {
                log("GALAXY CEASEFIRE "+mine.Tag+" / "+actor.Tag+" native faction peace only; hostile engineers="+blocked);
                say(actor.Tag+" accepted native faction peace, but "+blocked+" engineer(s) are still individually hostile. "+
                    "Their reputation was not changed; do not assume the site is safe. No credits spent.");return;
            }
            if(!ApplyConfirmedCeasefire(owner,rival,player.IdentityId,true))
            {say(actor.Tag+" confirmed native peace; the campaign could not save the update. No credits spent.");return;}
            log("GALAXY CEASEFIRE "+mine.Tag+" / "+actor.Tag+" verified native peace; no hostile faction members; turn="+State.Turn);
            say(actor.Tag+" accepted the ceasefire. Native peace is confirmed. Open sieges stopped and a six-round campaign armistice started. No alliance or charge.");
        }

        private bool ApplyConfirmedCeasefire(int owner,int rival,long identity,bool startArmistice=false)
        {
            try
            {
                var next=GalaxyCampaignRules.Copy(State);
                int n=next.Factions.Count;
                int relation=NativeRelation(next.Factions[rival],identity);
                if(relation<0)return false;
                next.Diplomacy[owner*n+rival]=next.Diplomacy[rival*n+owner]=relation;
                next.Sieges.RemoveAll(z=>z.Attacker==owner&&z.Defender==rival||z.Attacker==rival&&z.Defender==owner);
                if(startArmistice)GalaxyArmistice.Start(next,owner,rival);
                GalaxyCampaignRules.Validate(next);
                Persist(next);State=next;
                try {factions.Refresh(identity);}
                catch(Exception e){log("GALAXY CEASEFIRE map refresh: "+e.Message);}
                return true;
            }
            catch(Exception e)
            {log("GALAXY CEASEFIRE campaign update failed: "+e.Message);return false;}
        }

        private static int HostileCeasefireMembers(IMyFaction mine,IMyFaction npc)
        {
            int count=0;
            foreach(var member in mine.Members)if(npc.IsEnemy(member.Key))count++;
            return count;
        }

        private static CeasefireTerms ReviewCeasefire(GalaxyCampaignSave s,int owner,int rival,int reputation)
        {
            var a=s.Factions[owner];var b=s.Factions[rival];
            var terms=new CeasefireTerms{Reputation=reputation,Stretched=!GalaxyOperations.CanPay(b,48000)};
            int owned=0,opposing=0;
            foreach(var w in s.Worlds)
            for(int cell=0;cell<w.Control.Length;cell++)
            {
                int holder=w.Control[cell];
                if(holder==rival){opposing++;continue;}
                if(holder!=owner)continue;
                owned++;
                foreach(int edge in GalaxyCampaignRules.Neighbours(cell))
                    if(edge>=0&&w.Control[edge]==rival){terms.Border++;break;}
            }
            foreach(var siege in s.Sieges)
            {
                if(siege.Updated<s.Turn-1)continue;
                if(siege.Attacker==owner&&siege.Defender==rival)terms.PlayerSiegeRounds+=Math.Min(5,siege.Progress);
                if(siege.Attacker==rival&&siege.Defender==owner)terms.NpcSiegeRounds+=Math.Min(5,siege.Progress);
            }
            // Current campaigns distinguish both sides funding a siege from
            // one-sided momentum; do not invent casualties or historical loss.
            int mutual=terms.PlayerSiegeRounds>0&&terms.NpcSiegeRounds>0?16:0;
            int momentum=Math.Max(-14,Math.Min(14,(terms.PlayerSiegeRounds-terms.NpcSiegeRounds)*4));
            int balance=Math.Max(-12,Math.Min(12,(owned-opposing)*2+(a.Power-b.Power)*4));
            int doctrine=b.Profile==3||b.Profile==4?8:b.Profile==1?-8:0;
            int trust=Math.Max(-27,Math.Min(24,reputation/35));
            terms.Chance=Math.Max(5,Math.Min(90,40+trust+mutual+momentum+balance+doctrine+
                Math.Min(8,terms.Border)+(terms.Stretched?14:0)));
            return terms;
        }
    }
}

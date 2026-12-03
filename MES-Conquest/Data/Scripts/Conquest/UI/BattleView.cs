using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    internal sealed class BattleView
    {
        private readonly List<int> rows=new List<int>();
        private CampaignState source;
        private int observer=-1,page;
        private bool fog,activeOnly;
        private static readonly Color Red=new Color(244,111,100);
        private const int PageSize=8;
        private static readonly ConquestRect Filter=new ConquestRect(.70f,.217f,.25f,.04f),Previous=new ConquestRect(.70f,.79f,.12f,.04f),Next=new ConquestRect(.83f,.79f,.12f,.04f);
        private static ConquestRect Row(int i){return new ConquestRect(.70f,.264f+i*.064f,.25f,.062f);}
        private int LastPage {get{return Math.Max(0,(rows.Count-1)/PageSize);}}
        private static bool Visible(InstallationBattle b,long faction,bool perspective)
        {return !perspective||b.Attacker==faction||b.Defender==faction;}
        private void Refresh(CampaignState s,int selected,bool perspective)
        {
            if(source==s&&observer==selected&&fog==perspective)return;
            if(observer!=selected||fog!=perspective)page=0;source=s;observer=selected;fog=perspective;rows.Clear();
            for(int i=s.Battles.Count-1;i>=0;i--)
            {var b=s.Battles[i];if((!activeOnly||b.Active)&&Visible(b,s.Colonies[selected].Id,perspective))rows.Add(i);}
            page=Math.Min(page,LastPage);
        }
        public bool Input(Vector2 cursor,CampaignState s,int selected,bool perspective,Action<InstallationBattle> focus)
        {
            Refresh(s,selected,perspective);
            if(Filter.Contains(cursor)){activeOnly=!activeOnly;source=null;page=0;return true;}
            if(Previous.Contains(cursor)){page=Math.Max(0,page-1);return true;}
            if(Next.Contains(cursor)){page=Math.Min(LastPage,page+1);return true;}
            for(int i=0;i<PageSize&&page*PageSize+i<rows.Count;i++)if(Row(i).Contains(cursor)){focus(s.Battles[rows[page*PageSize+i]]);return true;}
            return false;
        }
        public void Draw(ConquestCanvas c,CampaignState s,int selected,bool perspective,long selectedBattle)
        {
            Refresh(s,selected,perspective);
            int active=0;foreach(int i in rows)if(s.Battles[i].Active)active++;
            c.Rect(new ConquestRect(.682f,.18f,.001f,.72f),ConquestCanvas.Hairline);
            c.Text("BATTLES / "+active+" ACTIVE",.70f,.18f,.25f,.85f,Color.White);
            c.Button(Filter,activeOnly?"Active engagements":"All battles and captures",activeOnly);
            for(int i=0;i<PageSize&&page*PageSize+i<rows.Count;i++)
            {
                var b=s.Battles[rows[page*PageSize+i]];var row=Row(i);
                string a=s.Colonies[DiplomacySystem.Index(s,b.Attacker)].Tag,d=s.Colonies[DiplomacySystem.Index(s,b.Defender)].Tag;
                Color color=b.Active?Red:b.Phase==BattlePhase.Captured?ConquestCanvas.Gold:ConquestCanvas.Muted;
                c.ListRow(row,"#"+b.Id+" "+a+" vs "+d+" / "+b.Phase,color,b.Id==selectedBattle);
                c.Text(b.AssetName+" / integrity "+b.Integrity+"%",row.X+.01f,row.Y+.023f,row.W-.033f,.52f,color);
                string details="Strength "+b.AttackStrength+"/"+b.DefenseStrength+" | "+((b.Active?s.Hour:b.Ended)-b.Started)+"h";
                if(!perspective)details+=" | Supply "+b.AttackSupply+"/"+b.DefenseSupply;
                else details+=" | Own supply "+(b.Attacker==s.Colonies[selected].Id?b.AttackSupply:b.DefenseSupply);
                c.Text(details,row.X+.01f,row.Y+.042f,row.W-.033f,.48f,ConquestCanvas.Muted);
            }
            if(rows.Count==0)c.Text("No matching engagements.",.70f,.30f,.25f,.65f,ConquestCanvas.Muted);
            c.Button(Previous,"< Previous",false,page>0);c.Button(Next,"Next >",false,page<LastPage);
            c.Text("Page "+(page+1)+"/"+(LastPage+1),.70f,.84f,.25f,.62f,ConquestCanvas.Muted);
            c.Text("Select a battle for losses and occupation.",.70f,.877f,.25f,.58f,ConquestCanvas.Gold);
        }
        public void DrawMarkers(ConquestCanvas c,CampaignState s,int selected,bool perspective,PlanetMapViewport viewport,ConquestRect map,long chosen)
        {
            long owner=s.Colonies[selected].Id;
            foreach(var pair in s.ActiveBattles)
            {
                var b=s.Battles[pair.Value];if(!Visible(b,owner,perspective))continue;
                if(viewport.Zoom<4&&b.Attacker!=owner&&b.Defender!=owner)continue;
                Vector2 pos;if(!viewport.Project(PlanetMapProjection.Coordinates(b.Direction),map,out pos))continue;
                Color color=b.Phase==BattlePhase.Occupying?ConquestCanvas.Gold:Red;
                c.Marker(pos,7,color,b.Id==chosen);
                if(b.Id==chosen||viewport.Zoom>=4&&(b.Attacker==owner||b.Defender==owner))c.MapLabel("BATTLE "+b.Id,new Vector2(pos.X+.008f,pos.Y-.014f),.10f,color);
            }
            if(chosen>0&&chosen<=s.Battles.Count)
            {
                var b=s.Battles[(int)chosen-1];Vector2 pos;
                if(!b.Active&&Visible(b,owner,perspective)&&viewport.Project(PlanetMapProjection.Coordinates(b.Direction),map,out pos))
                {c.Marker(pos,6,ConquestCanvas.Gold,true);c.MapLabel(b.Phase.ToString(),new Vector2(pos.X+.008f,pos.Y-.014f),.10f,ConquestCanvas.Gold);}
            }
        }
    }
}

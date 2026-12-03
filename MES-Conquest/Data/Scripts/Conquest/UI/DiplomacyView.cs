using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    // One inspector for bilateral relations and war history. Faction perspective
    // limits foreign relationships to actual contacts and wars involving the observer.
    internal sealed class DiplomacyView
    {
        private bool wars=true;
        private int page,observer=-1;
        private bool fog;
        private CampaignState source;
        private readonly List<int> rows=new List<int>();
        private static readonly Color Hostile=new Color(244,111,100),Friendly=new Color(117,203,138);
        private const int PageSize=9;
        private static readonly ConquestRect Toggle=new ConquestRect(.70f,.217f,.25f,.04f),Previous=new ConquestRect(.70f,.79f,.12f,.04f),Next=new ConquestRect(.83f,.79f,.12f,.04f);
        private static ConquestRect Row(int i){return new ConquestRect(.70f,.264f+i*.057f,.25f,.055f);}
        private int LastPage {get{return Math.Max(0,(rows.Count-1)/PageSize);}}
        private void Refresh(CampaignState s,int selected,bool perspective)
        {
            if(source==s&&observer==selected&&fog==perspective)return;
            if(observer!=selected||fog!=perspective)page=0;
            source=s;observer=selected;fog=perspective;rows.Clear();var c=s.Colonies[selected];
            if(wars)
            {
                for(int i=s.Wars.Count-1;i>=0;i--)
                {var w=s.Wars[i];if(!perspective||w.Attacker==c.Id||w.Defender==c.Id)rows.Add(i);}
            }
            else for(int i=0;i<s.Colonies.Count;i++)if(i!=selected&&(!perspective||DiplomacySystem.Knows(c,s.Colonies[i].Id)))rows.Add(i);
            page=Math.Min(page,LastPage);
        }
        public bool Input(Vector2 cursor,CampaignState state,int selected,bool perspective,Action<Vector3D> focus)
        {
            Refresh(state,selected,perspective);
            if(Toggle.Contains(cursor)){wars=!wars;source=null;page=0;return true;}
            if(Previous.Contains(cursor)){page=Math.Max(0,page-1);return true;}
            if(Next.Contains(cursor)){page=Math.Min(LastPage,page+1);return true;}
            for(int i=0;i<PageSize&&page*PageSize+i<rows.Count;i++)if(Row(i).Contains(cursor))
            {
                int row=rows[page*PageSize+i];
                if(wars)focus(state.Wars[row].Objective);
                else
                {
                    var g=state.Grievances[selected,row];var reverse=state.Grievances[row,selected];
                    if(g.Count>0||reverse.Count>0)focus(g.LastHour>=reverse.LastHour?g.Direction:reverse.Direction);
                    else if(!perspective)focus(state.Colonies[row].Centre);
                    else foreach(var contact in state.Colonies[selected].Contacts)if(contact.FactionId==state.Colonies[row].Id){focus(contact.Position);break;}
                }
                return true;
            }
            return false;
        }
        public void Draw(ConquestCanvas c,CampaignState s,int selected,bool perspective)
        {
            Refresh(s,selected,perspective);
            int active=0;foreach(int i in rows)if(wars&&s.Wars[i].Active)active++;
            c.Rect(new ConquestRect(.682f,.18f,.001f,.72f),ConquestCanvas.Hairline);
            c.Text(wars?"WAR REGISTRY / "+active+" ACTIVE":"DIPLOMACY / "+s.Colonies[selected].Tag,.70f,.18f,.25f,.85f,Color.White);
            c.Button(Toggle,wars?"Wars / Show relations >":"Relations / Show wars >",wars);
            for(int i=0;i<PageSize&&page*PageSize+i<rows.Count;i++)
            {
                int id=rows[page*PageSize+i];var row=Row(i);
                if(wars)
                {
                    var w=s.Wars[id];var a=s.Colonies[DiplomacySystem.Index(s,w.Attacker)];var b=s.Colonies[DiplomacySystem.Index(s,w.Defender)];
                    Color color=w.Active?Hostile:ConquestCanvas.Muted;
                    c.ListRow(row,"#"+w.Id+" "+a.Tag+" vs "+b.Tag+" / "+(w.Active?"WAR":w.Outcome??"PEACE"),color,false);
                    c.Text(w.Cause,row.X+.01f,row.Y+.023f,row.W-.033f,.52f,color);
                    c.Text(w.ObjectiveName+" | "+((w.Active?s.Hour:w.EndHour)-w.StartHour)+"h | Captures "+w.AttackerCaptures+"/"+w.DefenderCaptures,row.X+.01f,row.Y+.040f,row.W-.033f,.48f,ConquestCanvas.Muted);
                }
                else
                {
                    long war=s.WarIds[selected,id];int relation=s.Relations[selected,id];var other=s.Colonies[id];
                    bool known=DiplomacySystem.Knows(s.Colonies[selected],other.Id);
                    string status=!known?"Undiscovered":war!=0?"WAR #"+war:relation>0?"Friendly / access":s.TruceUntil[selected,id]>s.Hour?"Truce":relation<0?"Hostile / no war":"Neutral / closed";
                    Color color=!known?ConquestCanvas.Muted:war!=0||relation<0?Hostile:relation>0?Friendly:ConquestCanvas.Muted;
                    var g=s.Grievances[selected,id];var reverse=s.Grievances[id,selected];
                    c.ListRow(row,other.Tag+" / "+status,color,false);
                    c.Text(known?"Grievances "+g.At(s.Hour)+" / "+reverse.At(s.Hour)+" | Incidents "+(g.Count+reverse.Count):"No contact reports",row.X+.01f,row.Y+.028f,row.W-.033f,.52f,ConquestCanvas.Muted);
                }
            }
            if(rows.Count==0)c.Text(wars?"No declared wars.":"No known relations.",.70f,.30f,.25f,.65f,ConquestCanvas.Muted);
            c.Button(Previous,"< Previous",false,page>0);c.Button(Next,"Next >",false,page<LastPage);
            c.Text("Page "+(page+1)+"/"+(LastPage+1),.70f,.84f,.25f,.62f,ConquestCanvas.Muted);
            c.Text("Select row to focus reported objective.",.70f,.877f,.25f,.58f,ConquestCanvas.Gold);
        }
        public void DrawMarkers(ConquestCanvas c,CampaignState s,int selected,bool perspective,PlanetMapViewport viewport,ConquestRect map)
        {
            long owner=s.Colonies[selected].Id;
            foreach(var w in s.Wars)
            {
                if(!w.Active||perspective&&w.Attacker!=owner&&w.Defender!=owner)continue;
                if(viewport.Zoom<4&&w.Attacker!=owner&&w.Defender!=owner)continue;
                Vector2 pos;if(!viewport.Project(PlanetMapProjection.Coordinates(w.Objective),map,out pos))continue;
                c.Marker(pos,6,Hostile,false);
                if(viewport.Zoom>=4&&(w.Attacker==owner||w.Defender==owner))c.MapLabel("WAR "+w.Id,new Vector2(pos.X+.008f,pos.Y-.012f),.10f,Hostile);
            }
            if(viewport.Zoom<4)return;
            for(int i=0;i<s.Colonies.Count;i++)for(int j=0;j<s.Colonies.Count;j++)
            {
                if(i==j||perspective&&i!=selected&&j!=selected||!perspective&&i!=selected&&j!=selected&&viewport.Zoom<8)continue;
                var g=s.Grievances[i,j];if(g.Count==0||s.Hour-g.LastHour>24)continue;
                Vector2 pos;if(viewport.Project(PlanetMapProjection.Coordinates(g.Direction),map,out pos))c.Marker(pos,4,ConquestCanvas.Gold,false);
            }
        }
    }
}

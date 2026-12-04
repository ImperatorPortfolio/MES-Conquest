using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    internal sealed class StrategicForceView
    {
        private CampaignColony source;
        private bool observed;
        private readonly List<Sighting> sightings=new List<Sighting>();
        private int page;
        private const int PageSize=10;
        private static readonly ConquestRect Previous=new ConquestRect(.70f,.79f,.12f,.04f),Next=new ConquestRect(.83f,.79f,.12f,.04f);
        private static ConquestRect Row(int i){return new ConquestRect(.70f,.255f+i*.052f,.25f,.050f);}
        private int Count {get{return source==null?0:observed?sightings.Count:source.Forces.Count;}}
        private int LastPage {get{return Math.Max(0,(Count-1)/PageSize);}}
        private void Refresh(CampaignColony colony,bool intelligence)
        {
            if(source==colony&&observed==intelligence)return;
            if(source==null||source.Id!=colony.Id||observed!=intelligence)page=0;
            source=colony;observed=intelligence;sightings.Clear();
            if(observed)
            {
                foreach(var s in colony.Knowledge.Observations())if(s.OwnerId!=colony.Id)sightings.Add(s);
                sightings.Sort((a,b)=>a.Hour==b.Hour?a.Id.CompareTo(b.Id):b.Hour.CompareTo(a.Hour));
            }
            page=Math.Min(page,LastPage);
        }
        public bool Input(Vector2 cursor,CampaignColony colony,bool intelligence,Action<MilitaryFormation> focusForce,Action<Sighting> focusSight)
        {
            Refresh(colony,intelligence);
            if(Previous.Contains(cursor)){page=Math.Max(0,page-1);return true;}
            if(Next.Contains(cursor)){page=Math.Min(LastPage,page+1);return true;}
            for(int i=0;i<PageSize&&page*PageSize+i<Count;i++)if(Row(i).Contains(cursor))
            {
                int index=page*PageSize+i;
                if(observed)focusSight(sightings[index]);else focusForce(colony.Forces[index]);
                return true;
            }
            return false;
        }
        public void Draw(ConquestCanvas c,CampaignColony colony,bool intelligence,int hour,long selected)
        {
            Refresh(colony,intelligence);
            c.Rect(new ConquestRect(.682f,.18f,.001f,.72f),ConquestCanvas.Hairline);
            c.Text((observed?"INTELLIGENCE / ":"FORMATIONS / ")+colony.Tag,.70f,.18f,.25f,.85f,Color.White);
            c.Text(observed?"Last recorded sightings: "+Count:"Strategic ground formations: "+Count,.70f,.22f,.25f,.62f,ConquestCanvas.Muted);
            for(int i=0;i<PageSize&&page*PageSize+i<Count;i++)
            {
                int index=page*PageSize+i;var row=Row(i);
                if(observed)
                {
                    var s=sightings[index];Color color=hour-s.Hour>FactionKnowledge.FreshHours?ConquestCanvas.Muted:ConquestCanvas.Gold;
                    c.ListRow(row,s.Tag+" / "+s.Name,color,s.Id==selected);
                    c.Text("Last recorded "+(hour-s.Hour)+"h ago / "+(s.Kind==SightingKind.Scout?"Integrity % ":s.Mobile?"Strength ":"Level ")+s.Level,row.X+.01f,row.Y+.027f,row.W-.033f,.52f,color);
                }
                else
                {
                    var f=colony.Forces[index];Color color=f.Order==FormationOrder.Training?ConquestCanvas.Gold:ConquestCanvas.Muted;
                    c.ListRow(row,f.Name+" / "+f.Order,color,f.Id==selected);
                    c.Text(f.Infantry+" infantry / "+f.Rovers+" rovers / supply "+f.Supply,row.X+.01f,row.Y+.027f,row.W-.033f,.52f,color);
                }
            }
            if(Count==0)c.Text(observed?"No foreign objects discovered.":"No formations recruited.",.70f,.30f,.25f,.65f,ConquestCanvas.Muted);
            c.Button(Previous,"< Previous",false,page>0);c.Button(Next,"Next >",false,page<LastPage);
            c.Text("Page "+(page+1)+"/"+(LastPage+1),.70f,.84f,.25f,.62f,ConquestCanvas.Muted);
            c.Text(observed?"Sightings may be stale.":"Select formation for route and ETA.",.70f,.877f,.25f,.58f,ConquestCanvas.Gold);
        }
    }
}

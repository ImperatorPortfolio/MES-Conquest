using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    internal sealed class InstallationListView
    {
        private readonly List<Installation> rows=new List<Installation>();
        private CampaignColony source;
        private int page;
        private bool projectsOnly;
        private const int PageSize=10;
        private static readonly ConquestRect Filter=new ConquestRect(.70f,.217f,.25f,.04f),
            Previous=new ConquestRect(.70f,.79f,.12f,.04f),Next=new ConquestRect(.83f,.79f,.12f,.04f);
        private static ConquestRect Row(int i){return new ConquestRect(.70f,.276f+i*.049f,.25f,.048f);}
        private int LastPage {get{return Math.Max(0,(rows.Count-1)/PageSize);}}
        private void Refresh(CampaignColony c)
        {
            if(source==c)return;
            source=c;rows.Clear();
            foreach(var a in c.Assets)if(!projectsOnly||a.Remaining>0)rows.Add(a);
            page=Math.Min(page,LastPage);
        }
        public bool Input(Vector2 cursor,CampaignColony c,Action<Installation> focus)
        {
            Refresh(c);
            if(Filter.Contains(cursor)){projectsOnly=!projectsOnly;source=null;page=0;Refresh(c);return true;}
            if(Previous.Contains(cursor)){page=Math.Max(0,page-1);return true;}
            if(Next.Contains(cursor)){page=Math.Min(LastPage,page+1);return true;}
            for(int i=0;i<PageSize&&page*PageSize+i<rows.Count;i++)
                if(Row(i).Contains(cursor)){focus(rows[page*PageSize+i]);return true;}
            return false;
        }
        public void Draw(ConquestCanvas c,CampaignColony colony,long selected)
        {
            Refresh(colony);
            c.Rect(new ConquestRect(.682f,.18f,.001f,.72f),ConquestCanvas.Hairline);
            c.Text("INSTALLATIONS / "+colony.Tag,.70f,.18f,.25f,.85f,Color.White);
            c.Button(Filter,projectsOnly?"Active projects ("+rows.Count+")":"All installations ("+rows.Count+")",projectsOnly);
            for(int i=0;i<PageSize&&page*PageSize+i<rows.Count;i++)
            {
                var a=rows[page*PageSize+i];var row=Row(i);
                Color color=a.Remaining>0?ConquestCanvas.Gold:ConquestCanvas.Muted;
                c.ListRow(row,a.Name+" / L"+a.ReservedLevel,color,a.Id==selected);
                c.Text(a.Retiring?"Retirement: "+a.Remaining+"h":a.Level==0?"Construction: "+a.Remaining+"h":a.Remaining>0?"Upgrade: "+a.Remaining+"h":colony.Defeated?"Abandoned":"Integrity "+a.Integrity+"%",
                    row.X+.010f,row.Y+.025f,row.W-.033f,.52f,color);
            }
            if(rows.Count==0)c.Text("No matching installations.",.70f,.30f,.25f,.65f,ConquestCanvas.Muted);
            c.Button(Previous,"< Previous",false,page>0);c.Button(Next,"Next >",false,page<LastPage);
            c.Text("Page "+(page+1)+"/"+(LastPage+1),.70f,.84f,.25f,.62f,ConquestCanvas.Muted);
            c.Text("Select installation to focus site.",.70f,.877f,.25f,.58f,ConquestCanvas.Gold);
        }
    }
}

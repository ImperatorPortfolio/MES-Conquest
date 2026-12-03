using System;
using System.Globalization;
using VRageMath;

namespace Conquest
{
    // System scope is navigation/intelligence only until a system campaign owns its own rules.
    internal sealed class SystemConquestView
    {
        private readonly CampaignData data;
        private readonly CampaignVictory victory;
        private readonly SystemConquestCatalog catalog=new SystemConquestCatalog();
        private readonly Action openPlanet;
        private long selected;
        private int page;
        private double chartScale=1;
        private const int PageSize=8;
        private static readonly ConquestRect Prev=new ConquestRect(.70f,.60f,.115f,.04f),
            Next=new ConquestRect(.825f,.60f,.125f,.04f),OpenPlanet=new ConquestRect(.70f,.86f,.25f,.043f);
        private static ConquestRect Row(int i){return new ConquestRect(.70f,.242f+i*.043f,.25f,.039f);}
        public SystemConquestView(CampaignData data,CampaignVictory victory,Action openPlanet)
        {this.data=data;this.victory=victory;this.openPlanet=openPlanet;selected=data.PlanetId;}
        public void Open()
        {
            catalog.Refresh();page=0;chartScale=1;
            var centre=new Vector3D(data.CentreX,data.CentreY,data.CentreZ);
            foreach(var b in catalog.Bodies)
            {
                Vector3D d=b.Centre-centre;
                chartScale=Math.Max(chartScale,Math.Max(Math.Abs(d.X),Math.Abs(d.Z)));
            }
            if(Selected()==null)selected=data.PlanetId;
            for(int i=0;i<catalog.Bodies.Count;i++)if(catalog.Bodies[i].Id==selected)page=i/PageSize;
        }
        private SystemConquestCatalog.Body Selected(){foreach(var b in catalog.Bodies)if(b.Id==selected)return b;return null;}
        private int LastPage {get{return Math.Max(0,(catalog.Bodies.Count-1)/PageSize);}}
        public void Input(Vector2 cursor)
        {
            if(Sandbox.ModAPI.MyAPIGateway.Input==null||!Sandbox.ModAPI.MyAPIGateway.Input.IsNewLeftMousePressed())return;
            if(Prev.Contains(cursor)){page=Math.Max(0,page-1);return;}
            if(Next.Contains(cursor)){page=Math.Min(LastPage,page+1);return;}
            if(OpenPlanet.Contains(cursor)&&selected==data.PlanetId){openPlanet();return;}
            for(int i=0;i<PageSize&&page*PageSize+i<catalog.Bodies.Count;i++)
                if(Row(i).Contains(cursor)){selected=catalog.Bodies[page*PageSize+i].Id;return;}
            // Chart symbols and list rows both select the same entity.
            double nearest=.018*.018;int hit=-1;
            for(int i=0;i<catalog.Bodies.Count;i++)
            {
                Vector2 p=Position(catalog.Bodies[i]);double dx=p.X-cursor.X,dy=p.Y-cursor.Y,d=dx*dx+dy*dy;
                if(d<nearest){nearest=d;hit=i;}
            }
            if(hit>=0){selected=catalog.Bodies[hit].Id;page=hit/PageSize;}
        }
        private Vector2 Position(SystemConquestCatalog.Body body)
        {
            var centre=new Vector3D(data.CentreX,data.CentreY,data.CentreZ);
            Vector3D offset=body.Centre-centre;
            return new Vector2(.355f+.275f*(float)(offset.X/chartScale),.46f+.22f*(float)(offset.Z/chartScale));
        }
        public void Draw(ConquestCanvas c)
        {
            c.Text("SYSTEM OVERVIEW",.045f,.183f,.62f,.90f,Color.White);
            c.Rect(new ConquestRect(.045f,.23f,.62f,.49f),ConquestCanvas.Ink);
            c.Rect(new ConquestRect(.355f,.24f,.001f,.47f),ConquestCanvas.Hairline);
            c.Rect(new ConquestRect(.055f,.46f,.60f,.001f),ConquestCanvas.Hairline);
            c.Text("WORLD X/Z  /  schematic positions",.055f,.244f,.58f,.64f,ConquestCanvas.Muted);
            foreach(var b in catalog.Bodies)
            {
                Vector2 p=Position(b);
                Color color=b.Id==selected?ConquestCanvas.Gold:b.Id==data.PlanetId?new Color(91,161,225):ConquestCanvas.Muted;
                c.Marker(p,b.Id==data.PlanetId?8:5,color,b.Id==selected);
                c.MapLabel(b.Name,new Vector2(Math.Min(.55f,p.X+.008f),p.Y+.004f),.10f,color);
            }
            c.Rect(new ConquestRect(.045f,.75f,.62f,.001f),ConquestCanvas.Hairline);
            c.Text("SYSTEM CONQUEST",.057f,.765f,.59f,.87f,ConquestCanvas.Gold);
            c.Text("Strategic scope foundation  /  "+catalog.Bodies.Count+" world bodies",.057f,.808f,.59f,.70f,Color.White);
            c.Text("Only EarthLike has an active territorial campaign.",.057f,.841f,.59f,.65f,ConquestCanvas.Muted);
            c.Text("Other bodies have no assigned conquest ownership or objectives.",.057f,.87f,.59f,.61f,ConquestCanvas.Muted);
            c.Rect(new ConquestRect(.685f,.18f,.001f,.724f),ConquestCanvas.Hairline);
            c.Text("PLANETS / MOONS",.70f,.195f,.25f,.84f,Color.White);
            for(int i=0;i<PageSize&&page*PageSize+i<catalog.Bodies.Count;i++)
            {
                var b=catalog.Bodies[page*PageSize+i];
                c.ListRow(Row(i),b.Name+(b.Id==data.PlanetId?"  /  ACTIVE":""),b.Id==data.PlanetId?ConquestCanvas.Accent:ConquestCanvas.Muted,selected==b.Id);
            }
            c.Button(Prev,"Previous",false,page>0);c.Button(Next,"Next",false,page<LastPage);
            c.Text("Page "+(page+1)+" / "+(LastPage+1),.70f,.65f,.25f,.58f,ConquestCanvas.Muted);
            var body=Selected();if(body==null){c.Text("No body selected",.70f,.69f,.25f,.70f,Color.White);return;}
            c.Text(body.Name,.70f,.69f,.25f,.82f,Color.White);
            c.Text("Radius "+(body.Radius/1000).ToString("N1",CultureInfo.InvariantCulture)+" km",.70f,.73f,.25f,.65f,ConquestCanvas.Muted);
            c.Text(body.Id==data.PlanetId?(data.Starter?"Starter campaign":data.VictoryAchieved?"Campaign complete":"Objectives "+victory.Secured+"/"+victory.Objectives):"Campaign not configured",.70f,.765f,.25f,.66f,body.Id==data.PlanetId?ConquestCanvas.Gold:ConquestCanvas.Muted);
            c.Text("Entity "+body.Id,.70f,.804f,.25f,.56f,ConquestCanvas.Muted);
            c.Button(OpenPlanet,"Open planetary conquest",false,body.Id==data.PlanetId);
        }
    }
}

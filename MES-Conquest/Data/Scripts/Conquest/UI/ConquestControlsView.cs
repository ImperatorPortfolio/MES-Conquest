using System;
using Sandbox.ModAPI;
using VRageMath;

namespace Conquest
{
    internal enum ConquestControl { CurrentHQ,AllHQs,ClearHQs,Borders,BorderGPS,Diagnostics,Resurvey }

    // Presentation only; session owns all commands, permissions and world state.
    internal sealed class ConquestControlsView
    {
        private readonly Func<bool> canAdmin,borders;
        private readonly Func<ConquestControl,string> execute;
        private readonly Func<string[]> diagnostics;
        private string playerFeedback="",adminFeedback="";
        private static readonly string[] PlayerLabels={"Current territory HQ GPS","Create all HQ waypoints","Clear conquest HQ waypoints","Territory border walls","Nearest border GPS"};
        private static readonly string[] PlayerDetails={"Mark the headquarters of the territory you occupy.","Create or update waypoints for surveyed headquarters.","Remove only conquest-owned HQ survey markers.","Show or hide physical-world border visualization.","Mark the nearest territorial boundary."};
        private static readonly string[] AdminLabels={"Write diagnostics to log","Resume missing HQ survey"};
        private static readonly string[] AdminDetails={"Record the current conquest subsystem state.","Resume safe recovery; existing headquarters and captures are retained."};
        private static ConquestRect PlayerRow(int i){return new ConquestRect(.055f,.245f+i*.108f,.40f,.042f);}
        private static ConquestRect AdminRow(int i){return new ConquestRect(.515f,.245f+i*.094f,.425f,.042f);}

        public ConquestControlsView(Func<bool> canAdmin,Func<bool> borders,
            Func<ConquestControl,string> execute,Func<string[]> diagnostics)
        {this.canAdmin=canAdmin;this.borders=borders;this.execute=execute;this.diagnostics=diagnostics;}

        public void Open(){playerFeedback=adminFeedback="";}
        public void Input(Vector2 cursor)
        {
            if(MyAPIGateway.Input==null||!MyAPIGateway.Input.IsNewLeftMousePressed())return;
            for(int i=0;i<PlayerLabels.Length;i++)
                if(PlayerRow(i).Contains(cursor))
                {playerFeedback=execute((ConquestControl)i);return;}
            if(!canAdmin())return;
            for(int i=0;i<AdminLabels.Length;i++)
                if(AdminRow(i).Contains(cursor))
                {adminFeedback=execute(i==0?ConquestControl.Diagnostics:ConquestControl.Resurvey);return;}
        }

        public void Draw(ConquestCanvas c)
        {
            c.Text("CONQUEST CONTROLS",.055f,.18f,.40f,.92f,Color.White);
            for(int i=0;i<PlayerLabels.Length;i++)
            {
                ConquestRect r=PlayerRow(i);
                string label=i==3?PlayerLabels[i]+"  /  "+(borders()?"ON":"OFF"):PlayerLabels[i];
                c.Button(r,label,i==3&&borders());
                c.Text(PlayerDetails[i],r.X+.005f,r.Y+.049f,r.W-.01f,.64f,ConquestCanvas.Muted);
            }
            c.Text(playerFeedback,.055f,.81f,.40f,.65f,ConquestCanvas.Gold);
            c.Text("Ctrl+Shift+Q opens this workspace.",.055f,.866f,.40f,.63f,ConquestCanvas.Muted);
            if(!canAdmin()){adminFeedback="";return;}
            c.Rect(new ConquestRect(.49f,.18f,.001f,.722f),ConquestCanvas.Hairline);
            c.Text("ADMINISTRATION",.515f,.18f,.425f,.92f,ConquestCanvas.Gold);
            for(int i=0;i<AdminLabels.Length;i++)
            {
                ConquestRect r=AdminRow(i);
                c.Button(r,AdminLabels[i]);
                c.Text(AdminDetails[i],r.X+.005f,r.Y+.048f,r.W-.01f,.62f,ConquestCanvas.Muted);
            }
            c.Text(adminFeedback,.515f,.434f,.425f,.62f,ConquestCanvas.Gold);
            c.Rect(new ConquestRect(.515f,.467f,.425f,.001f),ConquestCanvas.Hairline);
            c.Text("LIVE DIAGNOSTICS",.515f,.482f,.425f,.77f,Color.White);
            string[] lines=diagnostics();
            // The chat and panel consume the same authoritative diagnostic snapshot.
            float y=.519f;
            foreach(string line in lines)
            {
                string[] fields=line.Split('|');
                string row="";
                foreach(string field in fields)
                {
                    string value=field.Trim();
                    if(row.Length>0&&row.Length+value.Length>66)
                    {c.Text(row,.515f,y,.425f,.60f,ConquestCanvas.Muted);y+=.027f;row="";}
                    row+=(row.Length==0?"":"  |  ")+value;
                }
                if(row.Length>0){c.Text(row,.515f,y,.425f,.60f,ConquestCanvas.Muted);y+=.027f;}
            }
        }
    }
}

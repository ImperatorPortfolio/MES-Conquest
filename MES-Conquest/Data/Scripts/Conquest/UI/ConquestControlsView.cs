using System;
using Sandbox.ModAPI;
using VRageMath;

namespace Conquest
{
    internal enum ConquestControl { CurrentHQ,AllHQs,ClearHQs,Borders,BorderGPS,Diagnostics,Resurvey,ExportCampaign }

    // Presentation only; session owns all commands, permissions and world state.
    internal sealed class ConquestControlsView
    {
        private readonly Func<bool> canAdmin,borders;
        private readonly Func<ConquestControl,string> execute;
        private readonly Func<string[]> diagnostics;
        private string playerFeedback="",adminFeedback="";
        private static readonly string[] PlayerLabels={"Current territory HQ GPS","Create all HQ waypoints","Clear conquest HQ waypoints","Territory border walls","Nearest border GPS"};
        private static readonly string[] PlayerDetails={"Mark the headquarters of the territory you occupy.","Create or update waypoints for surveyed headquarters.","Remove only conquest-owned HQ survey markers.","Show or hide physical-world border visualization.","Mark the nearest territorial boundary."};
        private static readonly string[] AdminLabels={"Write diagnostics to log","Resume missing HQ survey","Export live campaign log"};
        private static readonly string[] AdminDetails={"Record the current conquest subsystem state.","Resume safe recovery; existing headquarters and captures are retained.","Save an audit of the committed campaign rounds."};
        private static ConquestRect PlayerRow(int i){return new ConquestRect(.055f,.245f+i*.108f,.40f,.042f);}
        private static ConquestRect AdminRow(int i){return new ConquestRect(.515f, .247f+i*.076f,.425f,.042f);}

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
                {adminFeedback=execute((ConquestControl)((int)ConquestControl.Diagnostics+i));return;}
        }

        public void Draw(ConquestCanvas c)
        {
            c.Rect(new ConquestRect(.045f,.167f,.421f,.738f),ConquestCanvas.Panel);
            c.Section("MAP & WAYPOINTS",.055f,.182f,.40f,Color.White);
            for(int i=0;i<PlayerLabels.Length;i++)
            {
                ConquestRect r=PlayerRow(i);
                string label=i==3?PlayerLabels[i]+"  /  "+(borders()?"ON":"OFF"):PlayerLabels[i];
                c.Button(r,label,i==3&&borders());
                c.Wrapped(PlayerDetails[i],new ConquestRect(r.X+.005f,r.Y+.051f,r.W-.01f,.041f),.68f,.020f,2,ConquestCanvas.Muted);
            }
            c.Wrapped(playerFeedback,new ConquestRect(.055f,.795f,.40f,.057f),.68f,.022f,2,ConquestCanvas.Gold);
            c.Text("Ctrl+Shift+Q opens this workspace.",.055f,.866f,.40f,.63f,ConquestCanvas.Muted);
            if(!canAdmin()){adminFeedback="";return;}
            c.Rect(new ConquestRect(.504f,.167f,.450f,.738f),ConquestCanvas.Panel);
            c.Section("ADMINISTRATION",.515f,.182f,.425f,ConquestCanvas.Gold);
            c.Text("Turn controls are on the Planet Map.",.515f,.215f,.425f,.62f,ConquestCanvas.Muted);
            for(int i=0;i<AdminLabels.Length;i++)
            {
                ConquestRect r=AdminRow(i);
                c.Button(r,AdminLabels[i]);
                c.Wrapped(AdminDetails[i],new ConquestRect(r.X+.005f,r.Y+.044f,r.W-.01f,.038f),.66f,.019f,2,ConquestCanvas.Muted);
            }
            c.Text(adminFeedback, .515f,.486f,.425f,.62f,ConquestCanvas.Gold);
            c.Rect(new ConquestRect(.515f,.521f,.425f,.001f),ConquestCanvas.Hairline);
            c.Text("LIVE DIAGNOSTICS",.515f,.537f,.425f,.77f,Color.White);
            string[] lines=diagnostics();
            // The chat and panel consume the same authoritative diagnostic snapshot.
            float y=.570f;
            foreach(string line in lines)
            {
                string[] fields=line.Split('|');
                string row="";
                foreach(string field in fields)
                {
                    string value=field.Trim();
                    if(row.Length>0&&row.Length+value.Length>66)
                    {if(y>.872f)return;c.Text(row,.515f,y,.425f,.64f,ConquestCanvas.Muted);y+=.027f;row="";}
                    row+=(row.Length==0?"":"  |  ")+value;
                }
                if(row.Length>0){if(y>.872f)return;c.Text(row,.515f,y,.425f,.64f,ConquestCanvas.Muted);y+=.027f;}
            }
        }
    }
}

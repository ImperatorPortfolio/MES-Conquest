using System;

namespace Conquest
{
    internal enum ForecastPanel { News, Sites, Forces, Intel, Diplomacy, Battles, Industry }

    internal static class ForecastWorkspaceLayout
    {
        public static readonly string[] Names={"Campaign news","Installations","Formations","Intelligence","Diplomacy","Battles","Industry"};
        private static readonly string[] Details={
            "Timeline, AI choices and export","Construction, upgrades and site status","Orders, supply and arrival times",
            "The selected faction's last known sightings","Relations, incidents and active wars","Sieges, losses and occupation",
            "Materials, logistics and native definitions"};
        public static readonly ConquestRect Rail=new ConquestRect(.688f,.158f,.273f,.749f);
        public static readonly ConquestRect Picker=new ConquestRect(.699f,.164f,.251f,.037f);
        public static ConquestRect MenuRow(int index){return new ConquestRect(.700f,.253f+index*.077f,.250f,.071f);}

        public static void DrawMenu(ConquestCanvas c,ForecastPanel active)
        {
            c.Section("CHOOSE A PANEL",.700f,.214f,.25f,ConquestCanvas.Accent);
            for(int i=0;i<Names.Length;i++)
            {
                ConquestRect r=MenuRow(i);
                bool selected=(int)active==i,hover=c.HasCursor&&r.Contains(c.Cursor);
                c.CommandRound(r,6,hover?ConquestCanvas.Hover:selected?ConquestCanvas.Selected:ConquestCanvas.Surface);
                if(selected)c.CommandFade(r.Inset(.002f,.003f),new VRageMath.Color(48,142,180,118),false);
                if(selected)c.Rect(new ConquestRect(r.X,r.Y,.003f,r.H),ConquestCanvas.Accent);
                c.Text(Names[i],r.X+.011f,r.Y+.008f,r.W-.021f,.79f,ColorFor(selected));
                c.Text(Details[i],r.X+.011f,r.Y+.038f,r.W-.021f,.61f,ConquestCanvas.Muted);
            }
        }

        private static VRageMath.Color ColorFor(bool active){return active?ConquestCanvas.Accent:VRageMath.Color.White;}
    }
}

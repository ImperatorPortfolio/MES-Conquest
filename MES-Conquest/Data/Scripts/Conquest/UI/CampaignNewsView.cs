using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRageMath;

namespace Conquest
{
    // Reads committed campaign events, independent of the current-round decision audit.
    internal sealed class CampaignNewsView
    {
        private enum Filter { News, All, Construction, Territory, Diplomacy, Economy, Significant, Intelligence, Military, Battle }
        private Filter filter;
        private readonly PoliticalSimulation simulation;
        private readonly CampaignData data;
        private readonly FactionRegistry factions;
        private readonly Action<CampaignEvent> focusEvent;
        private readonly List<CampaignEvent> news=new List<CampaignEvent>();
        private int revision=-1,page;
        private bool audit;
        private int perspective=-1;
        public void SetPerspective(int slot){if(slot==perspective)return;perspective=slot;audit=false;revision=-1;exportFeedback="";}
        private string exportFeedback="";
        private const int PageSize=8;
        private static readonly ConquestRect AuditToggle=new ConquestRect(.70f,.247f,.12f,.034f),
            Export=new ConquestRect(.83f,.247f,.12f,.034f),
            FilterButton=new ConquestRect(.70f,.284f,.25f,.032f),
            Previous=new ConquestRect(.70f,.79f,.12f,.04f),Next=new ConquestRect(.83f,.79f,.12f,.04f);
        private static readonly Color CriticalColor=new Color(244,111,100);
        public CampaignNewsView(PoliticalSimulation simulation,CampaignData data,FactionRegistry factions,Action<CampaignEvent> focusEvent)
        {this.simulation=simulation;this.data=data;this.factions=factions;this.focusEvent=focusEvent;}
        public void Reset(){revision=-1;page=0;exportFeedback="";news.Clear();}
        private bool Matches(CampaignEvent e)
        {
            if(!e.VisibleTo(perspective))return false;
            switch(filter)
            {
                case Filter.News:return e.Category!=CampaignEventCategory.Economy;
                case Filter.All:return true;
                case Filter.Construction:return e.Category==CampaignEventCategory.Construction;
                case Filter.Territory:return e.Category==CampaignEventCategory.Territory;
                case Filter.Diplomacy:return e.Category==CampaignEventCategory.Diplomacy;
                case Filter.Economy:return e.Category==CampaignEventCategory.Economy;
                case Filter.Intelligence:return e.Category==CampaignEventCategory.Intelligence;
                case Filter.Military:return e.Category==CampaignEventCategory.Military;
                case Filter.Battle:return e.Category==CampaignEventCategory.Battle;
                case Filter.Significant:return e.Severity!=CampaignEventSeverity.Routine;
                default:return false;
            }
        }
        private void Refresh()
        {
            if(revision==simulation.Revision)return;
            revision=simulation.Revision;page=0;news.Clear();
            if(!simulation.Started)return;
            for(int hour=simulation.Round;hour>=0;hour--)
            {
                var state=simulation.At(hour);if(state==null)continue;
                for(int i=state.Events.Count-1;i>=0;i--)
                    if(Matches(state.Events[i]))news.Add(state.Events[i]);
            }
        }
        private int Count {get{return audit?simulation.Current.Decisions.Count:news.Count;}}
        private int LastPage {get{return Math.Max(0,(Count-1)/PageSize);}}
        private static ConquestRect Row(int i){return new ConquestRect(.70f,.321f+i*.058f,.25f,.056f);}
        public bool Input(Vector2 cursor)
        {
            if(!simulation.Authorized||!simulation.Started)return false;
            Refresh();
            if(AuditToggle.Contains(cursor)){if(perspective<0){audit=!audit;page=0;}return true;}
            if(Export.Contains(cursor)){if(perspective<0)exportFeedback=simulation.ExportAudit();return true;}
            if(FilterButton.Contains(cursor)&&!audit)
            {filter=(Filter)(((int)filter+1)%10);revision=-1;Refresh();return true;}
            if(Previous.Contains(cursor)){page=Math.Max(0,page-1);return true;}
            if(Next.Contains(cursor)){page=Math.Min(LastPage,page+1);return true;}
            if(!audit)
                for(int i=0;i<PageSize&&page*PageSize+i<news.Count;i++)
                    if(Row(i).Contains(cursor))
                    {
                        var e=news[page*PageSize+i];
                        if(e.ActorSlot>=0)focusEvent(e);
                        return true;
                    }
            return false;
        }
        public void NotifyNew(int previousLatest)
        {
            if(!simulation.Authorized||simulation.Latest<=previousLatest)return;
            CampaignEvent best=null;int significant=0;
            for(int hour=previousLatest+1;hour<=simulation.Latest;hour++)
            {
                var state=simulation.At(hour);if(state==null)continue;
                foreach(var e in state.Events)
                {
                    if(e.Severity==CampaignEventSeverity.Routine||!e.VisibleTo(perspective))continue;
                    significant++;
                    if(best==null||(int)e.Severity>(int)best.Severity||e.Severity==best.Severity&&(e.Kind==CampaignEventKind.InstallationCaptured||best.Kind!=CampaignEventKind.InstallationCaptured))best=e;
                }
            }
            if(best==null)return;
            string message=(simulation.IsLive?"Live campaign: ":"Forecast: ")+best.Message+(significant>1?" (+"+(significant-1)+" updates)":"");
            MyAPIGateway.Utilities.ShowNotification(message,3500,best.Severity==CampaignEventSeverity.Critical?"Red":"White");
        }
        public void Draw(ConquestCanvas c)
        {
            if(!simulation.Authorized||!simulation.Started)return;
            Refresh();
            c.Text((audit?"AI DECISIONS":"CAMPAIGN NEWS")+" / "+Count,.70f,.213f,.25f,.84f,Color.White);
            c.Button(AuditToggle,audit?"Show news":"AI choices",audit,perspective<0);
            c.Button(Export,"Export log",false,perspective<0);
            if(audit)c.Text("Decision audit / round "+simulation.Round,.70f,.292f,.25f,.64f,ConquestCanvas.Muted);
            else c.Button(FilterButton,"Filter: "+filter);
            if(Count==0)c.Text("No matching events yet.",.70f,.334f,.25f,.66f,ConquestCanvas.Muted);
            for(int i=0;i<PageSize&&page*PageSize+i<Count;i++)
            {
                var row=Row(i);
                if(audit)c.Wrapped(simulation.Current.Decisions[page*PageSize+i],row.Inset(.006f,.006f),.63f,.017f,3,Color.White);
                else
                {
                    var e=news[page*PageSize+i];
                    Color actor=e.ActorSlot>=0&&e.ActorSlot<data.Territories.Count
                        ?factions.StarterColor(data.Territories[e.ActorSlot]):ConquestCanvas.Muted;
                    Color severity=e.Severity==CampaignEventSeverity.Critical?CriticalColor:
                        e.Severity==CampaignEventSeverity.Significant?ConquestCanvas.Gold:ConquestCanvas.Muted;
                    c.CommandRound(row,5,c.HasCursor&&row.Contains(c.Cursor)&&e.ActorSlot>=0?ConquestCanvas.Hover:ConquestCanvas.Surface*.75f);
                    c.Rect(new ConquestRect(row.X,row.Y+.004f,.003f,.045f),actor);
                    c.Text(e.TimeLabel+" / "+e.Category+" / "+e.Severity,row.X+.010f,row.Y+.003f,row.W-.017f,.58f,severity);
                    c.Wrapped(e.Message,new ConquestRect(row.X+.010f,row.Y+.022f,row.W-.017f,.034f),.68f,.016f,2,Color.White);
                }
                c.Rect(new ConquestRect(row.X,row.Y+row.H-.002f,row.W,.0006f),ConquestCanvas.Hairline);
            }
            c.Button(Previous,"< Newer",false,page>0);c.Button(Next,"Older >",false,page<LastPage);
            c.Text("Page "+(page+1)+"/"+(LastPage+1),.70f,.84f,.25f,.62f,ConquestCanvas.Muted);
            c.Text(string.IsNullOrEmpty(exportFeedback)?(audit?"Complete decisions in export.":"Select news to focus site, force or sighting."):exportFeedback,
                .70f,.877f,.25f,.58f,ConquestCanvas.Gold);
        }
    }
}

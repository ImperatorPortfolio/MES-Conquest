using Sandbox.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed partial class GalaxyCampaignScreen
    {
        private long mapScout,gestureScout,gestureWorld;
        private bool chartPress;
        private Vector2 chartPressPixel;
        private string scoutMapFeedback;

        private static bool IsOwnMapScout(GalaxyOperation op,int owner)
        {return op!=null&&op.Kind==GalaxyOperations.Scout&&owner>=0&&op.Owner==owner;}

        private GalaxyOperation SelectedMapScout(GalaxyCampaignSave s)
        {
            if(s==null||mapScout==0)return null;
            int owner=runtime.ReconOwner();
            var op=s.Operations.Find(x=>x.Id==mapScout&&x.World==body&&IsOwnMapScout(x,owner));
            return op==null||GalaxyExpeditions.HoldsCargo(s,mapScout)?null:op;
        }

        private void SelectMapScout(GalaxyOperation op)
        {
            mapScout=op.Id;
            dispatchScout=0;dispatchSweep=false;commandTarget=false;
            scoutMapFeedback=null;productionSite=0;rosterOpen=false;
        }

        private void ClearMapScout()
        {mapScout=0;scoutMapFeedback=null;}

        private void ResetChartGesture()
        {chartPress=false;dragging=false;gestureScout=0;}

        // Right-click orders are committed on release. Movement beyond the
        // physical-pixel threshold keeps right-drag panning even with a scout selected.
        private bool HandleChartGesture(Vector2 cursor,ConquestRect chart,PlanetMapViewport view,
            SystemMapCamera systemCamera,bool surface,bool allowOrders)
        {
            var input=MyAPIGateway.Input;
            var pixel=canvas.ToPixels(cursor);
            bool inside=chart.Contains(cursor);
            if(input.IsNewRightMousePressed()&&inside)
            {
                chartPress=true;dragging=false;lastBody=0;
                chartPressPixel=pixel;
                press=surface?Local(chart,cursor):pixel;
                pan=view.Origin;cameraOrigin=systemCamera.Centre;
                var selected=surface&&allowOrders?SelectedMapScout(runtime.State):null;
                gestureScout=selected==null?0:selected.Id;gestureWorld=body;
            }
            if(!chartPress)return false;
            if(input.IsRightMousePressed())
            {
                if(!dragging&&Vector2.DistanceSquared(pixel,chartPressPixel)>=36)dragging=true;
                if(dragging)
                {
                    if(surface)view.Pan(pan,Local(chart,cursor)-press);
                    else systemCamera.Drag(cameraOrigin,pixel-press);
                }
                return true;
            }
            bool simple=!dragging&&Vector2.DistanceSquared(pixel,chartPressPixel)<36;
            long id=gestureScout;
            ResetChartGesture();
            if(simple&&inside&&surface&&allowOrders&&id!=0&&body==gestureWorld&&mapScout==id)
            {
                var state=runtime.State;var scout=SelectedMapScout(state);
                if(scout!=null)
                {
                    dispatchScout=0;dispatchSweep=false;commandTarget=false;
                    scoutMapFeedback=runtime.OrderScoutFromMap(id,body,view.Direction(Local(chart,cursor)),false);
                    if(mode==Mode.Faction)commandResult=scoutMapFeedback;
                }
            }
            return true;
        }

        private void DrawScoutMapHelp(GalaxyCampaignSave s,ConquestRect box)
        {
            if(s==null)return;
            var scout=SelectedMapScout(s);
            if(scout==null&&runtime.OwnScout(body)==0)return;
            canvas.CommandPanel(box);
            if(scout==null)
            {
                canvas.Text("SCOUT ORDERS",box.X+.008f,box.Y+.005f,box.W-.016f,.53f,CommandBlue);
                canvas.Text("Left-click the scout / Right-click a destination",box.X+.008f,box.Y+.026f,box.W-.016f,.50f,Muted);
                return;
            }
            int phase=GalaxyScout.Phase(scout);
            canvas.Text("SCOUT #"+scout.Id+"  /  "+(GalaxyScout.Range(scout)/1000).ToString("0")+" KM PER LEG  /  "+CommandShortStatus(scout,s.Turn),
                box.X+.008f,box.Y+.005f,box.W-.016f,.53f,CommandBlue);
            string hint=phase==GalaxyScout.Ready?
                (string.IsNullOrEmpty(scoutMapFeedback)?"Right-click a point to survey  /  Drag to pan":scoutMapFeedback):
                runtime.ScoutCrewStatus(scout.World,scout.Owner,scout.Id)+"  /  "+runtime.ScoutMapFlightStatus(scout);
            canvas.Text(hint,box.X+.008f,box.Y+.026f,box.W-.016f,.50f,Color.White);
        }
    }
}

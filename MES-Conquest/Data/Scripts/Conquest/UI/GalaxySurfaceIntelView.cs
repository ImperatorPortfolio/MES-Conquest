using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    internal sealed partial class GalaxyCampaignScreen
    {
        private GalaxyFogView paintedIntel;
        private int paintedIntelRevision=-1;
        private bool paintedWithFog=true;
        private int[] trueSurface;

        private void UpdateFoggedAtlas(GalaxyCampaignSave s,GalaxyWorld world,bool force=false)
        {
            if(world==null||trueSurface==null){runs.Clear();commandOwnership=null;paintedIntel=null;return;}
            var intel=runtime.SurfaceIntel(world.Id);
            bool fog=runtime.SurfaceFogEnabled;
            if(!force&&fog==paintedWithFog&&(!fog||intel==paintedIntel&&intel.Revision==paintedIntelRevision))return;
            paintedWithFog=fog;
            paintedIntel=intel;paintedIntelRevision=intel.Revision;
            var pixels=trueSurface;
            if(fog)
            {
                pixels=new int[trueSurface.Length];
                for(int y=0;y<MapH;y++)for(int x=0;x<MapW;x++)
                {
                    int i=y*MapW+x;
                    pixels[i]=intel.Pixel(x,y,trueSurface[i]);
                }
            }
            commandOwnership=pixels;
            runs.Clear();
            for(int y=0;y<MapH;y++)
            {
                int x=0;
                while(x<MapW)
                {
                    int owner=pixels[y*MapW+x];if(owner==-1){x++;continue;}
                    bool edge=owner>=0&&Edge(pixels,x,y,owner);
                    int n=x+1;
                    while(n<MapW&&pixels[y*MapW+n]==owner&&(owner>=0&&Edge(pixels,n,y,owner))==edge)n++;
                    runs.Add(new Run{X=x,Y=y,Len=n-x,Owner=owner,Edge=edge});x=n;
                }
            }
            RefreshKnownFactions(s,world,intel);
        }

        private void RefreshKnownFactions(GalaxyCampaignSave s,GalaxyWorld w,GalaxyFogView intel)
        {
            localSlots.Clear();
            if(!runtime.SurfaceFogEnabled)
                localSlots.AddRange(GalaxyOpeningPopulation.Slots(w));
            foreach(var h in s.Sites)if(h.World==w.Id&&h.Owner==runtime.ReconOwner()&&!localSlots.Contains(h.Owner))
            {localSlots.Add(h.Owner);break;}
            foreach(var seen in intel.Memory.Contacts)
                if(seen.Owner>=0&&seen.Owner<s.Factions.Count&&!localSlots.Contains(seen.Owner))localSlots.Add(seen.Owner);
            localSlots.Sort((a,b)=>string.CompareOrdinal(s.Factions[a].Tag,s.Factions[b].Tag));
            page=Math.Min(page,LastPage());
        }

        private string SurfaceIntelLabel(GalaxyCampaignSave s,GalaxyWorld world,Vector3D direction,out string detail)
        {
            var intel=runtime.SurfaceIntel(world.Id);
            int sector=TerritorialControl.Region(direction);
            detail=null;
            bool fog=runtime.SurfaceFogEnabled;
            if(!fog||intel.IsLive(direction))
            {
                int slot=world.Control[sector];
                var fight=GalaxyFronts.Conflict(s,world.Id,sector);
                if(fight!=null)
                {
                    var h=GalaxyFronts.Site(s,world.Id,sector);
                    if(!fog||intel.IsLive(h==null?TerritorialControl.Centre(sector):h.Position-world.Centre))
                        detail="Contested by "+s.Factions[fight.Attacker].Tag+" / Hold "+fight.Progress;
                }
                if(detail==null)detail=runtime.SectorReport(world.Id,sector);
                return (fog?"LIVE / ":"ADMIN VIEW / ")+(slot>=0&&slot<s.Factions.Count?s.Factions[slot].Name:"Unclaimed");
            }
            int known=intel.Known(direction);
            if(known==GalaxyFogView.Unknown)return "UNEXPLORED / Territory and contacts unknown";
            detail=runtime.SectorReport(world.Id,sector);
            return "LAST KNOWN / "+(known>=0&&known<s.Factions.Count?s.Factions[known].Name:"Unclaimed when seen");
        }

        private void AddIntelMarkers(GalaxyFogView intel,Rectangle bounds,ConquestRect chart,PlanetMapViewport view)
        {
            foreach(var record in intel.Memory.Contacts)
            {
                bool live=intel.IsLive(record.Direction);
                if(live&&record.Kind<2)continue;
                if(record.Kind==3&&runtime.State.Turn-record.Turn>12)continue;
                if(record.Kind==1&&view.Zoom<GalaxyMapSymbols.UnitDetailZoom)continue;
                var shape=record.Kind==0?AtlasSymbol.Facility:record.Kind==1?AtlasSymbol.Troops:AtlasSymbol.Prospector;
                AddMarker(new PlanetMarker{Shape=shape,Radius=record.Kind>=2?7:4,Colour=live?CommandOrange:new Color(117,135,150),
                    Intel=record,HistoricIntel=!live},record.Direction,bounds,chart,view);
            }
        }

        private void AddAdminSieges(GalaxyCampaignSave s,GalaxyWorld world,Rectangle bounds,ConquestRect chart,PlanetMapViewport view)
        {
            foreach(var siege in s.Sieges)
            {
                if(siege.World!=world.Id)continue;
                var h=GalaxyFronts.Site(s,world.Id,siege.Cell);
                var direction=h==null?TerritorialControl.Centre(siege.Cell):h.Position-world.Centre;
                var item=new GalaxyFogContact{Name="Contested sector "+(siege.Cell+1),Kind=2,Turn=siege.Updated,
                    Detail=s.Factions[siege.Attacker].Tag+" vs "+s.Factions[siege.Defender].Tag+" / Hold "+siege.Progress};
                AddMarker(new PlanetMarker{Shape=AtlasSymbol.Prospector,Radius=7,Colour=CommandOrange,Intel=item},
                    direction,bounds,chart,view);
            }
        }

        private void DrawScoutPlot(GalaxyCampaignSave s,GalaxyWorld w,ConquestRect chart,PlanetMapViewport view)
        {
            if(w==null)return;
            int owner=runtime.ReconOwner();
            foreach(var op in s.Operations)
            {
                if(!IsOwnMapScout(op,owner)||op.World!=w.Id||op.Target<0||GalaxyExpeditions.HoldsCargo(s,op.Id))continue;
                int phase=GalaxyScout.Phase(op);
                if(phase==GalaxyScout.Ready||phase==GalaxyScout.Service)continue;
                var from=runtime.PhysicalDirection(op,w,s.Turn);
                bool returning=phase==GalaxyScout.Return;
                bool fort=GalaxyScout.SupplyStop(op);
                var target=GalaxyScout.FlightGoal(op,w.Centre);
                if(from.LengthSquared()<.1||target.LengthSquared()<.1)continue;
                double length=ForecastFrontier.Distance(from,target,w.Radius);
                var col=returning?CommandGreen:CommandBlue;
                Vector2 prior;
                bool visible=view.Project(PlanetMapProjection.Coordinates(from),chart,out prior);
                float carry=0;
                if(length>.1)
                {
                    for(int i=1;i<=32;i++)
                    {
                        Vector2 next;
                        var direction=i==32?target:ForecastFrontier.AtDistance(from,target,length*i/32,w.Radius);
                        bool within=view.Project(PlanetMapProjection.Coordinates(direction),chart,out next);
                        if((within||visible)&&Math.Abs(next.X-prior.X)<chart.W*.45f)
                            DrawScoutDots(canvas.ToPixels(prior),canvas.ToPixels(next),col,ref carry);
                        else carry=0;
                        prior=next;visible=within;
                    }
                }
                else visible=view.Project(PlanetMapProjection.Coordinates(target),chart,out prior);
                if(visible)DrawScoutDestination(prior,chart,col,returning,fort);
            }
        }

        private void DrawScoutDots(Vector2 a,Vector2 b,Color colour,ref float carry)
        {
            var vector=b-a;float length=vector.Length();
            if(length<.1f)return;
            var step=vector/length;
            const float spacing=9f;
            float offset=carry;
            while(offset<length)
            {
                var point=a+step*offset;
                canvas.FillPixels(new Rectangle((int)point.X-1,(int)point.Y-1,3,3),colour*.90f);
                offset+=spacing;
            }
            carry=offset-length;
        }

        private void DrawScoutDestination(Vector2 at,ConquestRect chart,Color colour,bool returning,bool fort)
        {
            var tip=canvas.ToPixels(at);
            var head=tip-new Vector2(0,12);
            canvas.Marker(canvas.FromPixels(head),6,ConquestCanvas.Ink,false);
            canvas.RingPixels(head,6,colour);
            CommandStroke(tip,colour,-5,-9,0,0,5,-9);
            canvas.FillPixels(new Rectangle((int)head.X-1,(int)head.Y-1,3,3),colour);
            float x=at.X+.010f;
            if(x+.105f>chart.X+chart.W)x=at.X-.115f;
            float y=at.Y-.028f;
            if(y<chart.Y+.003f)y=at.Y+.006f;
            canvas.MapLabel(fort?"Frontier Fort / Resupply":returning?"Scout Pad":"Survey destination",new Vector2(x,y),.105f,colour);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.ModAPI;
using VRage.Utils;
using VRageMath;

namespace Conquest
{
    internal sealed partial class GalaxyCampaignScreen : MyModScreen
    {
        private enum Mode{System,Planet,Faction,Settings}
        private Mode mode;
        private readonly GalaxyCampaignRuntime runtime;
        private readonly ConquestCanvas canvas=new ConquestCanvas();
        private readonly SystemMapCamera camera=new SystemMapCamera();
        private readonly PlanetMapViewport viewport=new PlanetMapViewport();
        private readonly SystemGlobe globe=new SystemGlobe();
        private readonly List<Run> runs=new List<Run>();
        private readonly GalaxyAtlas systemAtlas=new GalaxyAtlas();
        private PlanetGeography geography;
        private long geographyBody;
        private CampaignState projection;
        private List<GalaxyBorderMap.Pin> sampledSites=new List<GalaxyBorderMap.Pin>();
        private List<GalaxyBorderMap.Pin> paintedSites=new List<GalaxyBorderMap.Pin>();
        private GalaxyCampaignSave painted;
        private long body,paintedBody,lastBody,lastClick;
        private int page,fitBodies,voyageKind,voyageCell=-1;
        private long dispatchScout,productionSite,voyageSite;
        private bool dispatchSweep;
        private List<int> localSlots=new List<int>();
        private bool dragging,fitted,rosterOpen;
        private Vector2 press,pan,lastPickPixel;
        private Vector2D cameraOrigin;
        private const int PageSize=9,MapW=GalaxyBorderMap.Width,MapH=GalaxyBorderMap.Height,InfluenceFlag=GalaxyBorderMap.Influence;
        private static readonly ConquestRect SystemTab=new ConquestRect(.465f,.072f,.104f,.029f),
            PlanetTab=new ConquestRect(.575f,.072f,.115f,.029f),FactionTab=new ConquestRect(.696f,.072f,.103f,.029f),
            SettingsTab=new ConquestRect(.805f,.072f,.089f,.029f),
            AtlasChart=new ConquestRect(.029f,.196f,.942f,.651f),
            FitButton=new ConquestRect(.890f,.119f,.035f,.040f),Centre=new ConquestRect(.934f,.119f,.035f,.040f),
            RosterButton=new ConquestRect(.846f,.119f,.035f,.040f),FactionPopup=new ConquestRect(.666f,.169f,.280f,.553f),
            Back=new ConquestRect(.752f,.667f,.035f,.035f),Next=new ConquestRect(.847f,.667f,.035f,.035f),
            Toggle=new ConquestRect(.532f,.303f,.422f,.045f),Step=new ConquestRect(.532f,.371f,.422f,.045f),
            WideSetting=new ConquestRect(.045f,.301f,.421f,.045f),
            AdminFogToggle=new ConquestRect(.532f,.756f,.422f,.045f),
            Dispatch=new ConquestRect(.583f,.120f,.078f,.038f),
            Recall=new ConquestRect(.670f,.120f,.067f,.038f),ReconGPS=new ConquestRect(.746f,.120f,.083f,.038f);
        private bool wideWorkspace=true;
        private float appliedWorkspaceWidth=1f;
        private static readonly ConquestRect ProductionPopup=new ConquestRect(.635f,.200f,.304f,.526f),
            ProductionClose=new ConquestRect(.892f,.214f,.034f,.036f);
        private static readonly ConquestRect CancelVoyage=new ConquestRect(.730f,.758f,.163f,.042f),
            ConfirmVoyageBox=new ConquestRect(.636f,.639f,.298f,.175f),ConfirmVoyageButton=new ConquestRect(.655f,.756f,.113f,.042f),
            BackVoyage=new ConquestRect(.780f,.756f,.136f,.042f);
        private ConquestRect map=AtlasChart;
        private static ConquestRect Row(int i){return new ConquestRect(.677f,.220f+i*.048f,.257f,.043f);}
        private struct Run{public int X,Y,Len,Owner;public bool Edge;}
        private static readonly Color[] colours={
            new Color(240,110,94),new Color(102,177,244),new Color(99,212,137),new Color(245,195,82),
            new Color(181,133,242),new Color(61,216,215),new Color(242,143,65),new Color(230,102,168),
            new Color(164,216,72),new Color(142,147,250),new Color(221,210,113),new Color(105,195,160),
            new Color(245,159,167),new Color(83,141,203),new Color(179,132,88),new Color(197,211,228),
            new Color(164,157,92),new Color(233,133,224),new Color(99,164,103),new Color(239,185,149),
            new Color(124,198,231),new Color(202,164,115),new Color(100,185,171),new Color(198,166,247),
            new Color(241,201,156),new Color(135,184,114),new Color(179,149,208),new Color(224,229,159),
            new Color(212,154,172),new Color(115,142,201),new Color(167,209,204),new Color(218,153,95)};
        private Color[] mapColours=colours;
        private Color Tint(int i){return mapColours[i%mapColours.Length];}
        private static Color Muted=ConquestCanvas.Muted;

        internal GalaxyCampaignScreen(GalaxyCampaignRuntime runtime)
            :base("Conquest.SystemCampaign",new Vector2(.5f),new Vector2(.995f,.945f),Vector4.One)
        {
            this.runtime=runtime;EnabledBackgroundFade=true;CloseOnEscape=true;
            CloseButtonEnabled=true;DrawMouseCursor=true;PausesGameInSinglePlayer=false;
        }

        protected override void OnOpened()
        {
            canvas.Prepare();ApplyWorkspaceWidth();
            // The runtime reuses this screen. Keep the tab, planet and cameras;
            // clear only transient interactions so reopening cannot resume an order.
            page=0;rosterOpen=false;ResetChartGesture();lastBody=0;dispatchScout=0;
            productionSite=0;voyageSite=0;voyageCell=-1;commandTarget=false;
            if(Body()==null)
            {
                body=runtime.PreferredBody;
                viewport.Reset();
            }
            if(!fitted||fitBodies!=runtime.Bodies.Count)Reset();
            if(mode==Mode.Settings)runtime.RefreshFogAccess();
            OnLayoutChanged();
        }

        protected override void OnLayoutChanged()
        {
            map=AtlasChart;ApplyWorkspaceWidth();FitCommandProjection();
        }

        private void ApplyWorkspaceWidth()
        {
            canvas.SetWorkspaceWidth(wideWorkspace);
            if(Math.Abs(canvas.WidthFactor-appliedWorkspaceWidth)<.001f)return;
            appliedWorkspaceWidth=canvas.WidthFactor;
            FitCommandProjection();
            // The stored centre and zoom remain intact across layout changes.
        }

        private SystemConquestCatalog.Body Body()
        {foreach(var b in runtime.Bodies)if(b.Id==body)return b;return null;}

        private void Reset()
        {
            Vector2D lo=new Vector2D(double.MaxValue),hi=new Vector2D(double.MinValue);
            foreach(var b in runtime.Bodies)
            {
                var point=Coordinates(b);lo=Vector2D.Min(lo,point);hi=Vector2D.Max(hi,point);
            }
            if(runtime.Bodies.Count==0){lo=Vector2D.Zero;hi=Vector2D.Zero;}
            var state=runtime.State;var region=state==null?null:state.Space;
            if(GalaxySpaceControl.Valid(region))
            {
                lo=new Vector2D(region.Left,region.Top);hi=lo+new Vector2D(region.Span);
            }
            var r=canvas.Pixels(AtlasChart);
            camera.Fit(lo,hi,new Vector2(r.Width,r.Height));fitted=runtime.Bodies.Count>0;
            fitBodies=runtime.Bodies.Count;viewport.Reset();
        }

        protected override void OnUpdate(bool hasFocus)
        {
            if(!hasFocus)return;ApplyWorkspaceWidth();
            if(mode==Mode.Planet||mode==Mode.Faction&&!commandOrbit)UpdateTerrain();
            if((!fitted||fitBodies!=runtime.Bodies.Count)&&runtime.Bodies.Count>0)Reset();
            if(Body()==null&&runtime.Bodies.Count>0)body=runtime.PreferredBody;
            var state=runtime.State;
            systemAtlas.Refresh(state==null?null:state.Space);
            var world=state==null?null:GalaxyCampaignRules.Find(state,body);
            if(painted==state&&paintedBody==body)
            {
                if((mode!=Mode.Planet&&mode!=Mode.Faction)||!SampleSurfaceSites(state,world))
                {
                    globe.Update(runtime.SurfaceFogEnabled?null:projection,false,mapColours);
                    if(mode==Mode.Planet||mode==Mode.Faction&&!commandOrbit)UpdateFoggedAtlas(state,world);
                    if(rosterOpen&&world!=null)RefreshKnownFactions(state,world,runtime.SurfaceIntel(world.Id));
                    UpdateCommandOverlay(state);return;
                }
            }
            else SampleSurfaceSites(state,world);
            var priorSites=paintedSites;paintedSites=sampledSites;sampledSites=priorSites;
            painted=state;paintedBody=body;
            projection=world==null?null:GalaxyCampaignRules.Cartography(state,world);
            mapColours=state==null?colours:new Color[state.Factions.Count];
            if(state!=null)for(int i=0;i<state.Factions.Count;i++)
                mapColours[i]=GalaxyCampaignRules.SpecialEnemy(state.Factions[i])?new Color(246,74,83):colours[(i<20?(i+1)%20:i%colours.Length)];
            // System planets are geography, not a second view into unobserved surface ownership.
            globe.Update(runtime.SurfaceFogEnabled?null:projection,false,mapColours);
            trueSurface=projection==null?null:GalaxyBorderMap.Paint(state,world,paintedSites);
            UpdateFoggedAtlas(state,world,true);
            UpdateCommandOverlay(state);
        }

        private bool SampleSurfaceSites(GalaxyCampaignSave state,GalaxyWorld world)
        {
            GalaxyBorderMap.CollectPins(runtime,state,world,sampledSites);
            return !GalaxyBorderMap.SamePins(sampledSites,paintedSites);
        }
        private void UpdateTerrain()
        {
            if(geographyBody!=body){ClearTerrain();geographyBody=body;}
            if(geography==null&&body!=0)geography=runtime.Terrain(body);
            if(geography!=null)geography.Step(768);
        }
        internal void ClearTerrain()
        {if(geography!=null){geography.Dispose();geography=null;}geographyBody=0;commandOverlay.Clear();}

        private static bool Edge(int[] values,int x,int y,int owner)
        {
            int p=y*MapW+x;
            return values[y*MapW+(x+1)%MapW]!=owner||values[y*MapW+(x+MapW-1)%MapW]!=owner||
                y>0&&values[p-MapW]!=owner||y<MapH-1&&values[p+MapW]!=owner;
        }

        private static Vector2D Coordinates(SystemConquestCatalog.Body b){return new Vector2D(b.Centre.X,b.Centre.Z);}
        private static Vector2 CentreOf(Rectangle r){return new Vector2(r.X+r.Width*.5f,r.Y+r.Height*.5f);}
        private static Vector2 Local(ConquestRect r,Vector2 p){return new Vector2((p.X-r.X)/r.W,(p.Y-r.Y)/r.H);}
        private void Switch(Mode m){commandTarget=false;mode=m;page=0;rosterOpen=false;ResetChartGesture();lastBody=0;dispatchScout=0;dispatchSweep=false;productionSite=0;}

        private void Pick(long id,Vector2 pixel)
        {
            body=id;lastBody=id;lastClick=DateTime.UtcNow.Ticks;lastPickPixel=pixel;
        }

        internal static bool IsChartDoubleClick(long last,long then,long now,Vector2 a,Vector2 b)
        {return Vector2.DistanceSquared(a,b)<=81&&SystemConquestView.IsDoubleClick(last,then,last,now);}

        protected override void OnHandleInput()
        {
            Vector2 cursor;var input=MyAPIGateway.Input;
            if(input==null||!canvas.TryCursor(out cursor))return;
            bool click=input.IsNewLeftMousePressed();
            if(click)
            {
                if(voyageSite!=0&&VoyageInput(cursor))return;
                if(SystemTab.Contains(cursor)){voyageCell=-1;Switch(Mode.System);return;}
                if(PlanetTab.Contains(cursor)&&body!=0){voyageCell=-1;Switch(Mode.Planet);return;}
                if(FactionTab.Contains(cursor)){voyageSite=0;voyageCell=-1;Switch(Mode.Faction);return;}
                if(SettingsTab.Contains(cursor)){voyageSite=0;voyageCell=-1;runtime.RefreshFogAccess();Switch(Mode.Settings);return;}
                if(mode==Mode.Settings)
                {
                    if(WideSetting.Contains(cursor)){wideWorkspace=!wideWorkspace;ApplyWorkspaceWidth();}
                    else if(runtime.CanManageFog&&AdminFogToggle.Contains(cursor))
                    {
                        runtime.ToggleSurfaceFog();
                        markerState=null;
                    }
                    else if(runtime.CanAdmin){if(Toggle.Contains(cursor))runtime.ToggleClock();if(Step.Contains(cursor))runtime.StepAdmin();}
                    return;
                }
                if(mode==Mode.Faction){HandleCommandInput(cursor,true);return;}
                if(mode==Mode.Planet)
                {
                    long scout=runtime.OwnScout(body);
                    if(scout!=0&&Dispatch.Contains(cursor)){dispatchScout=dispatchScout==scout?0:scout;dispatchSweep=false;return;}
                    if(scout!=0&&Recall.Contains(cursor)){dispatchScout=0;runtime.RecallScout(scout);return;}
                    if(scout!=0&&ReconGPS.Contains(cursor)){runtime.ScoutReportWaypoint(scout);return;}
                }
                if(mode==Mode.Planet&&productionSite!=0&&ProductionInput(cursor))return;
                if(FitButton.Contains(cursor)){Reset();return;}
                if(Centre.Contains(cursor)){FindMe();return;}
                if(mode==Mode.Planet&&RosterButton.Contains(cursor)){rosterOpen=!rosterOpen;dragging=false;return;}
                if(mode==Mode.Planet&&rosterOpen)
                {
                    if(Back.Contains(cursor)){page=Math.Max(0,page-1);return;}
                    if(Next.Contains(cursor)){page=Math.Min(LastPage(),page+1);return;}
                    if(!FactionPopup.Contains(cursor))rosterOpen=false;
                    return;
                }
            }
            if(mode==Mode.Faction){HandleCommandInput(cursor,false);return;}
            if(mode==Mode.Settings)return;
            if(mode==Mode.Planet&&rosterOpen&&FactionPopup.Contains(cursor))
            {
                ResetChartGesture();
                int steps=input.DeltaMouseScrollWheelValue();
                if(steps!=0)page=Math.Max(0,Math.Min(LastPage(),page-Math.Sign(steps)));
                return;
            }
            var rect=mode==Mode.Planet?map:AtlasChart;
            var px=canvas.ToPixels(cursor);
            bool canOrder=voyageSite==0&&!rosterOpen&&(productionSite==0||!ProductionPopup.Contains(cursor));
            if(HandleChartGesture(cursor,rect,viewport,camera,mode==Mode.Planet,canOrder))return;
            if(!rect.Contains(cursor))return;
            int wheel=input.DeltaMouseScrollWheelValue();
            if(wheel!=0)
            {
                lastBody=0;
                if(mode==Mode.Planet)viewport.ChangeZoom(Math.Sign(wheel),Local(rect,cursor));
                else camera.ChangeZoom(Math.Sign(wheel),px,CentreOf(canvas.Pixels(rect)));
            }
            if(click&&mode==Mode.Planet&&voyageSite!=0)
            {
                voyageCell=TerritorialControl.Region(viewport.Direction(Local(rect,cursor)));return;
            }
                        if(click&&mode==Mode.Planet&&dispatchScout!=0)
            {
                long scout=dispatchScout;dispatchScout=0;
                runtime.ScoutOrder(scout,body,viewport.Direction(Local(rect,cursor)),dispatchSweep);dispatchSweep=false;return;
            }
            if(click&&mode==Mode.Planet&&runtime.State!=null)
            {
                PlanetMarker marker;
                if(TryPickMarker(runtime.State,px,out marker))
                {
                    if(IsOwnMapScout(marker.Operation,runtime.ReconOwner())){SelectMapScout(marker.Operation);return;}
                    ClearMapScout();
                    if(marker.Headquarters!=null)runtime.Waypoint(marker.Headquarters);
                    else if(marker.Market!=null)runtime.MarketWaypoint(marker.Market);
                    else if(marker.Operation!=null)
                    {
                        runtime.OperationWaypoint(marker.Operation);
                        var op=marker.Operation;
                        if(GalaxyOperations.Facility(op)&&op.Owner==runtime.ReconOwner()&&
                            GalaxyProduction.Producer((InstallationKind)op.Kind))
                        {productionSite=op.Id;rosterOpen=false;}
                    }
                }
                else ClearMapScout();
            }
            if(click&&mode==Mode.System)
            {
                if(IsChartDoubleClick(lastBody,lastClick,DateTime.UtcNow.Ticks,lastPickPixel,px))
                {Switch(Mode.Planet);viewport.Reset();return;}
                var hit=systemAtlas.Hit(camera,canvas.Pixels(rect),runtime.Bodies,body,px);
                if(hit!=null&&voyageSite!=0)
                {body=hit.Id;voyageCell=-1;Switch(Mode.Planet);viewport.Reset();return;}
                if(hit!=null)Pick(hit.Id,px);else lastBody=0;
            }
        }

        private int LastPage()
        {
            int count=mode==Mode.Planet?localSlots.Count:0;
            return Math.Max(0,(count-1)/PageSize);
        }

        protected override void OnDraw(float transitionAlpha)
        {
            canvas.Alpha=transitionAlpha;Vector2 cursor=Vector2.Zero;
            canvas.HasCursor=HasFocus&&canvas.TryCursor(out cursor);canvas.Cursor=cursor;
            var s=runtime.State;var b=Body();
            DrawWorkspaceHeader(s,b);
            if(mode==Mode.Faction){DrawFactionManagement(s);return;}
            if(mode==Mode.Settings){DrawSettings(s);return;}
            if(mode==Mode.System)
            {
                DrawSystem();
            }
            else
            {
                DrawPlanet(s);
                RosterIcon();
                if(rosterOpen)DrawFactionPopup(s);
                else DrawProduction(s);
            }
            Icon(FitButton,false);Icon(Centre,true);
            if(s==null)canvas.Text(runtime.Status+"  /  "+runtime.Surveyed+" HQs",.600f,.898f,.343f,.60f,Muted);
            if(voyageSite!=0)DrawVoyagePicker(s);
            DrawHover(s);
        }

        private void DrawWorkspaceHeader(GalaxyCampaignSave s,SystemConquestCatalog.Body selected)
        {
            canvas.WorkspaceShell();
            var native=runtime.NativePlayerFaction();
            var badge=new ConquestRect(.024f,.030f,.053f,.063f);
            canvas.CommandPanel(badge);
            CommandCentered(native==null?"CQ":native.Tag,badge,.84f,Color.White);
            canvas.Text("CONQUEST / "+(mode==Mode.Faction?"FACTION COMMAND":mode==Mode.Planet?"PLANET MAP":
                mode==Mode.Settings?"SETTINGS":"SYSTEM MAP"),.090f,.027f,.455f,1.00f,Color.White);
            canvas.Text(native==null?"Strategic command":native.Name,.091f,.066f,.349f,.66f,CommandDim);
            if(mode==Mode.Faction)
            {
                int owner=runtime.ReconOwner();
                RefreshCommand(s,owner);
                CommandStatPanel(.563f,.110f,"Credits",owner>=0&&s!=null?CommandNumber(s.Factions[owner].Credits):"--",ConquestCanvas.Gold,"credits");
                CommandStatPanel(.676f,.096f,"Ore stored",owner>=0?CommandNumber(commandOre):"--",CommandBlue,"cargo");
                CommandStatPanel(.775f,.102f,"Components",owner>=0?CommandNumber(commandParts):"--",Color.White,"facility");
            }
            else canvas.Text(s==null?"Surveying founding sites":s.Winner>=0?"Victor: "+s.Factions[s.Winner].Tag:
                (s.AutoAdvance?"Live":"Paused")+"  /  Turn "+s.Turn+"  /  "+s.Factions.Count+" factions",
                .563f,.039f,.350f,.64f,CommandDim);
            canvas.Button(SystemTab,"System Map",mode==Mode.System);
            canvas.Button(PlanetTab,"Planet Map",mode==Mode.Planet,selected!=null);
            canvas.Button(FactionTab,"Faction",mode==Mode.Faction);
            canvas.Button(SettingsTab,"Settings",mode==Mode.Settings);
        }

        private void DrawAtlasFrame()
        {
            canvas.CommandPanel(new ConquestRect(.019f,.113f,.962f,.740f));
            canvas.CommandPanel(new ConquestRect(.019f,.862f,.962f,.072f));
        }

        private void DrawAtlasShade(ConquestRect chart)
        {
            canvas.CommandFade(new ConquestRect(chart.X,chart.Y,chart.W,.025f),new Color(5,11,20,104),true);
            canvas.CommandFade(new ConquestRect(chart.X,chart.Y+chart.H-.052f,chart.W,.052f),new Color(5,11,20,134),false);
        }

        private void DrawSystem()
        {
            DrawAtlasFrame();
            canvas.Text("STRATEGIC ATLAS    /    X-Z PROJECTION",.035f,.130f,.476f,.65f,new Color(153,177,200));
            canvas.Text(camera.Zoom.ToString("0.#",CultureInfo.InvariantCulture)+"x",.531f,.130f,.040f,.57f,Muted);
            systemAtlas.Draw(canvas,AtlasChart,camera,runtime.Bodies,body,globe,painted,Tint);
            DrawAtlasShade(AtlasChart);
            if(runtime.State!=null)
            {
                DrawExpeditionTracks(runtime.State);DrawOrbitalGuards(runtime.State);
            }
            if(runtime.State!=null)
            {
                var point=runtime.PlayerPosition;
                var pixel=camera.Project(new Vector2D(point.X,point.Z),CentreOf(canvas.Pixels(AtlasChart)));
                var r=canvas.Pixels(AtlasChart);
                if(pixel.X>=r.Left&&pixel.X<r.Right&&pixel.Y>=r.Top&&pixel.Y<r.Bottom)
                    using(canvas.Clip(AtlasChart))
                        PlayerPin(canvas.FromPixels(pixel),AtlasChart);
            }
            Legend(.059f,"Faction control",new Color(85,139,174));
            Legend(.195f,"Contested",GalaxyAtlas.Contested);
            Legend(.304f,"Unclaimed",new Color(44,55,67));
            if(runtime.State!=null)canvas.Text("YOU: "+runtime.LocationText,.448f,.876f,.480f,.60f,ConquestCanvas.Accent);
        }

        private bool ExpeditionVisible(GalaxyCampaignSave s,GalaxyExpedition r)
        {
            int own=runtime.ReconOwner();
            return GalaxyExpeditions.Open(r)&&(runtime.CanAdmin||own>=0&&(r.Owner==own||s.Diplomacy[own*s.Factions.Count+r.Owner]>0));
        }

        private void DrawOrbitalGuards(GalaxyCampaignSave s)
        {
            int own=runtime.ReconOwner();
            var chart=canvas.Pixels(AtlasChart);
            using(canvas.Clip(AtlasChart))
            foreach(var op in s.Operations)
            {
                if(!GalaxyOrbitalGuard.OrbitalCraft(op)||op.GuardWorld==0||op.GuardTurn<s.Turn-1||
                    !runtime.CanAdmin&&(own<0||own!=op.Owner&&s.Diplomacy[own*s.Factions.Count+op.Owner]<=0))continue;
                var pixel=camera.Project(new Vector2D(op.GuardPosition.X,op.GuardPosition.Z),CentreOf(chart));
                if(pixel.X<chart.Left||pixel.X>=chart.Right||pixel.Y<chart.Top||pixel.Y>=chart.Bottom)continue;
                canvas.RingPixels(pixel,GalaxyOrbitalGuard.Tender(op)?7:5,Tint(op.Owner));
            }
        }

        private void DrawExpeditionTracks(GalaxyCampaignSave s)
        {
            var chart=canvas.Pixels(AtlasChart);
            using(canvas.Clip(AtlasChart))
            foreach(var route in s.Expeditions)
            {
                Vector3D point;
                if(!ExpeditionVisible(s,route)||!runtime.TryNpcVoyagePosition(route.Id,out point)&&!GalaxyExpeditions.Track(s,route,runtime.ExpeditionRoundFraction,out point))continue;
                var pixel=camera.Project(new Vector2D(point.X,point.Z),CentreOf(chart));
                if(pixel.X<chart.Left||pixel.X>=chart.Right||pixel.Y<chart.Top||pixel.Y>=chart.Bottom)continue;
                Color ink=Tint(route.Owner);
                canvas.LinePixels(pixel+new Vector2(0,-5),pixel+new Vector2(5,0),ink);
                canvas.LinePixels(pixel+new Vector2(5,0),pixel+new Vector2(0,5),ink);
                canvas.LinePixels(pixel+new Vector2(0,5),pixel+new Vector2(-5,0),ink);
                canvas.LinePixels(pixel+new Vector2(-5,0),pixel+new Vector2(0,-5),ink);
            }
        }

        private void Legend(float x,string label,Color color)
        {
            canvas.CommandRound(new ConquestRect(x,.882f,.008f,.009f),3,color);
            canvas.Text(label,x+.014f,.874f,.123f,.58f,Muted);
        }

        private void Icon(ConquestRect box,bool centre)
        {
            bool over=canvas.HasCursor&&box.Contains(canvas.Cursor);
            bool enabled=!centre||runtime.State!=null;
            canvas.Button(box,"",false,enabled);
            var pixel=CentreOf(canvas.Pixels(box));
            Color tint=!enabled?Muted*.48f:over?ConquestCanvas.Accent:new Color(205,226,240);
            if(centre)
            {
                canvas.RingPixels(pixel,6,tint);
                canvas.LinePixels(pixel+new Vector2(-12,0),pixel+new Vector2(-5,0),tint);
                canvas.LinePixels(pixel+new Vector2(5,0),pixel+new Vector2(12,0),tint);
                canvas.LinePixels(pixel+new Vector2(0,-12),pixel+new Vector2(0,-5),tint);
                canvas.LinePixels(pixel+new Vector2(0,5),pixel+new Vector2(0,12),tint);
            }
            else for(int x=-1;x<=1;x+=2)for(int y=-1;y<=1;y+=2)
            {
                Vector2 corner=pixel+new Vector2(9*x,9*y);
                canvas.LinePixels(corner,corner+new Vector2(-5*x,0),tint);
                canvas.LinePixels(corner,corner+new Vector2(0,-5*y),tint);
            }
        }


        private GalaxyOperation SelectedProducer(GalaxyCampaignSave state)
        {
            if(state==null||productionSite==0)return null;
            int owner=runtime.ReconOwner();
            return state.Operations.Find(x=>x.Id==productionSite&&x.World==body&&x.Owner==owner&&GalaxyOperations.Facility(x));
        }

        private static ConquestRect ProductionRow(int index){return new ConquestRect(.649f,.310f+index*.047f,.276f,.040f);}
        private static ConquestRect VoyageRow(int index){return new ConquestRect(.649f,.558f+index*.044f,.274f,.037f);}
        private static ConquestRect CancelJobBox(int index){return new ConquestRect(.858f,.558f+index*.044f,.066f,.036f);}
        private static bool CommissionableVoyage(GalaxyExpedition route)
        {return GalaxyExpeditions.AwaitingCommission(route)||GalaxyExpeditions.AwaitingCargoCommission(route);}
        private bool ProductionInput(Vector2 cursor)
        {
            var site=SelectedProducer(runtime.State);
            if(site==null){productionSite=0;return false;}
            if(ProductionClose.Contains(cursor)){productionSite=0;return true;}
            if(!ProductionPopup.Contains(cursor)){productionSite=0;return false;}
            var choices=GalaxyProduction.Options((InstallationKind)site.Kind);
            for(int i=0;i<choices.Length;i++)
                if(ProductionRow(i).Contains(cursor))
                {
                    var choice=choices[i];
                    if(site.Kind==(int)InstallationKind.OrbitalPort&&choice.Voyage!=0&&
                        choice.Level<=GalaxyFacilityBalance.Level(site)&&runtime.CanPlanVoyage(choice.Voyage))
                    {
                        Switch(Mode.System);Reset();voyageSite=site.Id;voyageKind=choice.Voyage;voyageCell=-1;
                        return true;
                    }
                    runtime.RecruitAt(site.Id,choice.Code);return true;
                }
            int row=0;
            foreach(var job in runtime.State.Operations)
            {
                if(!GalaxyProduction.Pending(job)||job.ProductionSite!=site.Id||job.Owner!=site.Owner)continue;
                if(row>=3)break;
                if(runtime.CanCancelRecruitment()&&CancelJobBox(row).Contains(cursor))
                {runtime.CancelRecruitment(job.Id);return true;}
                row++;
            }
            foreach(var route in runtime.State.Expeditions)
            {
                if(row>=3)break;
                if(route.LaunchSite!=site.Id||route.Owner!=site.Owner||!GalaxyExpeditions.Open(route))continue;
                if(VoyageRow(row++).Contains(cursor))
                {
                    if(CommissionableVoyage(route))runtime.CommissionVoyageFromMap(route.Id);
                    else if(route.Carrier!=0)runtime.VoyageWaypoint(route.Id);
                    return true;
                }
            }
            return true;
        }

        private void DrawProduction(GalaxyCampaignSave state)
        {
            var site=SelectedProducer(state);
            if(site==null)return;
            var kind=(InstallationKind)site.Kind;
            int level=GalaxyFacilityBalance.Level(site);
            var choices=GalaxyProduction.Options(kind);
            int jobs=GalaxyProduction.Jobs(state,site.Id,site.World,site.Owner,site.Home)+GalaxyExpeditions.QueuedAt(state,site.Id);
            canvas.CommandPanel(ProductionPopup);
            canvas.Text(AssetCatalogue.Get(kind).Name+" #"+site.Id,.649f,.218f,.236f,.76f,Color.White);
            canvas.Button(ProductionClose,"X");
            var world=GalaxyCampaignRules.Find(state,site.World);
            bool active=GalaxyProduction.Active(state,world,site);
            canvas.Text("TIER "+level+"  /  "+jobs+" QUEUED  /  "+(active?GalaxyProduction.Slots(kind,level)+" WORK SLOTS":"PAUSED"),
                .649f,.264f,.275f,.53f,Muted);
            for(int i=0;i<choices.Length;i++)
            {
                var recipe=choices[i];bool voyage=kind==InstallationKind.OrbitalPort&&recipe.Voyage!=0;
                bool enabled=recipe.Level<=level&&(voyage?runtime.CanPlanVoyage(recipe.Voyage):recipe.Kind<0&&recipe.Player);
                string detail=recipe.Level>level?" [T"+recipe.Level+"]":
                    voyage?(enabled?"  "+GalaxyExpeditions.Cost(recipe.Voyage)/1000+"k":" [unavailable]"):
                    recipe.Kind>=0||!recipe.Player?" [unavailable]":"  "+(runtime.DebugFreeShipOrders&&recipe.Kind!=GalaxyOperations.Troops?0:recipe.Cost/1000)+"k";
                canvas.Button(ProductionRow(i),recipe.Name+detail,false,enabled);
            }
            int row=0;
            foreach(var job in state.Operations)
            {
                if(!GalaxyProduction.Pending(job)||job.ProductionSite!=site.Id||job.Owner!=site.Owner)continue;
                if(row>=3)break;
                canvas.Text("#"+job.Id+" "+GalaxyOperations.Name(job)+"  /  "+job.ProductionWork+"h work",
                    .649f,.558f+row*.044f,.199f,.49f,Muted);
                if(runtime.CanCancelRecruitment())
                    canvas.Button(CancelJobBox(row),GalaxyProduction.CancelRefund(job)/1000+"k refund");
                row++;
            }
            foreach(var route in state.Expeditions)
            {
                if(row>=3)break;
                if(route.LaunchSite!=site.Id||route.Owner!=site.Owner||!GalaxyExpeditions.Open(route))continue;
                bool commission=CommissionableVoyage(route);
                canvas.Button(VoyageRow(row),commission?"Commission voyage #"+route.Id:
                    "Voyage #"+route.Id+" / "+(route.Carrier!=0?"Ship GPS":GalaxyExpeditions.Status(route)),
                    false,commission||route.Carrier!=0);
                row++;
            }
        }

        private bool VoyageInput(Vector2 cursor)
        {
            if(voyageCell<0||mode!=Mode.Planet)
            {
                if(!CancelVoyage.Contains(cursor))return false;
                voyageSite=0;voyageCell=-1;return true;
            }
            if(ConfirmVoyageButton.Contains(cursor))
            {
                if(runtime.OrderVoyageFromMap(voyageSite,voyageKind,body,voyageCell)){voyageSite=0;voyageCell=-1;}
                return true;
            }
            if(BackVoyage.Contains(cursor)){voyageCell=-1;return true;}
            return ConfirmVoyageBox.Contains(cursor);
        }

        private void DrawVoyagePicker(GalaxyCampaignSave s)
        {
            if(voyageCell<0||mode!=Mode.Planet)
            {
                string hint=mode==Mode.System?"Select a destination planet":"Select a destination sector";
                canvas.Text(hint,.582f,.728f,.335f,.66f,ConquestCanvas.Gold);
                canvas.Button(CancelVoyage,"Cancel voyage");
                return;
            }
            var world=s==null?null:GalaxyCampaignRules.Find(s,body);
            canvas.CommandPanel(ConfirmVoyageBox);
            canvas.Text("CONFIRM VOYAGE",.653f,.653f,.265f,.65f,Color.White);
            canvas.Text((world==null?"Planet":world.Name)+" / Sector "+(voyageCell+1)+" / "+
                GalaxyExpeditions.Cost(voyageKind)/1000+"k SC",.653f,.693f,.265f,.53f,Muted);
            canvas.Button(ConfirmVoyageButton,"Order");canvas.Button(BackVoyage,"Pick again");
        }

        private void DrawHover(GalaxyCampaignSave state)
        {
            if(!canvas.HasCursor||dragging||productionSite!=0&&ProductionPopup.Contains(canvas.Cursor)||
                voyageSite!=0&&voyageCell>=0&&ConfirmVoyageBox.Contains(canvas.Cursor))return;
            var cursor=canvas.Cursor;
            if(FitButton.Contains(cursor)){Tooltip(mode==Mode.System?"Fit system":"Fit planet","Restore the full view",null);return;}
            if(Centre.Contains(cursor)){Tooltip("Find me","Centre on your character",runtime.LocationText);return;}
                        if(mode==Mode.Planet&&runtime.OwnScout(body)!=0)
            {
                if(Dispatch.Contains(cursor)){Tooltip("Dispatch scout","Pick a survey point on the planet",null);return;}
                if(Recall.Contains(cursor)){Tooltip("Recall scout","Abort the active sortie and return home",null);return;}
                if(ReconGPS.Contains(cursor)){Tooltip("Intel GPS","Mark the scout's last confirmed report",null);return;}
            }
            if(mode==Mode.Planet&&RosterButton.Contains(cursor)){Tooltip("Local factions",rosterOpen?"Close faction roster":"Open faction roster",null);return;}
            if(mode==Mode.Planet&&rosterOpen&&FactionPopup.Contains(cursor))return;
            if(mode==Mode.System&&AtlasChart.Contains(cursor))
            {
                var pixel=canvas.ToPixels(cursor);
                if(state!=null)
                foreach(var route in state.Expeditions)
                {
                    Vector3D track;
                    if(!ExpeditionVisible(state,route)||!runtime.TryNpcVoyagePosition(route.Id,out track)&&!GalaxyExpeditions.Track(state,route,runtime.ExpeditionRoundFraction,out track))continue;
                    var contact=camera.Project(new Vector2D(track.X,track.Z),CentreOf(canvas.Pixels(AtlasChart)));
                    if(Vector2.DistanceSquared(pixel,contact)>100)continue;
                    var target=GalaxyCampaignRules.Find(state,route.Destination);
                    Tooltip(state.Factions[route.Owner].Tag+" colony expedition",GalaxyExpeditions.Status(route),
                        "Destination: "+target.Name+" sector "+(route.DestinationCell+1));return;
                }
                var b=systemAtlas.Hit(camera,canvas.Pixels(AtlasChart),runtime.Bodies,body,pixel);
                if(b!=null)
                {
                    Tooltip(b.Name,"Surface intel is shown on the planet map","Double-click to open");return;
                }
                if(state==null||!GalaxySpaceControl.Valid(state.Space))return;
                var p=camera.Unproject(pixel,CentreOf(canvas.Pixels(AtlasChart)));
                string code=GalaxyAtlas.Sector(state.Space,p);
                if(code.Length==0)return;
                var space=state.Space;
                if(p.X<space.Left||p.X>=space.Left+space.Span||p.Y<space.Top||p.Y>=space.Top+space.Span)
                {Tooltip("SPACE SECTOR "+code,"Uncharted space",null);return;}
                var claim=GalaxySpaceControl.At(space,p.X,p.Y);
                string owner=claim.Owner>=0&&claim.Owner<state.Factions.Count?state.Factions[claim.Owner].Name:"Unclaimed";
                if(claim.Owner>=0&&claim.Owner<state.Factions.Count)owner+=PlayerStance(state.Factions[claim.Owner]);
                string rival=claim.Challenger>=0&&claim.Challenger<state.Factions.Count?
                    state.Factions[claim.Challenger].Tag+" capture "+claim.Turns+"/2":null;
                Tooltip("SPACE SECTOR "+code,claim.Disputed?"Contested  /  "+owner:owner,rival);
            }
            if(mode==Mode.Planet&&state!=null&&projection!=null&&map.Contains(cursor))
            {
                PlanetMarker marker;
                if(TryPickMarker(state,canvas.ToPixels(cursor),out marker))
                {
                    if(marker.Intel!=null)
                    {
                        var record=marker.Intel;
                        Tooltip(record.Name,(marker.HistoricIntel?"LAST KNOWN":"LIVE")+" / R"+record.Turn+" / "+record.Detail,null);return;
                    }
                    if(marker.Headquarters!=null)
                    {
                        var head=marker.Headquarters;var faction=state.Factions[head.Owner];
                        Tooltip(faction.Tag+"  /  "+(head.Primary?"Headquarters":"Regional HQ"),
                            faction.Name+PlayerStance(faction)+" / Lv "+Math.Max(1,head.Level)+
                            (head.UpgradeReady>state.Turn?" / Upgrade in "+(head.UpgradeReady-state.Turn)+" rounds":""),
                            "Click for a GPS waypoint");return;
                    }
                    if(marker.Operation!=null)
                    {
                        var op=marker.Operation;
                        string detail=GalaxyOperations.Status(op,state.Turn);
                        if(op.Kind==GalaxyOperations.Scout&&op.Completed>0&&op.Stock>0)detail+="  /  Last surveyed "+op.Stock.ToString("000");
                        string next=IsOwnMapScout(op,runtime.ReconOwner())?
                            "Left-click to select / Right-click a destination":runtime.PhysicalStatus(op,state.Turn);
                        if(GalaxyOperations.Facility(op)&&op.Owner==runtime.ReconOwner()&&GalaxyProduction.Producer((InstallationKind)op.Kind))
                        {
                            int jobs=GalaxyProduction.Jobs(state,op.Id,op.World,op.Owner,op.Home);
                            next=jobs+" queued / select this facility to place orders";
                        }
                        Tooltip(state.Factions[op.Owner].Tag+"  /  "+GalaxyOperations.Name(op)+
                            (" #"+op.Id),detail,next);return;
                    }
                    if(marker.Anchor!=null)
                    {
                        var anchor=marker.Anchor;
                        Tooltip(state.Factions[anchor.Owner].Tag+"  /  Conquest outpost",anchor.Online?"Core online":"Core offline",null);return;
                    }
                    if(marker.Market!=null)
                    {
                        var market=marker.Market;int slot=GalaxyFronts.Slot(state,market.Faction);
                        Tooltip(market.Name,"Protected trade station"+(slot<0?"":"  /  "+state.Factions[slot].Tag),"Click for a GPS waypoint");return;
                    }
                }
                var d=viewport.Direction(Local(map,cursor));int region=TerritorialControl.Region(d);
                var world=GalaxyCampaignRules.Find(state,body);
                if(world==null)return;
                string intelDetail;
                string title=SurfaceIntelLabel(state,world,d,out intelDetail);
                Tooltip("SURFACE SECTOR "+(region+1).ToString("000",CultureInfo.InvariantCulture),title,intelDetail);
            }
        }

        internal static ConquestRect TooltipBox(Vector2 cursor,bool detail)
        {
            const float width=.247f;float height=detail?.085f:.062f;
            float x=cursor.X+.014f,y=cursor.Y+.020f;
            if(x+width>.971f)x=cursor.X-width-.014f;
            if(y+height>.934f)y=cursor.Y-height-.014f;
            return new ConquestRect(Math.Max(.029f,x),Math.Max(.113f,y),width,height);
        }

        private void Tooltip(string title,string detail,string extra)
        {
            var r=TooltipBox(canvas.Cursor,extra!=null);
            canvas.CommandPanel(r);
            canvas.CommandRound(new ConquestRect(r.X+.003f,r.Y+.009f,.002f,r.H-.018f),2,ConquestCanvas.Accent);
            canvas.Text(title,r.X+.009f,r.Y+.006f,r.W-.016f,.66f,ConquestCanvas.Gold);
            canvas.Text(detail,r.X+.009f,r.Y+.029f,r.W-.016f,.63f,Color.White);
            if(extra!=null)canvas.Text(extra,r.X+.009f,r.Y+.052f,r.W-.016f,.57f,Muted);
        }

        internal void FindMe()
        {
            if(runtime.State==null)return;
            var w=runtime.PlayerWorld;var point=runtime.PlayerPosition;
            if(w!=null&&GalaxyPlayerNavigation.AtSurface(w.Radius,Vector3D.Distance(w.Centre,point)-w.Radius))
            {
                body=w.Id;Switch(Mode.Planet);
                viewport.Focus(PlanetMapProjection.Coordinates(point-w.Centre));
            }
            else
            {
                Switch(Mode.System);camera.Focus(new Vector2D(point.X,point.Z));
            }
        }

        private void PlayerPin(Vector2 at,ConquestRect bounds)
        {
            int size=mode==Mode.System?7:4;
            canvas.Marker(at,size,Color.White,mode==Mode.System);
            canvas.RingPixels(canvas.ToPixels(at),size+3,new Color(94,235,255));
            float x=at.X+.009f;
            if(x+.045f>bounds.X+bounds.W)x=at.X-.043f;
            float y=Math.Max(bounds.Y+.003f,Math.Min(bounds.Y+bounds.H-.020f,at.Y-.015f));
            canvas.MapLabel("YOU",new Vector2(x,y),.042f,Color.White);
        }

        private struct PlanetMarker
        {
            public AtlasSymbol Shape;
            public bool Preview,HistoricIntel;
            public GalaxyFogContact Intel;
            public Vector2 Source,Point;
            public int Radius;
            public Color Colour;
            public GalaxyHeadquarters Headquarters;
            public GalaxyMarket Market;
            public GalaxyAnchor Anchor;
            public GalaxyOperation Operation;
        }
        private readonly List<PlanetMarker> planetMarkers=new List<PlanetMarker>();
        private readonly List<Vector3> markerOccupancy=new List<Vector3>();
        private GalaxyCampaignSave markerState;
        private long markerWorld;

        private static AtlasSymbol OperationShape(GalaxyOperation a)
        {return a.Kind==GalaxyOperations.Scout?AtlasSymbol.Scout:a.Kind==GalaxyOperations.Prospector?AtlasSymbol.Prospector:
            a.Kind==GalaxyOperations.Troops||GalaxyAirPatrol.AirWing(a)||GalaxyOrbitalGuard.OrbitalCraft(a)||GalaxyRecovery.Is(a)?AtlasSymbol.Troops:AtlasSymbol.Facility;}

        private void AddMarker(PlanetMarker marker,Vector3D direction,Rectangle bounds,ConquestRect chart,PlanetMapViewport view)
        {
            Vector2 at;
            if(!view.Project(PlanetMapProjection.Coordinates(direction),chart,out at))return;
            marker.Source=canvas.ToPixels(at);
            if(!GalaxyMapSymbols.TryPlace(marker.Source,marker.Radius,bounds,markerOccupancy,out marker.Point,marker.Preview))return;
            planetMarkers.Add(marker);
        }

        private void DrawPlanetMarkers(GalaxyCampaignSave s,GalaxyWorld w,Rectangle bounds,bool showPlayer,Vector2 player,ConquestRect chart,PlanetMapViewport view,bool command)
        {
            planetMarkers.Clear();markerOccupancy.Clear();markerState=s;markerWorld=body;
            if(w==null)return;
            int own=runtime.ReconOwner();
            bool fog=runtime.SurfaceFogEnabled;
            var intel=runtime.SurfaceIntel(w.Id);
            if(showPlayer)
            {
                var px=canvas.ToPixels(player);
                markerOccupancy.Add(new Vector3(px.X,px.Y,7));
            }
            // Reserve room for owned scout markers before the HQ and pad icons.
            foreach(var scout in s.Operations)
            {
                if(scout.World!=body||!IsOwnMapScout(scout,own)||GalaxyExpeditions.HoldsCargo(s,scout.Id))continue;
                int radius=Math.Max(6,GalaxyMapSymbols.UnitRadius(AtlasSymbol.Scout,view.Zoom));
                AddMarker(new PlanetMarker{Shape=AtlasSymbol.Scout,Radius=radius,Operation=scout,
                    Colour=scout.Ready>s.Turn?Muted:CommandBlue},
                    runtime.PhysicalDirection(scout,w,s.Turn),bounds,chart,view);
            }
            foreach(var h in s.Sites)
                if(h.World==body&&(!fog||h.Owner==own||intel.IsLive(h.Position-w.Centre)))AddMarker(new PlanetMarker{Shape=AtlasSymbol.Headquarters,Radius=h.Primary?6:5,
                    Colour=command?CommandTerritory(h.Owner):Tint(h.Owner),Headquarters=h},h.Position-w.Centre,bounds,chart,view);
            foreach(var a in s.Anchors)
                if(a.World==body&&a.Cell>=0&&(!fog||a.Owner==own||intel.IsLive(a.Position-w.Centre))&&GalaxyFronts.Site(s,body,a.Cell)==null)
                    AddMarker(new PlanetMarker{Shape=AtlasSymbol.Outpost,Radius=3,Colour=a.Online?(command?CommandTerritory(a.Owner):Tint(a.Owner)):Muted,Anchor=a},
                        a.Position-w.Centre,bounds,chart,view);
            for(int pass=0;pass<2;pass++)foreach(var a in s.Operations)
            {
                if(a.World!=body||IsOwnMapScout(a,own)||GalaxyOrbitalGuard.OrbitalCraft(a)&&a.GuardWorld!=0||GalaxyExpeditions.HoldsCargo(s,a.Id)||GalaxyOperations.Facility(a)!=(pass==0)||fog&&a.Owner!=own&&(a.OrePending||a.Ready>s.Turn||!runtime.CanObserveAsset(a)))continue;
                var shape=OperationShape(a);
                bool mobile=shape!=AtlasSymbol.Facility;
                int radius=mobile?GalaxyMapSymbols.UnitRadius(shape,view.Zoom):GalaxyMapSymbols.FacilityRadius((InstallationKind)a.Kind);
                if(radius==0)continue;
                AddMarker(new PlanetMarker{Shape=shape,Radius=radius,Preview=mobile&&view.Zoom<GalaxyMapSymbols.UnitDetailZoom,
                    Colour=s.Turn<a.Ready?new Color(99,113,125):command?CommandTerritory(a.Owner):Tint(a.Owner),Operation=a},
                    runtime.PhysicalDirection(a,w,s.Turn),bounds,chart,view);
            }
            foreach(var market in s.Markets)
                if(market.World==body&&market.Cell>=0&&(!fog||intel.IsLive(market.Position-w.Centre)))
                    AddMarker(new PlanetMarker{Shape=AtlasSymbol.Market,Radius=4,Colour=new Color(106,218,191),Market=market},
                        market.Position-w.Centre,bounds,chart,view);

            if(fog)AddIntelMarkers(intel,bounds,chart,view);
            else AddAdminSieges(s,w,bounds,chart,view);
            foreach(var m in planetMarkers)
                if(!m.Preview&&Vector2.DistanceSquared(m.Point,m.Source)>25)canvas.LinePixels(m.Source,m.Point,new Color(222,232,241,140));
            foreach(var m in planetMarkers)
            {
                GalaxyMapSymbols.Draw(canvas,m.Shape,m.Point,m.Radius,m.Colour,m.Preview);
                if(m.Operation!=null&&m.Operation.Id==mapScout&&IsOwnMapScout(m.Operation,own))
                    canvas.RingPixels(m.Point,m.Radius+6,CommandBlue);
            }
        }

        private bool TryPickMarker(GalaxyCampaignSave s,Vector2 point,out PlanetMarker hit)
        {
            hit=new PlanetMarker();
            if(markerWorld!=body||markerState!=s)return false;
            float best=float.MaxValue;
            foreach(var m in planetMarkers)
            {
                if(m.Preview||m.Operation!=null&&!GalaxyOperations.Facility(m.Operation)&&
                    !IsOwnMapScout(m.Operation,runtime.ReconOwner())&&
                    (mode==Mode.Faction?commandView.Zoom:viewport.Zoom)<GalaxyMapSymbols.UnitDetailZoom)continue;
                float distance=Vector2.DistanceSquared(m.Point,point);
                float radius=m.Radius+4;
                if(distance>radius*radius||distance>=best)continue;
                hit=m;best=distance;
            }
            return best<float.MaxValue;
        }

        private void RosterIcon()
        {
            bool over=canvas.HasCursor&&RosterButton.Contains(canvas.Cursor);
            canvas.Button(RosterButton,"",rosterOpen);
            var p=CentreOf(canvas.Pixels(RosterButton));
            var tint=rosterOpen||over?ConquestCanvas.Accent:new Color(205,226,240);
            for(int y=-7;y<=7;y+=7)
            {
                canvas.FillPixels(new Rectangle((int)p.X-10,(int)p.Y+y-1,3,3),tint);
                canvas.LinePixels(p+new Vector2(-4,y),p+new Vector2(10,y),tint);
            }
        }

        private void PopupArrow(ConquestRect button,int sign,bool enabled)
        {
            bool over=enabled&&canvas.HasCursor&&button.Contains(canvas.Cursor);
            canvas.Button(button,"",false,enabled);
            var p=CentreOf(canvas.Pixels(button));var tip=p+new Vector2(sign*4,0);
            var tint=enabled?(over?Color.White:ConquestCanvas.Accent):Muted*.45f;
            canvas.LinePixels(tip,p+new Vector2(sign*-3,-6),tint);
            canvas.LinePixels(tip,p+new Vector2(sign*-3,6),tint);
        }

        private void DrawFactionPopup(GalaxyCampaignSave s)
        {
            canvas.CommandPanel(FactionPopup);

            canvas.Text("LOCAL FACTIONS  /  "+localSlots.Count,.677f,.187f,.240f,.69f,ConquestCanvas.Gold);
            for(int i=0;s!=null&&i<PageSize&&page*PageSize+i<localSlots.Count;i++)
            {
                int slot=localSlots[page*PageSize+i];var f=s.Factions[slot];var row=Row(i);
                canvas.ListRow(row,f.Tag+"  /  "+f.Name,Tint(slot),slot==runtime.ReconOwner());
                var stance=runtime.PlayerRelation(f);
                string detail=stance==Relation.Player?"Your faction":runtime.SurfaceFogEnabled?"Observed on this world":"Admin view";
                canvas.Text(detail,
                    row.X+.010f,row.Y+.021f,row.W-.033f,.54f,stance==Relation.Hostile?new Color(235,143,130):Muted);
            }
            if(localSlots.Count==0)canvas.Text("No factions observed on this world",.677f,.255f,.240f,.60f,Muted);
            if(LastPage()>0)
            {
                PopupArrow(Back,-1,page>0);PopupArrow(Next,1,page<LastPage());
                canvas.Text((page+1)+" / "+(LastPage()+1),.795f,.674f,.075f,.57f,Muted);
            }
        }

        private void PlanetMarkerLegend()
        {
            LegendSymbol(AtlasSymbol.Outpost,.058f,"Small site");
            LegendSymbol(AtlasSymbol.Headquarters,.162f,"Large site / HQ");
            if(viewport.Zoom<GalaxyMapSymbols.UnitDetailZoom)
            {
                canvas.Text("Zoom in for unit details",.306f,.875f,.260f,.54f,Muted);return;
            }
            LegendSymbol(AtlasSymbol.Troops,.306f,"Troops / grids");
            LegendSymbol(AtlasSymbol.Scout,.446f,"Scout");
            LegendSymbol(AtlasSymbol.Prospector,.540f,"Prospector");
        }

        private void LegendSymbol(AtlasSymbol shape,float x,string label)
        {
            var px=canvas.ToPixels(new Vector2(x,.885f));
            var inset=canvas.PixelSize(new Vector2(16,0)).X;
            GalaxyMapSymbols.Draw(canvas,shape,px,GalaxyMapSymbols.Radius(shape),new Color(139,172,194));
            canvas.Text(label,x+inset,.875f,.105f,.54f,Muted);
        }

        private void DrawPlanet(GalaxyCampaignSave s)
        {
            DrawAtlasFrame();
            if(runtime.OwnScout(body)!=0)
            {
                canvas.Button(Dispatch,dispatchScout==0?"Survey":dispatchSweep?"Pick sweep":"Pick site",dispatchScout!=0);
                canvas.Button(Recall,"Recall");canvas.Button(ReconGPS,"Intel GPS");
            }
            canvas.Text("SURFACE ATLAS    /    "+(Body()==null?"PLANET":Body().Name.ToUpperInvariant()),
                .035f,.130f,.476f,.65f,new Color(153,177,200));
            canvas.Text(viewport.Zoom.ToString(CultureInfo.InvariantCulture)+"x",.531f,.130f,.040f,.57f,Muted);
            DrawSurfaceChart(s,map,viewport,false);
            DrawScoutMapHelp(s,new ConquestRect(.035f,.154f,.465f,.040f));
            PlanetMarkerLegend();
            if(s!=null)canvas.Text(runtime.SurfaceFogEnabled?"Fog: dark / Live: clear / Last known: faded":"ADMIN VIEW / Fog of War off",
                .061f,.901f,.330f,.52f,runtime.SurfaceFogEnabled?Muted:CommandOrange);
            if(s!=null)
            {
                canvas.Text("YOU: "+runtime.LocationText,.655f,.875f,.280f,.56f,ConquestCanvas.Accent);
                canvas.Text(runtime.CoreStatusText,.655f,.902f,.280f,.49f,Muted);
            }
            if(geography!=null&&!geography.Ready)canvas.Text(geography.Status,.350f,.902f,.280f,.51f,Muted);
        }

        private void DrawSurfaceChart(GalaxyCampaignSave s,ConquestRect chart,PlanetMapViewport view,bool command)
        {
            canvas.Rect(chart,new Color(17,25,33));
            var crop=view.Crop(MapW,MapH);var dest=canvas.Pixels(chart);
            using(canvas.Clip(chart))
            {
                bool surface=paintedBody==body&&geography!=null&&geographyBody==body&&geography.Ready;
                if(surface)
                {
                    var terrain=geography.Texture;
                    canvas.Texture(terrain.MaterialId,chart,view.Crop(terrain.Size.X,terrain.Size.Y));
                }
                if(surface&&paintedWithFog==runtime.SurfaceFogEnabled&&smoothFactionColours==command&&commandOverlay.Ready)commandOverlay.Draw(canvas,chart,view);
                else if(paintedBody==body&&paintedWithFog==runtime.SurfaceFogEnabled&&commandOwnership!=null)foreach(var run in runs)
                {
                    if(run.Y<crop.Top||run.Y>=crop.Bottom)continue;
                    int l=Math.Max(run.X,crop.Left),r=Math.Min(run.X+run.Len,crop.Right);
                    if(r<=l)continue;
                    int x=dest.X+(l-crop.Left)*dest.Width/crop.Width,right=dest.X+(r-crop.Left)*dest.Width/crop.Width;
                    int y=dest.Y+(run.Y-crop.Top)*dest.Height/crop.Height,bottom=dest.Y+(run.Y+1-crop.Top)*dest.Height/crop.Height;
                    if(right<=x||bottom<=y)continue;
                    bool influence=run.Owner>=InfluenceFlag;
                    int slot=influence?run.Owner-InfluenceFlag:run.Owner;
                    var bounds=new Rectangle(x,y,right-x,bottom-y);
                    if(run.Owner==GalaxyFogView.Unknown||run.Owner==GalaxyFogView.HistoricEmpty||run.Owner>=GalaxyFogView.Historic)
                    {
                        int old=run.Owner-GalaxyFogView.Historic;
                        canvas.FillPixels(bounds,GalaxyCommandTerritoryRaster.FogColour(run.Owner,
                            old>=0?(command?CommandTerritory(old):Tint(old)):Color.Black,1));
                        continue;
                    }
                    var tint=command?CommandTerritory(slot):Tint(slot);
                    if(influence)
                    {
                        int alpha=run.Edge?63:36;
                        canvas.FillPixels(new Rectangle(x,y,right-x,bottom-y),new Color(tint.R*alpha/255,tint.G*alpha/255,tint.B*alpha/255,alpha));
                        continue;
                    }
                    var cover=surface?new Color(tint.R*103/255,tint.G*103/255,tint.B*103/255,103):
                        new Color((int)(tint.R*.53),(int)(tint.G*.53),(int)(tint.B*.53));
                    canvas.FillPixels(new Rectangle(x,y,right-x,bottom-y),run.Edge?(command?Color.Lerp(tint,new Color(194,229,242),.24f):tint):cover);
                }
                if(paintedBody!=body||paintedWithFog!=runtime.SurfaceFogEnabled||commandOwnership==null)canvas.Rect(chart,new Color(11,19,30,204));
                if(!command)DrawAtlasShade(chart);
                var w=s==null?null:GalaxyCampaignRules.Find(s,body);
                Vector2 you=Vector2.Zero;
                bool showPlayer=w!=null&&runtime.PreferredBody==body&&view.Project(
                    PlanetMapProjection.Coordinates(runtime.PlayerPosition-w.Centre),chart,out you);
                DrawScoutPlot(s,w,chart,view);
                DrawPlanetMarkers(s,w,dest,showPlayer,you,chart,view,command);
                if(command&&w!=null)DrawCommandMapLabels(w,chart);
                if(showPlayer)PlayerPin(you,chart);
            }
        }

        private readonly GalaxyCommandTerritoryRaster commandOverlay=new GalaxyCommandTerritoryRaster();
        private int[] commandOwnership;
        private bool smoothFactionColours;
        private void UpdateCommandOverlay(GalaxyCampaignSave state)
        {
            if(mode!=Mode.Planet&&(mode!=Mode.Faction||commandOrbit))return;
            smoothFactionColours=mode==Mode.Faction;
            if(smoothFactionColours)UpdateCommandPalette(state,runtime.ReconOwner());
            commandOverlay.Update(commandOwnership,smoothFactionColours?commandPalette:mapColours);
        }

        private string PlayerStance(GalaxyFaction f)
        {
            var r=runtime.PlayerRelation(f);
            if(r==Relation.Player)return "  /  Your faction";
            if(r==Relation.Hostile)return "  /  Hostile to you";
            if(r==Relation.Friendly)return "  /  Friendly to you";
            return r==Relation.Neutral?"  /  Neutral toward you":"";
        }

        private void DrawSettings(GalaxyCampaignSave s)
        {
            canvas.CommandPanel(new ConquestRect(.019f,.123f,.467f,.500f));
            canvas.Text("WORKSPACE",.045f,.148f,.421f,.87f,Color.White);
            canvas.Text("Display and map navigation",.045f,.192f,.421f,.61f,CommandDim);
            canvas.Rect(new ConquestRect(.045f,.236f,.421f,.001f),ConquestCanvas.Hairline);
            canvas.Button(WideSetting,wideWorkspace?"Wide layout: On":"Wide layout: Off",wideWorkspace);
            canvas.Wrapped("Use more horizontal space on wide displays. The map and its controls expand together.",
                new ConquestRect(.047f,.363f,.415f,.065f),.61f,.026f,2,CommandDim);
            canvas.Text("Mouse wheel: zoom   /   Right-drag: pan",.047f,.470f,.415f,.62f,Color.White);
            canvas.Text("Ctrl+Shift+Q opens Conquest   /   Esc closes it",.047f,.516f,.415f,.57f,CommandDim);

            canvas.CommandPanel(new ConquestRect(.506f,.123f,.475f,.500f));
            canvas.Text(runtime.CanAdmin?"CAMPAIGN CLOCK":"CAMPAIGN STATUS",.532f,.148f,.421f,.87f,Color.White);
            canvas.Text("One round per hour of active gameplay.",.532f,.192f,.421f,.61f,CommandDim);
            canvas.Rect(new ConquestRect(.532f,.236f,.422f,.001f),ConquestCanvas.Hairline);
            if(s!=null)canvas.Text("System turn "+s.Turn+"  /  "+(s.AutoAdvance?"Live":"Paused"),.532f,.257f,.421f,.67f,CommandBlue);
            if(runtime.CanAdmin)
            {
                canvas.Button(Toggle,s!=null&&!s.AutoAdvance?"Resume clock":"Pause clock",false,s!=null);
                canvas.Button(Step,"Advance one system turn",false,s!=null);
                if(s!=null)canvas.Text("Seed  "+s.Seed.ToString(CultureInfo.InvariantCulture),.532f,.462f,.421f,.58f,CommandDim);
            }
            else canvas.Text("Only the campaign host can change the clock.",.532f,.315f,.421f,.62f,CommandDim);

            if(runtime.CanAdmin&&!runtime.CanManageFog)
                canvas.Text("Enable Creative Tools in Alt+F10 to unlock the Admin fog toggle.",.532f,.529f,.422f,.59f,CommandDim);
            if(runtime.CanManageFog)
            {
                canvas.CommandPanel(new ConquestRect(.506f,.643f,.475f,.259f));
                canvas.Text("ADMIN",.532f,.663f,.422f,.85f,Color.White);
                canvas.Text("Creative tools / Local map display",.532f,.706f,.422f,.61f,CommandDim);
                bool fog=runtime.SurfaceFogEnabled;
                canvas.Button(AdminFogToggle,fog?"Fog of War: On":"Fog of War: Off",!fog);
                canvas.Wrapped("Show the full map without adding discoveries to saved intel. Resets on world reload.",
                    new ConquestRect(.532f,.819f,.422f,.064f),.57f,.024f,2,CommandDim);
            }
        }
    }
}

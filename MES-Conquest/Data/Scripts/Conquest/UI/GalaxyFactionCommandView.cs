using System;
using System.Globalization;
using Sandbox.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed partial class GalaxyCampaignScreen
    {
        private void DrawFactionManagement(GalaxyCampaignSave s)
        {
            int owner=runtime.ReconOwner();
            RefreshCommand(s,owner);
            bool hasNative=runtime.NativePlayerFaction()!=null;
            for(int i=0;i<CommandTabs.Length;i++)
            {
                var tab=CommandTab(i);bool active=(int)commandPage==i,over=canvas.HasCursor&&tab.Contains(canvas.Cursor);
                if(active||over)
                {
                    canvas.CommandRound(tab,6,active?new Color(25,62,81):new Color(27,46,62));
                    canvas.CommandFade(tab.Inset(.002f,.003f),new Color(48,142,180,132),false);
                    if(active)canvas.Rect(new ConquestRect(tab.X+.004f,tab.Y+tab.H-.003f,tab.W-.008f,.002f),CommandBlue);
                }
                var colour=active?CommandBlue:i==7?CommandOrange:Color.White;
                CommandIcon(CommandTabIcons[i],tab.X+.017f,tab.Y+.025f,colour);
                canvas.Text(CommandTabs[i],tab.X+.032f,tab.Y+.012f,tab.W-.035f,.64f,colour);
            }
            canvas.Rect(new ConquestRect(.019f,.165f,.962f,.001f),ConquestCanvas.Hairline);

            canvas.CommandPanel(CommandLeft);canvas.CommandPanel(CommandMid);canvas.CommandPanel(CommandRight);
            DrawCommandMap(s,owner);
            DrawCommandList(s,owner);
            DrawCommandDetail(s,owner,hasNative);
            DrawCommandFooter(s,owner);
        }

        private void CommandStatPanel(float x,float width,string label,string value,Color color,string icon)
        {
            canvas.Rect(new ConquestRect(x,.028f,.001f,.040f),ConquestCanvas.Hairline);
            CommandIcon(icon,x+.013f,.047f,color);
            canvas.Text(label,x+.025f,.025f,width-.029f,.51f,CommandDim);
            canvas.Text(value,x+.025f,.047f,width-.029f,.73f,Color.White);
        }

        private void CommandCentered(string label,ConquestRect r,float scale,Color color)
        {
            Vector2 size=canvas.Measure(label,scale);
            if(size.X>r.W-.008f){scale*=(r.W-.008f)/size.X;size=canvas.Measure(label,scale);}
            canvas.Text(label,r.X+(r.W-size.X)/2,r.Y+(r.H-size.Y)/2,r.W-.008f,scale,color);
        }

        private void CommandIcon(string name,float x,float y,Color colour)
        {
            var p=canvas.ToPixels(new Vector2(x,y));
            switch(name)
            {
                case "home":
                    CommandStroke(p,colour,-8,0,0,-7,8,0,5,0,5,7,-5,7,-5,0,-8,0);break;
                case "facility":
                    CommandStroke(p,colour,-8,6,-8,-1,-3,-5,-3,0,1,-4,1,0,5,-4,5,-8,8,-8,8,6,-8,6);break;
                case "forces":
                    canvas.RingPixels(p+new Vector2(0,-4),3,colour);
                    canvas.RingPixels(p+new Vector2(-7,-2),2,colour);canvas.RingPixels(p+new Vector2(7,-2),2,colour);
                    CommandStroke(p,colour,-9,6,-9,3,-6,2,-3,3,0,1,3,3,6,2,9,3,9,6,-9,6);break;
                case "cargo":
                    CommandStroke(p,colour,-8,-4,0,-8,8,-4,8,4,0,8,-8,4,-8,-4,0,0,8,-4);
                    CommandStroke(p,colour,0,0,0,8);break;
                case "link":
                    CommandStroke(p,colour,-9,0,-4,-5,0,-3,4,-5,9,0,4,5,0,3,-4,5,-9,0);
                    CommandStroke(p,colour,-4,-1,4,3);break;
                case "intel":
                    canvas.RingPixels(p,7,colour);canvas.RingPixels(p,3,colour);
                    CommandStroke(p,colour,0,0,7,-7);break;
                case "credits":
                    CommandStroke(p,colour,-7,-5,0,-8,7,-5,7,5,0,8,-7,5,-7,-5,0,-2,7,-5);
                    CommandStroke(p,colour,-7,0,0,2,7,0);break;
                default:
                    CommandStroke(p,colour,-7,-7,7,-7,7,8,-7,8,-7,-7);
                    for(int i=-3;i<=4;i+=3)CommandStroke(p,colour,-4,i,4,i);break;
            }
        }

        private void CommandStroke(Vector2 at,Color color,params int[] coords)
        {
            for(int i=2;i<coords.Length;i+=2)
                canvas.LinePixels(at+new Vector2(coords[i-2],coords[i-1]),at+new Vector2(coords[i],coords[i+1]),color);
        }

        private void DrawCommandMap(GalaxyCampaignSave s,int owner)
        {
            var world=s==null?null:GalaxyCampaignRules.Find(s,body);
            canvas.Text(commandOrbit?"System Atlas":Body()==null?"Planet Atlas":Body().Name,.031f,.187f,.200f,.83f,Color.White);
            canvas.CommandButton(CommandExpand,"Full");
            canvas.CommandButton(CommandOrbit,"Orbit",commandOrbit);
            canvas.CommandButton(CommandPlanet,"Planet",!commandOrbit);
            if(commandOrbit)
                systemAtlas.Draw(canvas,CommandChart,commandCamera,runtime.Bodies,body,globe,painted,Tint);
            else DrawSurfaceChart(s,CommandChart,commandView,true);
            canvas.CommandFade(new ConquestRect(CommandChart.X,CommandChart.Y,CommandChart.W,.079f),new Color(6,13,22,207),true);
            canvas.CommandFade(new ConquestRect(CommandChart.X,.656f,CommandChart.W,.126f),new Color(6,13,22,239),false);
            if(commandTarget)
            {
                canvas.CommandRound(new ConquestRect(.031f,.230f,.352f,.038f),6,new Color(12,56,75));
                canvas.Text("CHOOSE "+(commandMission==1?"A SWEEP AREA":"A SURVEY POINT")+" ON THE MAP",.040f,.238f,.330f,.61f,CommandBlue);
            }
            else if(world==null&&!commandOrbit)canvas.Text("Planet data unavailable",.040f,.244f,.285f,.60f,Muted);
            else if(!commandOrbit&&(geography==null||geographyBody!=body||!geography.Ready))
                canvas.Text("Surface surveying  /  political overlay shown",.035f,.236f,.343f,.52f,CommandDim);

            if(!commandOrbit)
            {
                if(!commandTarget)DrawScoutMapHelp(s,new ConquestRect(.032f,.627f,.350f,.048f));
                if(runtime.SurfaceFogEnabled)
                {
                    CommandMapKey(.033f,.690f,CommandBlue,"Live visibility");
                    CommandMapKey(.033f,.716f,new Color(102,122,143),"Last known");
                    CommandMapKey(.033f,.742f,new Color(17,26,40),"Unexplored");
                }
                else canvas.Text("ADMIN VIEW / Fog of War off",.033f,.742f,.224f,.54f,CommandOrange);
                if(world!=null)CommandScale(world);
                if(!commandTarget&&canvas.HasCursor&&CommandChart.Contains(canvas.Cursor)&&s!=null&&world!=null)
                {
                    var vector=commandView.Direction(Local(CommandChart,canvas.Cursor));
                    int cell=TerritorialControl.Region(vector);
                    var p=canvas.ToPixels(canvas.Cursor);
                    PlanetMarker m;
                    string detail;
                    string name=SurfaceIntelLabel(s,world,vector,out detail);
                    string label="Sector "+(cell+1).ToString("000",CultureInfo.InvariantCulture);
                    if(TryPickMarker(s,p,out m))
                    {
                        if(m.Intel!=null)
                        {
                            label=m.Intel.Name;
                            name=(m.HistoricIntel?"LAST KNOWN":"LIVE")+" / R"+m.Intel.Turn;
                            detail=m.Intel.Detail;
                        }
                        else if(m.Operation!=null){label=CommandName(m.Operation)+" #"+m.Operation.Id;name=m.Operation.Owner==owner?"OWN ASSET":runtime.SurfaceFogEnabled?"LIVE CONTACT":"ADMIN VIEW";}
                        else if(m.Headquarters!=null)label="Headquarters";
                        else if(m.Market!=null)label="Trade station";
                    }
                    canvas.CommandRound(new ConquestRect(.032f,.235f,.352f,detail==null?.046f:.071f),6,new Color(9,22,33,241));
                    canvas.Text(label+"  /  "+name,.040f,.244f,.334f,.57f,Color.White);
                    if(detail!=null)canvas.Text(detail,.040f,.272f,.334f,.48f,CommandDim);
                }
            }
            else canvas.Text("Click a world to open its surface  /  Scroll to zoom",.033f,.746f,.348f,.55f,CommandDim);
        }

        private void CommandMapKey(float x,float y,Color tint,string label)
        {
            canvas.CommandRound(new ConquestRect(x,y,.012f,.014f),3,tint);
            canvas.Text(label,x+.017f,y-.003f,.122f,.50f,Color.White);
        }

        private void CommandScale(GalaxyWorld world)
        {
            // Meridional distance stays constant across this projection.
            double available=Math.PI*world.Radius*commandView.Span/1000*.12/.558;
            if(available<=0)return;
            double magnitude=Math.Pow(10,Math.Floor(Math.Log10(available)));
            double km=(available/magnitude>=5?5:available/magnitude>=2?2:1)*magnitude;
            float span=(float)(.12*km/available),x=.369f-span,y=.750f;
            var a=canvas.ToPixels(new Vector2(x,y));
            var b=canvas.ToPixels(new Vector2(x,y-span));
            canvas.LinePixels(a,b,Color.White);
            canvas.LinePixels(a-new Vector2(4,0),a+new Vector2(4,0),Color.White);
            canvas.LinePixels(b-new Vector2(4,0),b+new Vector2(4,0),Color.White);
            canvas.Text(km.ToString("0.#",CultureInfo.InvariantCulture)+" km",x+.006f,y-span*.5f-.01f,.052f,.46f,Color.White);
        }

        private void DrawCommandMapLabels(GalaxyWorld w,ConquestRect chart)
        {
            if(commandView.Zoom<2)return;
            int named=0;
            foreach(var m in planetMarkers)
            {
                if(m.Headquarters==null&&m.Operation==null||m.Preview||named>=12)continue;
                if(m.Headquarters==null&&(m.Operation.Owner!=commandOwner||
                    !GalaxyOperations.Facility(m.Operation)&&m.Operation.Id!=commandAsset))continue;
                var at=canvas.FromPixels(m.Point);
                if(at.Y<chart.Y+.062f||at.Y>chart.Y+chart.H-.072f)continue;
                string label=m.Headquarters!=null?(m.Headquarters.Owner==commandOwner?"Faction HQ":"HQ "+painted.Factions[m.Headquarters.Owner].Tag):
                    CommandName(m.Operation);
                float left=at.X+.009f,width=Math.Min(.112f,chart.X+chart.W-left-.004f);
                if(width<.054f){width=.103f;left=at.X-width-.010f;}
                if(left<chart.X||width<=0)continue;
                canvas.CommandRound(new ConquestRect(left,at.Y-.011f,width,.024f),4,new Color(7,18,28,202));
                canvas.Text(label,left+.004f,at.Y-.010f,width-.008f,.47f,Color.White);named++;
            }
        }

        private void DrawCommandList(GalaxyCampaignSave s,int owner)
        {
            string title=commandPage==CommandPage.Overview?"Command":commandPage==CommandPage.Facilities?"Facilities":
                commandPage==CommandPage.Diplomacy?"Factions":commandPage==CommandPage.Logistics?"Expeditions":
                commandPage==CommandPage.Intel?(commandIntelEvents?"Events":"Reports"):commandPage==CommandPage.Active?"In progress":"Assets";
            canvas.Text(title,.414f,.189f,.104f,.75f,Color.White);
            if(commandPage==CommandPage.Orders||commandPage==CommandPage.Forces)
                for(int i=0;i<CommandFilters.Length;i++)canvas.CommandButton(CommandFilter(i),CommandFilters[i],i==commandFilter);
            if(commandPage==CommandPage.Intel)canvas.CommandButton(commandIntelSwitch,commandIntelEvents?"Camera reports":"Surface events",commandIntelEvents);
            if(commandPage==CommandPage.Facilities)canvas.CommandButton(CommandBuild,commandBuild?"Show facilities":"Build here",commandBuild,owner>=0);
            canvas.CommandRound(new ConquestRect(.408f,.230f,.214f,.031f),4,new Color(33,47,63));
            canvas.Text(commandBuild?"Catalogue":commandPage==CommandPage.Overview?"Faction readiness":"Name",.416f,.233f,.134f,.54f,CommandDim);
            canvas.Text("Status",.550f,.233f,.064f,.54f,CommandDim);

            if(s==null||owner<0){CommandText("No faction data available.",.416f,.277f,.197f);return;}
            if(commandPage==CommandPage.Overview)
            {
                CommandText("Headquarters  /  "+commandHqs,.416f,.282f,.195f);
                CommandText("Queued work  /  "+commandJobs.Count,.416f,.323f,.195f);
                CommandText("Active voyages  /  "+commandRoutes.Count,.416f,.364f,.195f);
                CommandText("Recon reports  /  "+commandReports.Count,.416f,.405f,.195f);
                CommandText("Select a tab to manage your faction.",.416f,.467f,.195f);return;
            }
            int count=CommandCount(),first=CommandFirst();
            if(count==0)CommandText(commandPage==CommandPage.Orders?"No matching assets.":"Nothing to display yet.",.416f,.277f,.195f);
            for(int i=0;i<CommandRows&&first+i<count;i++)
            {
                int index=first+i;string name,status;bool selected=false,enabled=true;string icon="list";Color colour=CommandDim;
                if(commandPage==CommandPage.Facilities&&commandBuild)
                {
                    var def=CommandBuilds[index];name=def.Name;icon="facility";
                    enabled=def.Kind!=InstallationKind.Mine&&runtime.FactionHq(owner)!=null;
                    status=def.Kind==InstallationKind.Mine?"Needs ore":CommandNumber(def.Cost)+" SC";
                }
                else if(commandPage==CommandPage.Logistics)
                {
                    var route=commandRoutes[index];name=CommandVoyageName(route)+" #"+route.Id;status=GalaxyExpeditions.Status(route);
                    selected=route.Id==commandVoyage;icon="cargo";colour=CommandBlue;
                }
                else if(commandPage==CommandPage.Diplomacy)
                {
                    int slot=commandRivals[index];var f=s.Factions[slot];name=f.Tag+" / "+f.Name;
                    status=PlayerStance(f).Replace("  /  ","");selected=commandRival==slot;icon="link";colour=Tint(slot);
                }
                else if(commandPage==CommandPage.Intel)
                {
                    if(commandIntelEvents)
                    {
                        var e=commandEvents[index];name=e.Name;
                        status=runtime.SurfaceIntel(body).IsLive(e.Direction)?"In view":"Last known";
                        selected=index==commandEvent;icon="intel";colour=CommandOrange;
                    }
                    else
                    {
                        var intel=commandReports[index];name=CommandWorldName(s,intel.World)+" / "+(intel.Cell+1);
                        status=CommandReportLive(s,intel)?"In view":"Last known";selected=index==commandReport;icon="intel";colour=CommandBlue;
                    }
                }
                else
                {
                    var op=commandRows[index];name=CommandName(op)+" #"+op.Id;
                    status=CommandShortStatus(op,s.Turn);selected=op.Id==commandAsset;
                    icon=GalaxyOperations.Facility(op)?"facility":op.Kind==GalaxyOperations.Troops?"forces":op.Kind==GalaxyOperations.Scout?"intel":"cargo";
                    colour=CommandWorking(op,s.Turn)?CommandBlue:CommandGreen;
                }
                var row=CommandRow(i);bool over=enabled&&canvas.HasCursor&&row.Contains(canvas.Cursor);
                if(selected||over)
                {
                    canvas.CommandRound(row,5,selected?new Color(33,110,138):new Color(38,57,73));
                    canvas.CommandRound(row.Inset(.001f,.002f),4,new Color(20,49,66));
                    canvas.CommandFade(row.Inset(.003f,.003f),new Color(38,104,132,110),false);
                }
                CommandIcon(icon,row.X+.011f,row.Y+.023f,enabled?colour:CommandDim*.57f);
                canvas.Text(name,row.X+.022f,row.Y+.011f,.117f,.56f,enabled?Color.White:CommandDim);
                canvas.Text(status,.550f,row.Y+.011f,.064f,.52f,colour);
                canvas.Rect(new ConquestRect(row.X,row.Y+row.H-.001f,row.W,.001f),ConquestCanvas.Hairline*.60f);
            }
            if(commandPage==CommandPage.Orders&&CanSpawnCommandScout(owner))
                canvas.CommandButton(CommandNewScout,"Spawn Scout  /  "+runtime.FactionScoutPrice(owner));
            if(count>CommandRows)
            {
                canvas.CommandButton(CommandPrev,"Prev",false,first>0);
                canvas.CommandButton(CommandNext,"Next",false,first+CommandRows<count);
                CommandCentered((commandScroll+1)+" / "+((count-1)/CommandRows+1),
                    new ConquestRect(.470f,.740f,.087f,.032f),.52f,CommandDim);
            }
        }

        private bool CommandReportLive(GalaxyCampaignSave s,GalaxyReconReport report)
        {
            var w=GalaxyCampaignRules.Find(s,report.World);
            return w!=null&&runtime.SurfaceIntel(w.Id).IsLive(report.Fix-w.Centre);
        }

        private static string CommandVoyageName(GalaxyExpedition a)
        {return a.Kind==GalaxyExpeditions.Lander?"Colony lander":a.Kind==GalaxyExpeditions.Dropship?"Troop dropship":"Heavy grid carrier";}

        private static string CommandShortStatus(GalaxyOperation a,int turn)
        {
            if(GalaxyProduction.Pending(a))return "Queued";
            if(a.Ready>turn)return "Preparing";
            if(a.UpgradeReady>turn)return "Upgrading";
            if(a.Disabled||a.NativeProductionPowerOff)return "Offline";
            if(a.Standby)return "Standby";
            if(a.Kind==GalaxyOperations.Scout)return GalaxyScout.Phase(a)==GalaxyScout.Ready?"Ready":
                GalaxyScout.Phase(a)==GalaxyScout.Return?"Returning":GalaxyScout.Phase(a)==GalaxyScout.Service?"Service":"On mission";
            if(GalaxyOperations.Facility(a))return "Tier "+GalaxyFacilityBalance.Level(a);
            return a.Target<0?"At base":a.Returning?"Returning":"Deployed";
        }

        private void CommandText(string value,float x,float y,float width)
        {canvas.Wrapped(value,new ConquestRect(x,y,width,.078f),.58f,.023f,3,CommandDim);}

        private void CommandDetailTitle(string title,string subtitle,string icon)
        {
            CommandIcon(icon,.657f,.209f,CommandBlue);
            canvas.Text(title,.673f,.184f,.295f,.88f,Color.White);
            canvas.Text(subtitle,.674f,.222f,.293f,.55f,CommandDim);
            canvas.Rect(new ConquestRect(.647f,.251f,.321f,.001f),ConquestCanvas.Hairline);
        }

        private void CommandField(string key,string value,float y,Color colour)
        {
            canvas.Text(key,.650f,y,.092f,.55f,CommandDim);
            canvas.Text(value,.747f,y,.218f,.57f,colour);
            canvas.Rect(new ConquestRect(.647f,y+.023f,.321f,.001f),ConquestCanvas.Hairline*.6f);
        }

        private void DrawCommandDetail(GalaxyCampaignSave s,int owner,bool native)
        {
            var head=owner<0?null:runtime.FactionHq(owner);
            if(s==null||owner<0||commandPage==CommandPage.Overview||head==null)
            {
                CommandDetailTitle("HEADQUARTERS","Faction overview","home");
                if(head==null)
                {
                    CommandText(!native?"Open the Space Engineers Terminal and create or join a faction.":
                        "Place and power one Conquest AI Core on your faction-owned station in a valid claim area.",.650f,.279f,.309f);
                    if(native)CommandText(runtime.CoreStatusText,.650f,.363f,.309f);
                    return;
                }
                var survey=runtime.HqSurvey;
                CommandField("World",CommandWorldName(s,head.World),.275f,Color.White);
                CommandField("Core",runtime.CoreStatusText,.310f,survey.Available&&survey.Online?CommandGreen:CommandDim);
                CommandField("Tier",head.Level.ToString(CultureInfo.InvariantCulture),.345f,Color.White);
                if(survey.Available&&survey.World==head.World&&survey.Faction==s.Factions[owner].NativeId)
                {
                    CommandField("Station",survey.GridName??"Core station",.380f,Color.White);
                    CommandField("Capacity",survey.Blocks+" blocks   /   "+survey.Assemblers+" assemblers   /   "+survey.Refineries+" refineries",.415f,Color.White);
                    CommandField("Power",GalaxyPlayerHq.PowerText(survey.Power)+" MW available output",.450f,Color.White);
                    var goals=survey.NextGoals();
                    canvas.Text(survey.Level>=5?"MAXIMUM TIER":"NEXT TIER MILESTONES",.650f,.630f,.309f,.59f,CommandBlue);
                    for(int i=0;i<goals.Length&&i<4;i++)canvas.Text(goals[i],.650f,.656f+i*.023f,.309f,.52f,Color.White);
                }
                else CommandText("Visit your Core station to inspect its upgrade requirements.",.650f,.420f,.309f);
                canvas.CommandButton(CommandLocate,"Locate on map");return;
            }
            if(commandPage==CommandPage.Diplomacy)
            {
                CommandDetailTitle("DIPLOMACY","Campaign relations","link");
                if(commandRival<0){CommandText("No other active factions discovered.",.650f,.283f,.309f);return;}
                var rival=s.Factions[commandRival];
                CommandField("Faction",rival.Name+" ["+rival.Tag+"]",.278f,Tint(commandRival));
                CommandField("Relation",PlayerStance(rival).Replace("  /  ",""),.316f,Color.White);
                CommandField("Profile",GalaxyOpeningPower.Label(rival),.354f,Color.White);
                if(!GalaxyCampaignRules.SpecialEnemy(rival))canvas.CommandButton(CommandPrimary,"Goodwill gift  /  60,000 SC",false,!rival.Player);
                DrawCommandResult();return;
            }
            if(commandPage==CommandPage.Intel)
            {
                if(commandIntelEvents)
                {
                    CommandDetailTitle("SURFACE EVENTS",CommandWorldName(s,body)+" / Observed campaign changes","intel");
                    if(commandEvents.Count==0)
                    {CommandText("No battles or territory changes observed on this world yet.",.650f,.283f,.309f);return;}
                    var e=commandEvents[commandEvent];
                    CommandField("Event",e.Name,.276f,Color.White);
                    CommandField("Observed","Round "+e.Turn+" / "+(runtime.SurfaceIntel(body).IsLive(e.Direction)?"In view":"Last known"),.313f,CommandBlue);
                    CommandText(e.Detail,.650f,.367f,.309f);
                    canvas.CommandButton(CommandLocate,"Locate on map");return;
                }
                CommandDetailTitle("RECON INTELLIGENCE","Faction sightings and survey reports","intel");
                if(commandReports.Count==0){CommandText("No scout reports yet. Assign a survey under Orders.",.650f,.283f,.309f);return;}
                var report=commandReports[commandReport];
                CommandField("Location",CommandWorldName(s,report.World)+"  /  Sector "+(report.Cell+1),.276f,Color.White);
                CommandField("Source","Verified camera report  /  Scout #"+report.Scout,.313f,CommandBlue);
                CommandField("Age",(s.Turn-report.Turn)+" rounds  /  "+(CommandReportLive(s,report)?"In view":"Last known"),.350f,CommandDim);
                CommandField("Observed",report.CameraSamples+" camera fixes  /  "+report.CameraContacts+" contacts",.387f,Color.White);
                CommandText(report.Contacts,.650f,.425f,.309f);
                canvas.CommandButton(CommandLocate,"Locate on map");return;
            }
            if(commandPage==CommandPage.Logistics)
            {
                CommandDetailTitle("LOGISTICS","Flights and cargo in transit","cargo");
                var route=commandRoutes.Find(x=>x.Id==commandVoyage);
                if(route==null){CommandText("No active voyages. Plan a launch from a facility with a transport recipe.",.650f,.283f,.309f);return;}
                CommandField("Carrier",CommandVoyageName(route)+" #"+route.Id,.276f,Color.White);
                CommandField("Route",CommandWorldName(s,route.Origin)+"  >  "+CommandWorldName(s,route.Destination),.313f,Color.White);
                CommandField("Status",GalaxyExpeditions.Status(route),.350f,CommandBlue);
                CommandField("Manifest",(route.Cargo==null?0:route.Cargo.Count)+" campaign assets"+(route.ColonyKit?"  /  Colony kit":""),.387f,Color.White);
                canvas.CommandButton(CommandPrimary,CommissionableVoyage(route)?"Commission voyage":"Carrier GPS",false,CommissionableVoyage(route)||route.Carrier!=0);
                return;
            }
            if(commandBuild)
            {
                CommandDetailTitle("BUILD HERE","Commission a facility in your sector","facility");
                CommandField("Location",runtime.LocationText,.277f,Color.White);
                CommandText("Select a facility from the catalogue. The campaign checks ownership, spacing, cost and available supply before accepting the order.",.650f,.322f,.310f);
                DrawCommandResult();return;
            }
            var op=CommandSelected();
            if(op==null)
            {
                CommandDetailTitle(commandPage==CommandPage.Orders?"HQ REQUISITIONS":"NO ASSET SELECTED","Select an entry to inspect it","list");
                if(commandPage==CommandPage.Orders)
                {
                    CommandText("The Mk I arrives with its assigned pilot. Provide a Scout Bed and Scout Pad on the same faction base.",.650f,.278f,.309f);
                    if(CanSpawnCommandScout(owner))canvas.CommandButton(CommandPrimary,"Spawn Scout  /  "+runtime.FactionScoutPrice(owner),true);
                }
                DrawCommandResult();return;
            }
            if(commandPage==CommandPage.Active&&GalaxyProduction.Pending(op))
            {
                CommandDetailTitle(CommandName(op).ToUpperInvariant(),"Facility production queue  /  #"+op.Id,"facility");
                CommandField("Status",GalaxyOperations.Status(op,s.Turn),.276f,CommandBlue);
                if(op.ProductionSite>0)CommandField("Producer","Facility #"+op.ProductionSite,.313f,Color.White);
                if(op.ProductionTotal>0)CommandProgress(new ConquestRect(.650f,.375f,.310f,.018f),
                    1-op.ProductionWork/(double)op.ProductionTotal,CommandBlue);
                canvas.CommandButton(CommandPrimary,"Cancel job  /  "+CommandNumber(GalaxyProduction.CancelRefund(op))+" SC refund",
                    false,runtime.CanCancelRecruitment());
                return;
            }
            if(GalaxyOperations.Facility(op))
            {DrawCommandFacility(s,op);DrawCommandResult();return;}
            if(op.Kind!=GalaxyOperations.Scout)
            {
                CommandDetailTitle(CommandName(op).ToUpperInvariant(),CommandWorldName(s,op.World)+"  /  #"+op.Id,"forces");
                CommandField("Status",GalaxyOperations.Status(op,s.Turn),.276f,CommandBlue);
                CommandField("Home","Sector "+(op.Home+1),.313f,Color.White);
                if(op.Target>=0)CommandField("Objective","Sector "+(op.Target+1),.350f,Color.White);
                if(op.ProductionSite>0)CommandField("Producer","Facility #"+op.ProductionSite,.387f,Color.White);
                canvas.CommandButton(CommandLocate,"Locate on map");
                DrawCommandResult();return;
            }
            DrawCommandScout(s,owner,op);
            DrawCommandResult();
        }

        private void DrawCommandFacility(GalaxyCampaignSave s,GalaxyOperation site)
        {
            int level=GalaxyFacilityBalance.Level(site);var kind=(InstallationKind)site.Kind;
            CommandDetailTitle(CommandName(site).ToUpperInvariant(),CommandWorldName(s,site.World)+"  /  Tier "+level+"  /  "+GalaxyOperations.Status(site,s.Turn),"facility");
            var recipes=GalaxyProduction.Options(kind);
            if(recipes.Length==0)CommandText("This facility has no unit orders.",.650f,.279f,.309f);
            for(int i=0;i<recipes.Length&&i<6;i++)
            {
                var recipe=recipes[i];bool voyage=kind==InstallationKind.OrbitalPort&&recipe.Voyage!=0;
                bool enabled=recipe.Level<=level&&(voyage?runtime.CanPlanVoyage(recipe.Voyage):recipe.Kind<0&&recipe.Player);
                long price=voyage?GalaxyExpeditions.Cost(recipe.Voyage):recipe.Cost;
                if(runtime.DebugFreeShipOrders&&(voyage||recipe.Kind<0&&recipe.Kind!=GalaxyOperations.Troops))price=0;
                canvas.CommandButton(CommandRecipe(i),recipe.Name+"  /  "+(recipe.Level>level?"Needs Tier "+recipe.Level:enabled?
                    CommandNumber(price)+" SC":"Unavailable"),false,enabled);
            }
            if(CommandCanUpgrade(site))
                canvas.CommandButton(CommandPrimary,"Tier "+(level+1)+"  /  "+CommandNumber(GalaxyFacilityBalance.FacilityUpgradePrice(site))+
                    " SC + "+GalaxyFacilityBalance.FacilityUpgradeComponents(s,site)+" parts",true);
            else if(site.UpgradeReady>s.Turn)
                canvas.Text("Upgrade ready in "+(site.UpgradeReady-s.Turn)+" rounds",.649f,.584f,.181f,.56f,CommandBlue);
            canvas.CommandButton(CommandLocate,"Locate on map");
        }
        private long commandTelemetryId,commandTelemetryDue;
        private double commandBattery=-1,commandFuel=-1;
        private string commandDock;
        private void DrawCommandScout(GalaxyCampaignSave s,int owner,GalaxyOperation op)
        {
            bool paired=runtime.ScoutPairExists(op.World,owner,op.Id);
            bool ready=GalaxyScout.IsOwnReady(op,s.Turn)&&!GalaxyExpeditions.HoldsCargo(s,op.Id);
            string crew=runtime.ScoutCrewStatus(op.World,owner,op.Id);
            int separator=crew.IndexOf(" / ",StringComparison.Ordinal);
            string pilot=separator<0?crew:crew.Substring(0,separator),
                duty=separator<0?"Crew unavailable":crew.Substring(separator+3);
            DrawCommandScoutPlate(pilot,duty,op.Id);
            DrawCommandScoutTelemetry(op);
            CommandDetailTitle("SCOUT MK I",CommandWorldName(s,op.World)+"  /  Personnel + vehicle  /  #"+op.Id,"intel");
            var head=s.Sites.Find(h=>h.World==op.World&&h.Owner==owner&&h.Cell==op.Home);
            string location=head!=null&&head.Primary?"Faction HQ": "Sector "+(op.Home+1);
            CommandField("Home",location+"  /  "+CommandWorldName(s,op.World),.419f,Color.White);
            CommandField("Pad",string.IsNullOrEmpty(commandDock)?op.ScoutPadEntity==0?"No pad assigned":"Assigned Scout Pad":commandDock,.447f,Color.White);
            CommandField("Status",GalaxyOperations.Status(op,s.Turn),.475f,CommandBlue);
            CommandGauge("Charge",commandBattery,.507f,CommandGreen);
            CommandGauge("Hydrogen",commandFuel,.536f,CommandBlue);
            canvas.CommandButton(CommandPrimary,!paired?"Spawn Scout":commandTarget?"Pick target on map":"Assign mission",paired,
                paired?ready:op.World==runtime.PreferredBody);
            canvas.CommandButton(CommandLocate,"Locate on map");
            canvas.Text("MISSION  /  SELECT",.650f,.624f,.310f,.55f,CommandDim);
            for(int i=0;i<CommandMissions.Length;i++)canvas.CommandButton(CommandMissionBox(i),CommandMissions[i],i==commandMission,paired);
            canvas.CommandButton(CommandRecall,"Recall Scout",false,paired);
            canvas.CommandButton(CommandPad,"Assign nearest pad",false,paired&&ready);
        }

        private void DrawCommandScoutTelemetry(GalaxyOperation op)
        {
            long now=DateTime.UtcNow.Ticks;
            if(commandTelemetryId!=op.Id||now>=commandTelemetryDue)
            {
                commandTelemetryId=op.Id;commandTelemetryDue=now+TimeSpan.TicksPerSecond;
                runtime.FactionScoutTelemetry(op.Id,out commandBattery,out commandFuel,out commandDock);
            }
        }

        private void DrawCommandScoutPlate(string pilot,string duty,long id)
        {
            var crew=new ConquestRect(.647f,.262f,.119f,.145f);
            var hull=new ConquestRect(.772f,.262f,.196f,.145f);
            canvas.CommandRound(crew,6,new Color(22,39,54));
            canvas.CommandFade(crew.Inset(.002f,.003f),new Color(46,70,89,145),true);
            canvas.CommandRound(hull,6,new Color(13,29,43));
            canvas.CommandFade(hull.Inset(.002f,.003f),new Color(40,76,101,149),false);
            CommandIcon("forces",.706f,.302f,CommandBlue);
            CommandCentered(pilot,new ConquestRect(.650f,.329f,.113f,.035f),.63f,Color.White);
            CommandCentered(duty,new ConquestRect(.650f,.368f,.113f,.024f),.46f,CommandDim);
            var p=CentreOf(canvas.Pixels(hull));
            for(int i=-2;i<=2;i++)
            {
                canvas.LinePixels(p+new Vector2(-60,i*9),p+new Vector2(60,i*9),new Color(49,79,98));
                canvas.LinePixels(p+new Vector2(i*22,-22),p+new Vector2(i*22,22),new Color(49,79,98));
            }
            // Deliberately a schematic, not a fictional live camera or a stock portrait.
            var rim=new Color(130,223,248);
            CommandStroke(p,rim,0,-23,10,-16,13,-8,39,-7,42,10,20,15,12,10,9,23,-9,23,-12,10,-20,15,-42,10,-39,-7,-13,-8,-10,-16,0,-23);
            CommandStroke(p,CommandDim,-8,-8,0,-15,8,-8,6,3,-6,3,-8,-8);
            canvas.RingPixels(p+new Vector2(-31,1),6,rim);canvas.RingPixels(p+new Vector2(31,1),6,rim);
            canvas.Text("MK I  /  AIRFRAME #"+id,.778f,.269f,.175f,.46f,CommandDim);
        }

        private void CommandGauge(string key,double value,float y,Color colour)
        {
            canvas.Text(key,.650f,y,.092f,.55f,CommandDim);
            if(value<0){canvas.Text("Telemetry unavailable",.747f,y,.218f,.51f,CommandDim);return;}
            value=Math.Max(0,Math.Min(1,value));
            CommandProgress(new ConquestRect(.749f,y+.005f,.162f,.012f),value,colour);
            canvas.Text((value*100).ToString("0",CultureInfo.InvariantCulture)+"%",.920f,y,.047f,.53f,Color.White);
        }
        private void CommandProgress(ConquestRect rect,double value,Color colour)
        {
            canvas.CommandRound(rect,5,new Color(49,68,85));
            float width=(float)(Math.Max(0,Math.Min(1,value))*rect.W);
            if(width>0)canvas.CommandRound(new ConquestRect(rect.X,rect.Y,width,rect.H),5,colour);
        }

        private void DrawCommandResult()
        {
            if(!string.IsNullOrEmpty(commandResult))
                canvas.Wrapped(commandResult,new ConquestRect(.650f,.743f,.314f,.040f),.49f,.018f,2,CommandOrange);
        }

        private void DrawCommandFooter(GalaxyCampaignSave s,int owner)
        {
            canvas.CommandPanel(CommandFoot);
            CommandIcon("facility",.035f,.824f,CommandBlue);
            canvas.Text("FACILITY QUEUES",.051f,.807f,.380f,.67f,Color.White);
            CommandIcon("intel",.734f,.824f,CommandBlue);
            canvas.Text("ACTIVITY",.750f,.807f,.205f,.67f,Color.White);
            canvas.Rect(new ConquestRect(.718f,.806f,.001f,.131f),ConquestCanvas.Hairline);
            canvas.Rect(new ConquestRect(.029f,.844f,.942f,.001f),ConquestCanvas.Hairline);
            if(s==null||owner<0)
            {CommandText("No faction data.",.031f,.864f,.416f);return;}
            if(commandJobs.Count==0&&commandRoutes.Count==0)CommandText("No queued work.",.031f,.868f,.416f);
            for(int i=0;i<3&&i<commandJobs.Count+commandRoutes.Count;i++)
            {
                float x=.031f+i*.229f;
                if(i>0)canvas.Rect(new ConquestRect(x-.008f,.858f,.001f,.074f),ConquestCanvas.Hairline);
                string producer,job,progressLabel;double progress=-1;
                if(i<commandJobs.Count)
                {
                    var op=commandJobs[i];
                    var site=s.Operations.Find(a=>a.Id==op.ProductionSite&&a.Owner==owner);
                    producer=site!=null?CommandName(site):GalaxyOperations.Facility(op)?CommandName(op):"HQ requisitions";
                    job=op.UpgradeReady>s.Turn?"Tier upgrade":CommandName(op);
                    bool manufacturing=GalaxyProduction.Pending(op);
                    if(manufacturing&&op.ProductionTotal>0)progress=1-op.ProductionWork/(double)op.ProductionTotal;
                    progressLabel=manufacturing?op.ProductionWork+" rounds left":Math.Max(op.Ready,op.UpgradeReady)-s.Turn+" rounds left";
                }
                else
                {
                    var route=commandRoutes[i-commandJobs.Count];
                    producer="Orbital logistics";job=CommandVoyageName(route);progressLabel=GalaxyExpeditions.Status(route);
                }
                canvas.Text(producer,x,.853f,.211f,.58f,Color.White);
                canvas.Text(job,x,.877f,.110f,.50f,CommandDim);
                if(progress>=0)CommandProgress(new ConquestRect(x+.113f,.885f,.098f,.012f),progress,CommandBlue);
                canvas.Text(progressLabel,x,.906f,.211f,.48f,CommandDim);
            }
            var scout=CommandSelected();
            string activity=scout!=null&&scout.Kind==GalaxyOperations.Scout?"Scout #"+scout.Id+"  /  "+CommandShortStatus(scout,s.Turn):
                commandJobs.Count+" queued  /  "+commandRoutes.Count+" interplanetary voyages";
            string recent=commandReports.Count>0?"Recon  /  "+CommandWorldName(s,commandReports[0].World)+" sector "+(commandReports[0].Cell+1):null;
            CommandActivity(.852f,activity);
            if(recent!=null)CommandActivity(.877f,recent);
            CommandActivity(.903f,s.Winner>=0?"Victor: "+s.Factions[s.Winner].Name:
                (s.AutoAdvance?"Live":"Paused")+"  /  System turn "+s.Turn);
        }

        private void CommandActivity(float y,string line)
        {
            canvas.Marker(new Vector2(.737f,y+.011f),2,CommandBlue,false);
            canvas.Text(line,.749f,y,.215f,.51f,Color.White);
        }

    }
}

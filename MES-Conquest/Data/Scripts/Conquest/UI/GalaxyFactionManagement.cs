using System;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed partial class GalaxyCampaignScreen
    {
        private enum CommandPage { Overview, Orders, Facilities, Forces, Logistics, Diplomacy, Intel, Active }
        private CommandPage commandPage=CommandPage.Orders;
        private int commandFilter,commandScroll,commandMission;
        private bool commandBuild,commandOrbit,commandTarget,commandIntelEvents;
        private long commandAsset,commandVoyage,commandWorld;
        private int commandRival=-1,commandReport,commandEvent;
        private string commandResult;
        private readonly PlanetMapViewport commandView=new PlanetMapViewport();
        private readonly SystemMapCamera commandCamera=new SystemMapCamera();
        private readonly List<GalaxyOperation> commandRows=new List<GalaxyOperation>();
        private readonly List<GalaxyOperation> commandJobs=new List<GalaxyOperation>();
        private readonly List<GalaxyExpedition> commandRoutes=new List<GalaxyExpedition>();
        private readonly List<GalaxyReconReport> commandReports=new List<GalaxyReconReport>();
        private readonly List<GalaxyFogContact> commandEvents=new List<GalaxyFogContact>();
        private GalaxyFogView commandJournal;
        private int commandJournalRevision=-1;
        private readonly ConquestRect commandIntelSwitch=new ConquestRect(.518f,.185f,.102f,.033f);
        private readonly List<int> commandRivals=new List<int>();
        private GalaxyCampaignSave commandSnapshot;
        private int commandOwner=-2,commandOre,commandParts,commandHqs;
        private static readonly Color CommandBlue=new Color(107,222,247),CommandGreen=new Color(114,221,159),
            CommandOrange=new Color(246,164,92),CommandDim=new Color(147,171,192),CommandBg=new Color(9,17,26);
        private static readonly ConquestRect CommandLeft=new ConquestRect(.009f,.175f,.387f,.610f),
            CommandMid=new ConquestRect(.403f,.175f,.225f,.610f),CommandRight=new ConquestRect(.635f,.175f,.356f,.610f),
            CommandFoot=new ConquestRect(.009f,.796f,.982f,.153f),CommandChart=new ConquestRect(.012f,.224f,.381f,.558f),
            CommandOrbit=new ConquestRect(.281f,.184f,.050f,.032f),CommandPlanet=new ConquestRect(.337f,.184f,.050f,.032f),
            CommandBuild=new ConquestRect(.516f,.186f,.104f,.032f),
            CommandPrimary=new ConquestRect(.647f,.573f,.192f,.044f),CommandLocate=new ConquestRect(.847f,.573f,.121f,.044f),
            CommandRecall=new ConquestRect(.647f,.700f,.152f,.035f),CommandPad=new ConquestRect(.808f,.700f,.160f,.035f),
            CommandPrev=new ConquestRect(.414f,.740f,.054f,.032f),CommandNext=new ConquestRect(.562f,.740f,.054f,.032f);
        private static readonly ConquestRect CommandExpand=new ConquestRect(.244f,.184f,.031f,.032f),CommandNewScout=new ConquestRect(.414f,.713f,.202f,.023f);
        private const int CommandRows=8;
        private static readonly string[] CommandTabs={"Overview","Orders","Facilities","Forces","Logistics","Diplomacy","Intel","Active Orders"};
        private static readonly string[] CommandTabIcons={"home","list","facility","forces","cargo","link","intel","list"};
        private static readonly string[] CommandFilters={"All","Personnel","Vehicles"};
        private static readonly string[] CommandMissions={"Survey point","Sweep area","Recheck contact"};
        private static readonly InstallationDefinition[] CommandBuilds=Array.FindAll(AssetCatalogue.Entries,x=>
            x.Kind!=InstallationKind.Headquarters&&x.Kind!=InstallationKind.FrontierFort&&GalaxyFacilityBalance.Managed(x.Kind));
        private static ConquestRect CommandTab(int i){return new ConquestRect(.027f+i*.119f,.112f,.110f,.049f);}
        private static ConquestRect CommandFilter(int i){return new ConquestRect(.457f+i*.054f,.185f,.050f,.033f);}
        private static ConquestRect CommandRow(int i){return new ConquestRect(.408f,.267f+.050f*i,.214f,.046f);}
        private static ConquestRect CommandRecipe(int i){return new ConquestRect(.647f,.285f+i*.043f,.321f,.038f);}
        private static ConquestRect CommandMissionBox(int i){return new ConquestRect(.647f+i*.109f,.653f,.102f,.035f);}
        private static string CommandNumber(long n){return n.ToString("N0",CultureInfo.InvariantCulture);}
        private static string CommandName(GalaxyOperation a){return a.Kind==GalaxyOperations.Scout?"Scout Mk I":GalaxyOperations.Name(a);}

        private static bool CommandWorking(GalaxyOperation a,int turn)
        {return GalaxyProduction.Pending(a)||a.Ready>turn||a.UpgradeReady>turn||a.Target>=0||
            a.Kind==GalaxyOperations.Scout&&GalaxyScout.Phase(a)!=GalaxyScout.Ready;}

        private void CommandSelectPage(CommandPage next)
        {
            commandPage=next;commandScroll=0;commandBuild=false;commandTarget=false;commandResult=null;commandSnapshot=null;
        }

        private void RefreshCommand(GalaxyCampaignSave s,int owner)
        {
            if(commandWorld!=body)
            {
                commandWorld=body;commandView.Reset();commandTarget=false;
                FitCommandProjection();
                var w=s==null?null:GalaxyCampaignRules.Find(s,body);
                if(w!=null&&w.Id==runtime.PreferredBody)
                {
                    var offset=runtime.PlayerPosition-w.Centre;
                    if(offset.LengthSquared()>1)commandView.Focus(PlanetMapProjection.Coordinates(offset));
                }
                commandSnapshot=null;
            }
            if(commandPage==CommandPage.Intel&&commandIntelEvents)RefreshCommandEvents(s);
            if(commandSnapshot==s&&commandOwner==owner)return;
            commandSnapshot=s;commandOwner=owner;
            commandRows.Clear();commandJobs.Clear();commandRoutes.Clear();commandRivals.Clear();commandReports.Clear();
            commandOre=commandParts=commandHqs=0;
            if(s==null||owner<0||owner>=s.Factions.Count)return;
            foreach(var h in s.Sites)if(h.Owner==owner)commandHqs++;
            foreach(var a in s.Operations)
            {
                if(a.Owner!=owner)continue;
                bool facility=GalaxyOperations.Facility(a);
                if(facility)
                {
                    if(a.Kind==(int)InstallationKind.Mine)commandOre+=Math.Max(0,a.StoredOre);
                    if(a.Kind==(int)InstallationKind.IndustrialComplex)commandParts+=Math.Max(0,a.Stock);
                }
                if(GalaxyProduction.Pending(a)||a.Ready>s.Turn||a.UpgradeReady>s.Turn)commandJobs.Add(a);
                if(commandPage==CommandPage.Facilities)
                {if(facility)commandRows.Add(a);continue;}
                if(commandPage==CommandPage.Active)
                {if(CommandWorking(a,s.Turn))commandRows.Add(a);continue;}
                if(facility||commandPage!=CommandPage.Orders&&commandPage!=CommandPage.Forces)continue;
                bool personnel=a.Kind==GalaxyOperations.Troops||a.Kind==GalaxyOperations.Scout;
                bool vehicle=a.Kind!=GalaxyOperations.Troops;
                if(commandFilter==0||commandFilter==1&&personnel||commandFilter==2&&vehicle)commandRows.Add(a);
            }
            commandRows.Sort((l,r)=>l.World==r.World?l.Id.CompareTo(r.Id):l.World==body?-1:r.World==body?1:l.World.CompareTo(r.World));
            commandJobs.Sort((l,r)=>l.Id.CompareTo(r.Id));
            foreach(var route in s.Expeditions)
                if(route.Owner==owner&&GalaxyExpeditions.Open(route))commandRoutes.Add(route);
            for(int i=0;i<s.Factions.Count;i++)if(i!=owner&&!s.Factions[i].Defeated)commandRivals.Add(i);
            commandRivals.Sort((l,r)=>string.CompareOrdinal(s.Factions[l].Tag,s.Factions[r].Tag));
            for(int i=s.Recon.Count-1;i>=0;i--)
                if(s.Recon[i].Owner==owner&&s.Recon[i].ObservedLive&&s.Recon[i].CameraSamples>0)commandReports.Add(s.Recon[i]);
            if(!commandRows.Exists(a=>a.Id==commandAsset))commandAsset=commandRows.Count==0?0:commandRows[0].Id;
            if(commandRoutes.Count>0&&!commandRoutes.Exists(x=>x.Id==commandVoyage))commandVoyage=commandRoutes[0].Id;
            if(!commandRivals.Contains(commandRival))commandRival=commandRivals.Count==0?-1:commandRivals[0];
            commandReport=Math.Min(commandReport,Math.Max(0,commandReports.Count-1));
        }

        private void RefreshCommandEvents(GalaxyCampaignSave s)
        {
            if(s==null||body==0){commandJournal=null;commandEvents.Clear();return;}
            var intel=runtime.SurfaceIntel(body);
            if(intel==commandJournal&&intel.JournalRevision==commandJournalRevision)return;
            commandJournal=intel;commandJournalRevision=intel.JournalRevision;
            commandEvents.Clear();
            foreach(var e in intel.Memory.Contacts)if(e.Kind>=2)commandEvents.Add(e);
            commandEvents.Sort((a,b)=>b.Turn!=a.Turn?b.Turn.CompareTo(a.Turn):string.CompareOrdinal(a.Key,b.Key));
            commandEvent=Math.Min(commandEvent,Math.Max(0,commandEvents.Count-1));
        }

        private void CommandOrder(params string[] args){commandResult=runtime.FactionAction(args);}
        private GalaxyOperation CommandSelected(){return commandRows.Find(a=>a.Id==commandAsset);}
        private string CommandWorldName(GalaxyCampaignSave s,long id)
        {var w=GalaxyCampaignRules.Find(s,id);return w==null?"Deep space":w.Name;}
        private int CommandCount()
        {
            if(commandPage==CommandPage.Facilities&&commandBuild)return CommandBuilds.Length;
            if(commandPage==CommandPage.Logistics)return commandRoutes.Count;
            if(commandPage==CommandPage.Diplomacy)return commandRivals.Count;
            if(commandPage==CommandPage.Intel)return commandIntelEvents?commandEvents.Count:commandReports.Count;
            return commandRows.Count;
        }
        private int CommandFirst()
        {commandScroll=Math.Max(0,Math.Min(commandScroll,Math.Max(0,CommandCount()-1)/CommandRows));return commandScroll*CommandRows;}
        private static string CommandId(long id){return id.ToString(CultureInfo.InvariantCulture);}

        private void FocusCommand(GalaxyCampaignSave s,long world,Vector3D direction)
        {
            if(GalaxyCampaignRules.Find(s,world)==null||direction.LengthSquared()<.1)return;
            body=world;commandOrbit=false;commandWorld=world;commandTarget=false;commandView.Reset();
            FitCommandProjection();
            commandView.Focus(PlanetMapProjection.Coordinates(direction));commandSnapshot=null;
        }

        private void FitCommandProjection()
        {
            var px=canvas.Pixels(CommandChart);
            commandView.SetHorizontalFactor(px.Width/(2.0*px.Height));
        }

        private Color[] commandPalette;
        private GalaxyCampaignSave commandPaletteState;
        private int commandPaletteOwner=-2;
        private long commandPaletteDue;
        private void UpdateCommandPalette(GalaxyCampaignSave s,int owner)
        {
            if(s==null)return;
            long now=DateTime.UtcNow.Ticks;
            if(commandPaletteState==s&&commandPaletteOwner==owner&&now<commandPaletteDue)return;
            commandPaletteState=s;commandPaletteOwner=owner;commandPaletteDue=now+TimeSpan.TicksPerSecond;
            var next=new Color[s.Factions.Count];
            bool change=commandPalette==null||commandPalette.Length!=next.Length;
            for(int i=0;i<next.Length;i++)
            {
                next[i]=i==owner?CommandBlue:runtime.PlayerRelation(s.Factions[i])==Relation.Friendly?CommandGreen:CommandOrange;
                if(!change&&next[i]!=commandPalette[i])change=true;
            }
            if(change)commandPalette=next;
        }
        private Color CommandTerritory(int slot)
        {return commandPalette!=null&&slot>=0&&slot<commandPalette.Length?commandPalette[slot]:CommandDim;}
        private void SwitchCommandOrbit(bool orbit)
        {
            ResetChartGesture();commandTarget=false;commandOrbit=orbit;
            if(!orbit)return;
            Vector2D lo=new Vector2D(double.MaxValue),hi=new Vector2D(double.MinValue);
            foreach(var b in runtime.Bodies){var p=Coordinates(b);lo=Vector2D.Min(lo,p);hi=Vector2D.Max(hi,p);}
            var state=runtime.State;var region=state==null?null:state.Space;
            if(GalaxySpaceControl.Valid(region)){lo=new Vector2D(region.Left,region.Top);hi=lo+new Vector2D(region.Span);}
            else if(runtime.Bodies.Count==0){lo=Vector2D.Zero;hi=new Vector2D(1);}
            var rect=canvas.Pixels(CommandChart);
            commandCamera.Fit(lo,hi,new Vector2(rect.Width,rect.Height));
        }

        private void HandleCommandInput(Vector2 cursor,bool click)
        {
            var s=runtime.State;int owner=runtime.ReconOwner();
            RefreshCommand(s,owner);
            var input=MyAPIGateway.Input;int wheel=input.DeltaMouseScrollWheelValue();
            if(click)
            {
                if(CommandExpand.Contains(cursor))
                {
                    if(!commandOrbit)
                    {
                        var world=s==null?null:GalaxyCampaignRules.Find(s,body);
                        if(world!=null)viewport.Focus(PlanetMapProjection.Coordinates(commandView.Direction(new Vector2(.5f))));
                    }
                    commandTarget=false;Switch(commandOrbit?Mode.System:Mode.Planet);return;
                }
                if(CommandPlanet.Contains(cursor)){SwitchCommandOrbit(false);return;}
                if(CommandOrbit.Contains(cursor)){SwitchCommandOrbit(true);return;}
                for(int i=0;i<CommandTabs.Length;i++)if(CommandTab(i).Contains(cursor))
                {CommandSelectPage((CommandPage)i);return;}
                if(s!=null&&owner>=0)
                {
                    if(CommandFoot.Contains(cursor)&&cursor.Y>.845f&&cursor.X<.717f)
                    {
                        int slot=Math.Min(2,Math.Max(0,(int)((cursor.X-.031f)/.229f)));
                        if(slot<commandJobs.Count)
                        {
                            commandAsset=commandJobs[slot].Id;CommandSelectPage(CommandPage.Active);RefreshCommand(s,owner);
                            int index=commandRows.FindIndex(a=>a.Id==commandAsset);if(index>=0)commandScroll=index/CommandRows;
                        }
                        else if(slot-commandJobs.Count<commandRoutes.Count)
                        {
                            commandVoyage=commandRoutes[slot-commandJobs.Count].Id;
                            CommandSelectPage(CommandPage.Logistics);RefreshCommand(s,owner);
                        }
                        return;
                    }
                    if(commandPage==CommandPage.Orders||commandPage==CommandPage.Forces)
                        for(int i=0;i<CommandFilters.Length;i++)if(CommandFilter(i).Contains(cursor))
                        {commandFilter=i;commandSnapshot=null;commandScroll=0;commandTarget=false;return;}
                    if(commandPage==CommandPage.Intel&&commandIntelSwitch.Contains(cursor))
                    {commandIntelEvents=!commandIntelEvents;commandScroll=0;RefreshCommandEvents(s);return;}
                    if(commandPage==CommandPage.Facilities&&CommandBuild.Contains(cursor))
                    {commandBuild=!commandBuild;commandScroll=0;commandResult=null;return;}
                    if(commandPage==CommandPage.Orders&&CommandNewScout.Contains(cursor)&&CanSpawnCommandScout(owner))
                    {CommandOrder("/cq","scout","buy");return;}
                    if(CommandPrev.Contains(cursor)){commandScroll=Math.Max(0,commandScroll-1);return;}
                    if(CommandNext.Contains(cursor)){commandScroll++;CommandFirst();return;}
                    int first=CommandFirst();
                    for(int i=0;i<CommandRows&&first+i<CommandCount();i++)
                        if(CommandRow(i).Contains(cursor)){ChooseCommandRow(s,owner,first+i);return;}
                    if(CommandRight.Contains(cursor)&&runtime.FactionHq(owner)!=null){CommandDetailInput(s,owner,cursor);return;}
                }
            }
            if(CommandMid.Contains(cursor)&&wheel!=0){commandScroll-=Math.Sign(wheel);CommandFirst();return;}
            var rect=CommandChart;
            var px=canvas.ToPixels(cursor);
            if(HandleChartGesture(cursor,rect,commandView,commandCamera,!commandOrbit,true))return;
            if(!rect.Contains(cursor))return;
            if(wheel!=0)
            {
                if(commandOrbit)commandCamera.ChangeZoom(Math.Sign(wheel),px,CentreOf(canvas.Pixels(rect)));
                else commandView.ChangeZoom(Math.Sign(wheel),Local(rect,cursor));
            }
            if(!click||s==null)return;
            if(commandOrbit)
            {
                var hit=systemAtlas.Hit(commandCamera,canvas.Pixels(rect),runtime.Bodies,body,px);
                if(hit!=null){body=hit.Id;SwitchCommandOrbit(false);}
                return;
            }
            if(commandTarget)
            {
                var scout=CommandSelected();commandTarget=false;
                if(scout!=null&&scout.World==body&&scout.Kind==GalaxyOperations.Scout)
                {
                    commandResult=runtime.OrderScoutFromMap(scout.Id,body,commandView.Direction(Local(rect,cursor)),commandMission==1);
                }
                return;
            }
            PlanetMarker marker;
            if(TryPickMarker(s,px,out marker))
            {
                if(marker.Operation!=null&&marker.Operation.Owner==owner)
                {
                    if(IsOwnMapScout(marker.Operation,owner))SelectMapScout(marker.Operation);
                    else ClearMapScout();
                    CommandSelectPage(GalaxyOperations.Facility(marker.Operation)?CommandPage.Facilities:CommandPage.Orders);
                    commandFilter=0;commandAsset=marker.Operation.Id;RefreshCommand(s,owner);
                    int index=commandRows.FindIndex(a=>a.Id==commandAsset);if(index>=0)commandScroll=index/CommandRows;
                }
                else
                {
                    ClearMapScout();
                    if(marker.Headquarters!=null)runtime.Waypoint(marker.Headquarters);
                    else if(marker.Market!=null)runtime.MarketWaypoint(marker.Market);
                    else if(marker.Operation!=null)runtime.OperationWaypoint(marker.Operation);
                }
            }
            else ClearMapScout();
        }

        private void ChooseCommandRow(GalaxyCampaignSave s,int owner,int index)
        {
            commandResult=null;commandTarget=false;
            if(commandPage==CommandPage.Facilities&&commandBuild)
            {
                var def=CommandBuilds[index];
                if(def.Kind!=InstallationKind.Mine&&runtime.FactionHq(owner)!=null)CommandOrder("/cq","build",def.Symbol);
            }
            else if(commandPage==CommandPage.Logistics)commandVoyage=commandRoutes[index].Id;
            else if(commandPage==CommandPage.Diplomacy)commandRival=commandRivals[index];
            else if(commandPage==CommandPage.Intel){if(commandIntelEvents)commandEvent=index;else commandReport=index;}
            else
            {
                var asset=commandRows[index];
                commandAsset=asset.Id;
                if(IsOwnMapScout(asset,owner)&&asset.World==body&&!commandOrbit)SelectMapScout(asset);
                else ClearMapScout();
            }
        }

        private void CommandDetailInput(GalaxyCampaignSave s,int owner,Vector2 cursor)
        {
            if(commandPage==CommandPage.Overview)
            {
                var head=runtime.FactionHq(owner);
                if(head!=null&&CommandLocate.Contains(cursor))
                {
                    var w=GalaxyCampaignRules.Find(s,head.World);
                    if(w!=null)FocusCommand(s,head.World,head.Position-w.Centre);
                }
                return;
            }
            if(commandPage==CommandPage.Logistics)
            {
                var route=commandRoutes.Find(x=>x.Id==commandVoyage);
                if(route!=null&&CommandPrimary.Contains(cursor))
                {
                    if(CommissionableVoyage(route))runtime.CommissionVoyageFromMap(route.Id);
                    else if(route.Carrier!=0)runtime.VoyageWaypoint(route.Id);
                }
                return;
            }
            if(commandPage==CommandPage.Diplomacy)
            {
                if(CommandPrimary.Contains(cursor)&&commandRival>=0&&!s.Factions[commandRival].Player&&!GalaxyCampaignRules.SpecialEnemy(s.Factions[commandRival]))
                    CommandOrder("/cq","diplomacy",s.Factions[commandRival].Tag,"gift");
                return;
            }
            if(commandPage==CommandPage.Intel)
            {
                if(commandIntelEvents)
                {
                    if(commandEvents.Count>0&&CommandLocate.Contains(cursor))FocusCommand(s,body,commandEvents[commandEvent].Direction);
                    return;
                }
                if(commandReports.Count>0&&CommandLocate.Contains(cursor))
                {
                    var a=commandReports[commandReport];var w=GalaxyCampaignRules.Find(s,a.World);
                    if(w!=null)FocusCommand(s,a.World,a.Fix.LengthSquared()>1?a.Fix-w.Centre:TerritorialControl.Centre(a.Cell));
                }
                return;
            }
            if(commandBuild)return;
            var op=CommandSelected();
            if(op==null)
            {
                if(commandPage==CommandPage.Orders&&runtime.FactionHq(owner)!=null&&CommandPrimary.Contains(cursor))
                    CommandOrder("/cq","scout","buy");
                return;
            }
            var world=GalaxyCampaignRules.Find(s,op.World);
            if(CommandLocate.Contains(cursor)&&world!=null)
            {FocusCommand(s,op.World,runtime.PhysicalDirection(op,world,s.Turn));return;}
            var id=CommandId(op.Id);
            if(commandPage==CommandPage.Active&&GalaxyProduction.Pending(op)&&runtime.CanCancelRecruitment()&&CommandPrimary.Contains(cursor))
            {runtime.CancelRecruitment(op.Id);return;}
            if(GalaxyOperations.Facility(op))
            {
                var kind=(InstallationKind)op.Kind;int level=GalaxyFacilityBalance.Level(op);
                var recipes=GalaxyProduction.Options(kind);
                for(int i=0;i<recipes.Length&&i<6;i++)
                {
                    var recipe=recipes[i];
                    if(!CommandRecipe(i).Contains(cursor)||recipe.Level>level)continue;
                    if(kind==InstallationKind.OrbitalPort&&recipe.Voyage!=0&&runtime.CanPlanVoyage(recipe.Voyage))
                    {Switch(Mode.System);Reset();voyageSite=op.Id;voyageKind=recipe.Voyage;voyageCell=-1;}
                    else if(recipe.Kind<0&&recipe.Player)CommandOrder("/cq","recruit",id,recipe.Code);
                    return;
                }
                if(CommandPrimary.Contains(cursor)&&CommandCanUpgrade(op))CommandOrder("/cq","upgrade",id);
                return;
            }
            if(op.Kind!=GalaxyOperations.Scout)return;
            if(CommandRecall.Contains(cursor)){commandTarget=false;CommandOrder("/cq","scout","recall",id);return;}
            if(CommandPad.Contains(cursor)){commandTarget=false;commandResult=runtime.AssignScoutHomePad(op.Id);return;}
            for(int i=0;i<CommandMissions.Length;i++)if(CommandMissionBox(i).Contains(cursor))
            {commandMission=i;commandTarget=false;return;}
            if(!CommandPrimary.Contains(cursor))return;
            if(!runtime.ScoutPairExists(op.World,owner,op.Id))
            {if(op.World==runtime.PreferredBody)CommandOrder("/cq","scout","buy");return;}
            if(!GalaxyScout.IsOwnReady(op,s.Turn)||GalaxyExpeditions.HoldsCargo(s,op.Id)||world==null)return;
            if(commandMission==2){runtime.RecheckScoutContact(op.Id,op.World);return;}
            FocusCommand(s,op.World,runtime.PhysicalDirection(op,world,s.Turn));
            commandTarget=true;commandResult="Choose a destination on the planet map.";
        }
        private bool CanSpawnCommandScout(int owner)
        {
            long id=runtime.OwnScout(runtime.PreferredBody);
            return runtime.FactionHq(owner)!=null&&!runtime.ScoutPairExists(runtime.PreferredBody,owner,id);
        }
        private static bool CommandCanUpgrade(GalaxyOperation op)
        {return GalaxyFacilityBalance.Managed((InstallationKind)op.Kind)&&GalaxyFacilityBalance.Level(op)<5&&op.UpgradeReady==0;}
    }
}

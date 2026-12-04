using System;
using System.Globalization;
using Sandbox.ModAPI;
using VRageMath;

namespace Conquest
{
    // One admin tab: the real planet image with isolated forecast ownership and an event log.
    internal sealed class PoliticalSimulationView : IDisposable
    {
        private readonly PoliticalSimulation simulation;
        private readonly CampaignData data;
        private readonly FactionRegistry factions;
        private readonly PlanetGeography geography;
        private readonly PoliticalMapTexture political;
        private readonly PlanetMapViewport viewport=new PlanetMapViewport();
        private int selected;
        private long selectedAsset,selectedForce,selectedSight,selectedBattle;
        private readonly BattleView battleView=new BattleView();
        private bool perspective;
        private int panel;
        private string industryFeedback="";
        private static readonly ConquestRect IndustryExport=new ConquestRect(.70f,.265f,.25f,.045f);
        private readonly FogMapView fog=new FogMapView();
        private readonly StrategicForceView forceView=new StrategicForceView();
        private readonly DiplomacyView diplomacyView=new DiplomacyView();
        private bool showAssets=true;
        private readonly InstallationListView installations=new InstallationListView();
        private readonly CampaignNewsView news;
        private bool dragging,showScouts=true;
        private Vector2 dragStart,dragOrigin;
        private string feedback="";
        private int advanceRemaining,advanceStart,advancedCount;
        private CampaignColony capacitySource;
        private InfrastructureCapacity capacityCache;
        private ConquestRect map=new ConquestRect(.045f,.242f,.62f,.42f);
        private static readonly ConquestRect Back=new ConquestRect(.045f,.164f,.12f,.045f),
            Forward=new ConquestRect(.17f,.164f,.145f,.045f),AdvanceTen=new ConquestRect(.32f,.164f,.085f,.045f),Reset=new ConquestRect(.53f,.164f,.135f,.045f),
            PrevFaction=new ConquestRect(.045f,.704f,.12f,.04f),NextFaction=new ConquestRect(.17f,.704f,.105f,.04f),
            Focus=new ConquestRect(.49f,.704f,.175f,.04f),ScoutToggle=new ConquestRect(.28f,.704f,.10f,.04f),AssetToggle=new ConquestRect(.38f,.704f,.11f,.04f),ListToggle=new ConquestRect(.70f,.145f,.25f,.032f),FogToggle=new ConquestRect(.43f,.208f,.235f,.032f);
        public PoliticalSimulationView(CampaignData data,SphericalTerritories geometry,FactionRegistry factions,
            PlanetGeography geography,PoliticalSimulation simulation)
        {
            this.data=data;this.factions=factions;this.geography=geography;this.simulation=simulation;
            political=new PoliticalMapTexture(data,geometry,factions,simulation);
            news=new CampaignNewsView(simulation,data,factions,FocusEvent);
        }
        public void Open()
        {
            if(!simulation.Authorized)return;
            dragging=false;feedback="";Layout();
            if(!simulation.Started&&!simulation.Reset())feedback="Waiting for commissioned HQs.";
        }
        public void Layout()
        {
            Vector2 unit=MyScreenSpace.NormalizedSizeToPixels(new Vector2(1,1));
            float width=Math.Min(.62f,.84f*unit.Y/Math.Max(1,unit.X));
            map=new ConquestRect(.045f+(.62f-width)/2,.242f,width,width*unit.X/(2*Math.Max(1,unit.Y)));
        }
        public void Update()
        {
            if(!simulation.Authorized||!simulation.Started){advanceRemaining=0;return;}
            if(advanceRemaining>0)
            {
                if(simulation.CanAdvance&&simulation.Forward()){advanceRemaining--;advancedCount++;}
                else advanceRemaining=0;
                if(advanceRemaining==0||!simulation.CanAdvance)
                {
                    advanceRemaining=0;feedback="Advanced "+advancedCount+" admin hours.";
                    news.NotifyNew(advanceStart);
                }
            }
            if(!perspective)political.Step();
        }
        private Vector2 Local(Vector2 p){return new Vector2((p.X-map.X)/map.W,(p.Y-map.Y)/map.H);}
        private void FocusAsset(Installation a)
        {
            showAssets=true;selectedAsset=a.Id;selectedForce=selectedSight=selectedBattle=0;viewport.Reset();
            viewport.ChangeZoom(1,new Vector2(.5f,.5f));viewport.ChangeZoom(1,new Vector2(.5f,.5f));viewport.ChangeZoom(1,new Vector2(.5f,.5f));
            viewport.Centre(PlanetMapProjection.Coordinates(a.Direction));
        }
        private void FocusBattle(InstallationBattle b)
        {selectedBattle=b.Id;selectedAsset=selectedForce=selectedSight=0;FocusPosition(b.Direction);}
        private void FocusPosition(Vector3D direction)
        {
            viewport.Reset();for(int i=0;i<3;i++)viewport.ChangeZoom(1,new Vector2(.5f,.5f));
            viewport.Centre(PlanetMapProjection.Coordinates(direction));
        }
        private void FocusForce(MilitaryFormation f)
        {selectedForce=f.Id;selectedAsset=selectedSight=selectedBattle=0;FocusPosition(f.Position(simulation.Round,data.Radius));}
        private void FocusSight(Sighting sight)
        {selectedSight=sight.Id;selectedForce=selectedAsset=selectedBattle=0;perspective=true;FocusPosition(sight.Direction);news.SetPerspective(simulation.Current.Colonies[selected].Slot);}
        private void FocusEvent(CampaignEvent e)
        {
            if(!perspective||simulation.Current.Colonies[selected].Slot==e.ActorSlot)FocusFaction(e.ActorSlot);
            if(e.Kind==CampaignEventKind.ReconEngaged||e.Kind==CampaignEventKind.ScoutDestroyed||e.Kind==CampaignEventKind.ScoutRecalled||e.Kind==CampaignEventKind.ScoutRepaired)
            {if(e.Location.HasValue)FocusPosition(e.Location.Value);return;}
            if(e.Category==CampaignEventCategory.Battle||e.Kind==CampaignEventKind.FrontierLost)
            {panel=5;selectedBattle=e.SubjectId;selectedAsset=selectedForce=selectedSight=0;if(e.Location.HasValue)FocusPosition(e.Location.Value);return;}
            if(e.Category==CampaignEventCategory.Diplomacy)
            {panel=4;if(e.Location.HasValue)FocusPosition(e.Location.Value);return;}
            if(e.Force.HasValue){foreach(var f in simulation.Current.Colonies[selected].Forces)if(f.Id==e.Force.Value.Id){FocusForce(f);return;}return;}
            if(e.Sight!=null){FocusSight(simulation.Current.Colonies[selected].Knowledge.Find(e.Sight.Id)??e.Sight);return;}
            if(e.Kind==CampaignEventKind.ContactDiscovered)
            {
                foreach(var contact in simulation.Current.Colonies[selected].Contacts)if(contact.FactionId==e.TargetId){FocusPosition(contact.Position);return;}
            }

            if(e.Asset!=null)FocusAsset(e.Asset);
        }
        private void FocusFaction(int slot)
        {
            var state=simulation.Current;
            for(int i=0;i<state.Colonies.Count;i++)
            {
                if(state.Colonies[i].Slot!=slot)continue;
                selected=i;selectedAsset=selectedForce=selectedSight=selectedBattle=0;viewport.Reset();
                news.SetPerspective(perspective?state.Colonies[selected].Slot:-1);
                viewport.ChangeZoom(1,new Vector2(.5f,.5f));viewport.ChangeZoom(1,new Vector2(.5f,.5f));
                viewport.Centre(PlanetMapProjection.Coordinates(state.Colonies[i].Centre));return;
            }
        }
        public void Input(Vector2 cursor)
        {
            if(!simulation.Authorized)return;
            var input=MyAPIGateway.Input;if(input==null)return;
            if(input.IsNewRightMousePressed()&&map.Contains(cursor)){dragging=true;dragStart=Local(cursor);dragOrigin=viewport.Origin;}
            if(!input.IsRightMousePressed())dragging=false;
            if(dragging)viewport.Pan(dragOrigin,Local(cursor)-dragStart);
            int wheel=input.DeltaMouseScrollWheelValue();
            if(wheel!=0&&map.Contains(cursor)&&!dragging)viewport.ChangeZoom(Math.Sign(wheel),Local(cursor));
            if(!input.IsNewLeftMousePressed()||advanceRemaining>0)return;
            if(Reset.Contains(cursor))
            {
                if(simulation.Reset()){selected=0;selectedAsset=selectedForce=selectedSight=selectedBattle=0;news.Reset();news.SetPerspective(perspective?simulation.Current.Colonies[0].Slot:-1);viewport.Reset();feedback="New forecast from current live HQs.";}
                else feedback="No commissioned HQs available.";
                return;
            }
            if(!simulation.Started)return;
            if(Back.Contains(cursor)){if(simulation.Back())feedback="Reviewing stored round.";return;}
            if(Forward.Contains(cursor)||AdvanceTen.Contains(cursor))
            {
                if(simulation.CanAdvance)
                {
                    advanceRemaining=AdvanceTen.Contains(cursor)?10:1;
                    advanceStart=simulation.Latest;advancedCount=0;
                }
                return;
            }
            var state=simulation.Current;
            if(FogToggle.Contains(cursor)){perspective=!perspective;selectedSight=0;news.SetPerspective(perspective?state.Colonies[selected].Slot:-1);return;}
            if(ListToggle.Contains(cursor)){panel=(panel+1)%7;selectedBattle=0;return;}
            if(panel==1){if(installations.Input(cursor,state.Colonies[selected],FocusAsset))return;}
            else if(panel==6){if(IndustryExport.Contains(cursor)){if(!perspective)industryFeedback=simulation.ExportIndustry();return;}}
            else if(panel==5){if(battleView.Input(cursor,state,selected,perspective,FocusBattle))return;}
            else if(panel==4){if(diplomacyView.Input(cursor,state,selected,perspective,FocusPosition))return;}
            else if(panel>=2){if(forceView.Input(cursor,state.Colonies[selected],panel==3,FocusForce,FocusSight))return;}
            else if(news.Input(cursor))return;
            if(PrevFaction.Contains(cursor)){selected=Math.Max(0,selected-1);selectedAsset=selectedForce=selectedSight=selectedBattle=0;news.SetPerspective(perspective?state.Colonies[selected].Slot:-1);return;}
            if(NextFaction.Contains(cursor)){selected=Math.Min(state.Colonies.Count-1,selected+1);selectedAsset=selectedForce=selectedSight=selectedBattle=0;news.SetPerspective(perspective?state.Colonies[selected].Slot:-1);return;}
            if(AssetToggle.Contains(cursor)){showAssets=!showAssets;selectedAsset=0;return;}
            if(ScoutToggle.Contains(cursor)){showScouts=!showScouts;return;}
            if(Focus.Contains(cursor))
            {
                FocusFaction(state.Colonies[selected].Slot);return;
            }
            if(map.Contains(cursor)&&!dragging)
            {
                Vector2 pixel=MyScreenSpace.NormalizedToPixels(cursor);
                if(panel==5)
                {
                    long owner=state.Colonies[selected].Id;
                    foreach(var battle in state.Battles)
                    {
                        if(!battle.Active||perspective&&battle.Attacker!=owner&&battle.Defender!=owner||viewport.Zoom<4&&battle.Attacker!=owner&&battle.Defender!=owner)continue;
                        Vector2 pos;if(viewport.Project(PlanetMapProjection.Coordinates(battle.Direction),map,out pos)&&(MyScreenSpace.NormalizedToPixels(pos)-pixel).LengthSquared()<100){FocusBattle(battle);return;}
                    }
                }
                double closest=81;long hitForce=0,hitSight=0;int forceOwner=-1;
                for(int i=0;i<state.Colonies.Count;i++)
                {
                    if(perspective&&i!=selected||!VisibleForces(i))continue;
                    foreach(var f in state.Colonies[i].Forces)
                    {
                        if(f.Order==FormationOrder.Training)continue;
                        Vector2 pos;if(!viewport.Project(PlanetMapProjection.Coordinates(f.Position(state.Hour,data.Radius)),map,out pos))continue;
                        double distance=(MyScreenSpace.NormalizedToPixels(pos)-pixel).LengthSquared();
                        if(distance<closest){closest=distance;hitForce=f.Id;forceOwner=i;}
                    }
                }
                if(perspective&&viewport.Zoom>=4)foreach(var sight in state.Colonies[selected].Knowledge.Observations())
                {
                    if(sight.OwnerId==state.Colonies[selected].Id||!VisibleSight(sight))continue;
                    Vector2 pos;if(!viewport.Project(PlanetMapProjection.Coordinates(sight.Direction),map,out pos))continue;
                    double distance=(MyScreenSpace.NormalizedToPixels(pos)-pixel).LengthSquared();
                    if(distance<closest){closest=distance;hitSight=sight.Id;hitForce=0;}
                }
                if(hitSight!=0){selectedSight=hitSight;selectedAsset=selectedForce=selectedBattle=0;return;}
                if(hitForce!=0){selected=forceOwner;selectedForce=hitForce;selectedAsset=selectedSight=selectedBattle=0;return;}
                if(showAssets)
                {
                    Vector2 mouse=MyScreenSpace.NormalizedToPixels(cursor);
                    double best=100;long hit=0;int owner=-1;
                    for(int i=0;i<state.Colonies.Count;i++)
                    foreach(var asset in state.Colonies[i].Assets)
                    {
                        if(state.Colonies[i].Defeated||perspective&&i!=selected||!VisibleAsset(asset,i))continue;
                        Vector2 pos;
                        if(!viewport.Project(PlanetMapProjection.Coordinates(asset.Direction),map,out pos))continue;
                        double distance=(MyScreenSpace.NormalizedToPixels(pos)-mouse).LengthSquared();
                        if(distance<best){best=distance;hit=asset.Id;owner=i;}
                    }
                    if(hit!=0){selected=owner;selectedAsset=hit;selectedForce=selectedSight=selectedBattle=0;return;}
                }
                selectedAsset=selectedForce=selectedSight=selectedBattle=0;
                if(perspective)return;
                int slot=simulation.Classify(viewport.Direction(Local(cursor)));
                for(int i=0;i<state.Colonies.Count;i++)if(state.Colonies[i].Slot==slot){selected=i;break;}
            }
        }
        private bool VisibleForces(int faction){return viewport.Zoom>=4||viewport.Zoom>=2&&faction==selected;}
        private bool VisibleSight(Sighting s){return viewport.Zoom>=8||s.Mobile||s.Name.StartsWith("Headquarters",StringComparison.Ordinal);}
        private bool VisibleAsset(Installation a,int faction)
        {
            if(a.Kind==InstallationKind.Headquarters&&(a.Direction-simulation.Current.Colonies[faction].Centre).LengthSquared()<1e-14)return true;
            if(viewport.Zoom<4)return false;
            return viewport.Zoom>=8||a.Kind==InstallationKind.Headquarters||a.Kind==InstallationKind.MilitaryBase||a.Kind==InstallationKind.FrontierFort;
        }
        public void Draw(ConquestCanvas c)
        {
            if(!simulation.Authorized)return;
            c.Button(Back,"< Previous round",false,simulation.CanBack);
            c.Button(Forward,simulation.Round<simulation.Latest?"Next stored round >":"Simulate +1 round >",false,simulation.CanAdvance);
            c.Button(AdvanceTen,"+10 rounds",false,simulation.CanAdvance);
            c.Text("ROUND "+simulation.Round+" / "+Math.Max(0,simulation.Latest),.41f,.175f,.115f,.78f,ConquestCanvas.Gold);
            c.Button(Reset,"Restart forecast");
            c.Text("ADMIN FORECAST — LIVE WORLD UNCHANGED",.045f,.215f,.38f,.62f,ConquestCanvas.Gold);
            c.Button(FogToggle,perspective?"Faction intelligence / Fog":"Admin truth / No fog",perspective);
            c.Rect(map,ConquestCanvas.Ink);
            if(geography.Ready)
            {var texture=geography.Texture;c.Texture(texture.MaterialId,map,viewport.Crop(texture.Size.X,texture.Size.Y));}
            if(!simulation.Started)
            {c.Text("No commissioned HQs. Restart once ready.",.05f,.69f,.62f,.75f,Color.White);return;}
            var state=simulation.Current;
            if(perspective)fog.Draw(c,map,viewport,state.Colonies[selected],state.Hour,data,factions);
            else political.Draw(c,map,viewport);
            using(MyScreenSpace.UsingScissorRectangle(map.Bounds,MyScreenSpaceLayer.BelowHud))
            {
                for(int i=0;i<state.Colonies.Count;i++)
                {
                    if(perspective&&i!=selected)continue;
                    var colony=state.Colonies[i];if(colony.Defeated)continue;Vector2 pos;
                    Color color=factions.StarterColor(data.Territories[colony.Slot]);
                    if(showAssets&&viewport.Zoom>=4)foreach(var asset in colony.Assets)
                    {
                        if(!VisibleAsset(asset,i)||asset.Kind==InstallationKind.Headquarters&&(asset.Direction-colony.Centre).LengthSquared()<1e-14)continue;
                        if(!viewport.Project(PlanetMapProjection.Coordinates(asset.Direction),map,out pos))continue;
                        Color marker=asset.Level==0?ConquestCanvas.Gold:asset.Retiring?ConquestCanvas.Muted:color;
                        if(asset.Integrity<100&&asset.Level>0)c.Marker(pos,5,new Color(230,153,80),false);
                        c.Marker(pos,asset.Kind==InstallationKind.Headquarters?4:3,marker,asset.Id==selectedAsset);
                        if(asset.Id==selectedAsset)
                            c.MapLabel(asset.Definition.Symbol+asset.Id+(asset.Remaining>0?"*":""),new Vector2(pos.X+.005f,pos.Y-.007f),.085f,marker);
                    }
                    if(showScouts&&viewport.Zoom>=8)foreach(var scout in colony.Scouts)
                    {
                        if(!scout.Active||!viewport.Project(PlanetMapProjection.Coordinates(scout.Position),map,out pos))continue;
                        c.Marker(pos,scout.Integrity<100?4:2,scout.Integrity<100?ConquestCanvas.Gold:color,false);
                    }
                    if(VisibleForces(i))foreach(var force in colony.Forces)
                    {
                        if(force.Order==FormationOrder.Training||!viewport.Project(PlanetMapProjection.Coordinates(force.Position(state.Hour,data.Radius)),map,out pos))continue;
                        bool chosen=force.Id==selectedForce;
                        Color forceColor=DiplomacySystem.IsSortie(force)?new Color(244,111,100):color;
                        c.Marker(pos,chosen?6:4,forceColor,chosen);
                        if(chosen)
                        {
                            c.MapLabel(force.Name,new Vector2(pos.X+.008f,pos.Y-.010f),.13f,color);
                            if(force.Order==FormationOrder.Patrol||force.Order==FormationOrder.Return||force.Order==FormationOrder.Expedition||force.Order==FormationOrder.Investigate||force.Order==FormationOrder.Reinforce)
                            {
                                Vector3D from=force.Position(state.Hour,data.Radius);double distance=ForecastFrontier.Distance(from,force.To,data.Radius);
                                if(distance>.01)for(int k=1;k<=8;k++)
                                {Vector2 dot;if(viewport.Project(PlanetMapProjection.Coordinates(ForecastFrontier.AtDistance(from,force.To,distance*k/8,data.Radius)),map,out dot))c.Marker(dot,1,color,false);}
                            }
                        }
                    }
                    if(viewport.Project(PlanetMapProjection.Coordinates(colony.Centre),map,out pos))
                    {
                        c.Marker(pos,4,color,i==selected);
                        c.MapLabel(colony.Tag,new Vector2(pos.X+.008f,pos.Y-.008f),.10f,color);
                    }
                }
            }
            if(perspective&&viewport.Zoom>=4)
            {
                using(MyScreenSpace.UsingScissorRectangle(map.Bounds,MyScreenSpaceLayer.BelowHud))
                foreach(var sight in state.Colonies[selected].Knowledge.Observations())
                {
                    Vector2 pos;if(sight.OwnerId==state.Colonies[selected].Id||!VisibleSight(sight)||!viewport.Project(PlanetMapProjection.Coordinates(sight.Direction),map,out pos))continue;
                    Color color=state.Hour-sight.Hour>FactionKnowledge.FreshHours?ConquestCanvas.Muted:factions.StarterColor(data.Territories[sight.Slot]);
                    c.Marker(pos,sight.Mobile?4:3,color,sight.Id==selectedSight);
                    if(sight.Id==selectedSight)c.MapLabel(sight.Tag+" "+sight.Name,new Vector2(pos.X+.005f,pos.Y-.008f),.15f,color);
                }
            }
            using(MyScreenSpace.UsingScissorRectangle(map.Bounds,MyScreenSpaceLayer.BelowHud))
            {
                diplomacyView.DrawMarkers(c,state,selected,perspective,viewport,map);
                battleView.DrawMarkers(c,state,selected,perspective,viewport,map,selectedBattle);
            }
            string lod=viewport.Zoom<4?"Faction overview":viewport.Zoom<8?"Strategic sites":"Local detail";
            c.Text(lod+" | Wheel zoom / RMB pan | AI "+simulation.LastTiming.TotalMs.ToString("F2",CultureInfo.InvariantCulture)+" ms (peak "+simulation.PeakStepMs.ToString("F2",CultureInfo.InvariantCulture)+")",map.X,map.Y+map.H+.006f,map.W,.60f,ConquestCanvas.Muted);
            c.Rect(new ConquestRect(.045f,.69f,.62f,.001f),ConquestCanvas.Hairline);
            c.Button(PrevFaction,"< Faction",false,selected>0);
            c.Button(NextFaction,"Faction >",false,selected+1<state.Colonies.Count);
            c.Button(Focus,"Focus selected HQ");
            c.Button(ScoutToggle,"Scouts",showScouts);
            c.Button(AssetToggle,"Assets",showAssets);
            var f=state.Colonies[selected];
            Color owner=factions.StarterColor(data.Territories[f.Slot]);
            c.Text(f.Name+" / "+(f.Defeated?"SURRENDERED":f.Doctrine.Name),.045f,.754f,.62f,.82f,owner);
            if(capacitySource!=f){capacitySource=f;capacityCache=new InfrastructureCapacity(f);}
            var capacity=capacityCache;
            Installation inspected=null;
            foreach(var asset in f.Assets)if(asset.Id==selectedAsset){inspected=asset;break;}
            c.Text("Treasury "+CampaignRules.Money(f.Credits)+"  |  Net "+CampaignRules.Money(capacity.Income-capacity.Upkeep)+"/hour",.045f,.786f,.62f,.66f,Color.White);
            MilitaryFormation? inspectedForce=null;foreach(var force in f.Forces)if(force.Id==selectedForce){inspectedForce=force;break;}
            Sighting inspectedSight=perspective?f.Knowledge.Find(selectedSight):null;
            bool battleSelected=panel==5&&selectedBattle>0&&selectedBattle<=state.Battles.Count;
            if(battleSelected)
            {
                var battle=state.Battles[(int)selectedBattle-1];
                if(perspective&&battle.Attacker!=f.Id&&battle.Defender!=f.Id)selectedBattle=0;
                else
                {
                    c.Text("Battle #"+battle.Id+" / "+battle.AssetName+" / "+battle.Phase+" | Integrity "+battle.Integrity+"% | Groups "+battle.Attackers+"/"+battle.Defenders,.045f,.816f,.62f,.66f,Color.White);
                    string loss=perspective?(battle.Attacker==f.Id?battle.AttackInfantryLost+" infantry / "+battle.AttackRoversLost+" rovers":battle.DefenseInfantryLost+" infantry / "+battle.DefenseRoversLost+" rovers"):("A "+battle.AttackInfantryLost+"/"+battle.AttackRoversLost+" | D "+battle.DefenseInfantryLost+"/"+battle.DefenseRoversLost);
                    c.Text("Engaged "+battle.EngagementHours+"h | Occupation "+battle.OccupationHours+"/2h | Losses "+loss,.045f,.846f,.62f,.64f,ConquestCanvas.Muted);
                }
            }
            else if(inspectedForce.HasValue)
            {
                var force=inspectedForce.Value;int eta=force.Order==FormationOrder.Training?force.ReadyHour-state.Hour:Math.Max(0,force.ArrivalHour-state.Hour);
                c.Text(force.Name+" | "+force.Order+" | "+force.Infantry+" infantry / "+force.Rovers+" rovers | Strength "+force.Strength,.045f,.816f,.62f,.66f,Color.White);
                c.Text("Base "+force.HomeId+" | Target "+force.TargetId+(force.MissionWar!=0?" | War #"+force.MissionWar:"")+" | ETA "+eta+"h | Supply "+force.Supply+"/"+MilitaryFormation.Endurance+" | Upkeep "+CampaignRules.Money(force.Upkeep)+"/h",.045f,.846f,.62f,.64f,ConquestCanvas.Muted);
            }
            else if(inspectedSight!=null)
            {
                c.Text(inspectedSight.Tag+" / "+(inspectedSight.Command?"Command HQ "+inspectedSight.Id:inspectedSight.Name)+" | Observed "+(inspectedSight.Kind==SightingKind.Scout?"integrity % ":inspectedSight.Mobile?"strength ":"level ")+inspectedSight.Level,.045f,.816f,.62f,.66f,Color.White);
                c.Text("Last recorded "+(state.Hour-inspectedSight.Hour)+"h ago | Not guaranteed current | No hidden live details",.045f,.846f,.62f,.64f,ConquestCanvas.Muted);
            }
            else if(inspected!=null)
            {
                string status=inspected.Retiring?"Retiring":inspected.Level==0?"Construction":inspected.Remaining>0?"Upgrade to L"+inspected.TargetLevel:"Operational";
                c.Text((inspected.Id==f.CapitalId?"Command HQ "+inspected.Id:inspected.Name)+" | Level "+(inspected.Level==0?"I pending":inspected.Level.ToString())+" | "+status+" | Integrity "+inspected.Integrity+"%"+(inspected.Remaining>0?" ("+inspected.Remaining+"h remaining)":"")+" | Invested "+CampaignRules.Money(inspected.PaidCost),.045f,.816f,.62f,.66f,Color.White);
                c.Text("Virtual site: "+inspected.Position.X.ToString("F0",CultureInfo.InvariantCulture)+", "+inspected.Position.Y.ToString("F0",CultureInfo.InvariantCulture)+", "+inspected.Position.Z.ToString("F0",CultureInfo.InvariantCulture)+" | Garrison "+inspected.Garrison+" | Upkeep "+CampaignRules.Money(inspected.Definition.Upkeep*inspected.Level+inspected.Garrison*500L)+"/h",.045f,.846f,.62f,.64f,ConquestCanvas.Muted);
            }
            else
            {
                c.Text("Installations "+capacity.Operational+" | Projects "+capacity.Projects+" | Area "+simulation.Area(f).ToString("N1",CultureInfo.InvariantCulture)+" km² | "+f.FrontierStatus,.045f,.816f,.62f,.66f,Color.White);
                c.Text("Admin "+capacity.AdminUsed+"/"+capacity.Admin+" | Supply "+capacity.SupplyUsed+"/"+capacity.Supply+" | Security "+capacity.SecurityUsed+"/"+capacity.Security+" | Work "+capacity.WorkUsed+"/"+capacity.Work,.045f,.846f,.62f,.64f,ConquestCanvas.Muted);
            }
            c.Text(string.IsNullOrEmpty(simulation.LastFailure)?"Forces "+f.Forces.Count+"/"+capacity.FormationSupport+" | Scouts "+f.Scouts.Count+"/"+capacity.Scouts+" | Contacts "+f.Contacts.Count+" | Wars "+ActiveWars(state,selected)+" | Sightings "+f.Knowledge.Count+(advanceRemaining>0?" | Advancing "+advanceRemaining:""):simulation.LastFailure,.045f,.877f,.62f,.62f,ConquestCanvas.Muted);
            c.Button(ListToggle,panel==0?"View: News >":panel==1?"View: Installations >":panel==2?"View: Formations >":panel==3?"View: Intelligence >":panel==4?"View: Diplomacy >":panel==5?"View: Battles >":"View: Industry >");
            if(panel==1)installations.Draw(c,f,selectedAsset);else if(panel==4)diplomacyView.Draw(c,state,selected,perspective);else if(panel==5)battleView.Draw(c,state,selected,perspective,selectedBattle);else if(panel==6)DrawIndustry(c,f,capacity);else if(panel>=2)forceView.Draw(c,f,panel==3,state.Hour,panel==3?selectedSight:selectedForce);else news.Draw(c);
        }
        private static int ActiveWars(CampaignState state,int index)
        {int count=0;for(int j=0;j<state.Colonies.Count;j++)if(state.WarIds[index,j]!=0)count++;return count;}
        private void DrawIndustry(ConquestCanvas c,CampaignColony faction,InfrastructureCapacity cap)
        {
            c.Text("INDUSTRY / NATIVE DATA",.70f,.18f,.25f,.85f,Color.White);
            c.Text("Recon support: "+faction.Scouts.Count+"/"+cap.Scouts,.70f,.22f,.25f,.65f,ConquestCanvas.Muted);
            c.Button(IndustryExport,"Export native definitions",false,!perspective);
            c.Text(perspective?"Admin truth required.":industryFeedback,.70f,.325f,.25f,.57f,ConquestCanvas.Gold);
            c.Text("Prefab BOMs / production recipes",.70f,.405f,.25f,.62f,Color.White);
            c.Text("Ore detector / voxel material definitions",.70f,.445f,.25f,.58f,ConquestCanvas.Muted);
            c.Text("Resource production not yet enabled",.70f,.50f,.25f,.64f,ConquestCanvas.Gold);
            c.Text("Existing forecast uses legacy SC economy",.70f,.54f,.25f,.57f,ConquestCanvas.Muted);
            int damaged=0;foreach(var scout in faction.Scouts)if(scout.Integrity<100)damaged++;
            c.Text("Damaged recon vehicles: "+damaged,.70f,.60f,.25f,.65f,Color.White);
        }
        public void Dispose(){political.Dispose();}
    }
}

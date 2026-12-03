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
        private long selectedAsset;
        private bool showAssets=true,showList;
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
            Focus=new ConquestRect(.49f,.704f,.175f,.04f),ScoutToggle=new ConquestRect(.28f,.704f,.10f,.04f),AssetToggle=new ConquestRect(.38f,.704f,.11f,.04f),ListToggle=new ConquestRect(.70f,.145f,.25f,.032f);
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
            political.Step();
        }
        private Vector2 Local(Vector2 p){return new Vector2((p.X-map.X)/map.W,(p.Y-map.Y)/map.H);}
        private void FocusAsset(Installation a)
        {
            showAssets=true;selectedAsset=a.Id;viewport.Reset();
            viewport.ChangeZoom(1,new Vector2(.5f,.5f));viewport.ChangeZoom(1,new Vector2(.5f,.5f));viewport.ChangeZoom(1,new Vector2(.5f,.5f));
            viewport.Centre(PlanetMapProjection.Coordinates(a.Direction));
        }
        private void FocusEvent(CampaignEvent e)
        {
            FocusFaction(e.ActorSlot);
            if(e.Asset!=null)FocusAsset(e.Asset);
        }
        private void FocusFaction(int slot)
        {
            var state=simulation.Current;
            for(int i=0;i<state.Colonies.Count;i++)
            {
                if(state.Colonies[i].Slot!=slot)continue;
                selected=i;selectedAsset=0;viewport.Reset();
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
                if(simulation.Reset()){selected=0;selectedAsset=0;news.Reset();viewport.Reset();feedback="New forecast from current live HQs.";}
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
            if(ListToggle.Contains(cursor)){showList=!showList;return;}
            if(showList){if(installations.Input(cursor,state.Colonies[selected],FocusAsset))return;}
            else if(news.Input(cursor))return;
            if(PrevFaction.Contains(cursor)){selected=Math.Max(0,selected-1);selectedAsset=0;return;}
            if(NextFaction.Contains(cursor)){selected=Math.Min(state.Colonies.Count-1,selected+1);selectedAsset=0;return;}
            if(AssetToggle.Contains(cursor)){showAssets=!showAssets;selectedAsset=0;return;}
            if(ScoutToggle.Contains(cursor)){showScouts=!showScouts;return;}
            if(Focus.Contains(cursor))
            {
                FocusFaction(state.Colonies[selected].Slot);return;
            }
            if(map.Contains(cursor)&&!dragging)
            {
                if(showAssets)
                {
                    Vector2 mouse=MyScreenSpace.NormalizedToPixels(cursor);
                    double best=100;long hit=0;int owner=-1;
                    for(int i=0;i<state.Colonies.Count;i++)
                    foreach(var asset in state.Colonies[i].Assets)
                    {
                        if(!VisibleAsset(asset,i))continue;
                        Vector2 pos;
                        if(!viewport.Project(PlanetMapProjection.Coordinates(asset.Direction),map,out pos))continue;
                        double distance=(MyScreenSpace.NormalizedToPixels(pos)-mouse).LengthSquared();
                        if(distance<best){best=distance;hit=asset.Id;owner=i;}
                    }
                    if(hit!=0){selected=owner;selectedAsset=hit;return;}
                }
                selectedAsset=0;
                int slot=simulation.Classify(viewport.Direction(Local(cursor)));
                for(int i=0;i<state.Colonies.Count;i++)if(state.Colonies[i].Slot==slot){selected=i;break;}
            }
        }
        private bool VisibleAsset(Installation a,int faction)
        {
            if(a.Id==simulation.Current.Colonies[faction].Assets[0].Id)return true;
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
            c.Text("ADMIN FORECAST ONLY — LIVE WORLD UNCHANGED",.045f,.215f,.62f,.64f,ConquestCanvas.Gold);
            c.Rect(map,ConquestCanvas.Ink);
            if(geography.Ready)
            {var texture=geography.Texture;c.Texture(texture.MaterialId,map,viewport.Crop(texture.Size.X,texture.Size.Y));}
            if(!simulation.Started)
            {c.Text("No commissioned HQs. Restart once ready.",.05f,.69f,.62f,.75f,Color.White);return;}
            political.Draw(c,map,viewport);
            var state=simulation.Current;
            using(MyScreenSpace.UsingScissorRectangle(map.Bounds,MyScreenSpaceLayer.BelowHud))
            {
                for(int i=0;i<state.Colonies.Count;i++)
                {
                    var colony=state.Colonies[i];Vector2 pos;
                    Color color=factions.StarterColor(data.Territories[colony.Slot]);
                    if(showAssets&&viewport.Zoom>=4)foreach(var asset in colony.Assets)
                    {
                        if(!VisibleAsset(asset,i)||asset.Kind==InstallationKind.Headquarters&&asset.Id==colony.Assets[0].Id)continue;
                        if(!viewport.Project(PlanetMapProjection.Coordinates(asset.Direction),map,out pos))continue;
                        Color marker=asset.Level==0?ConquestCanvas.Gold:asset.Retiring?ConquestCanvas.Muted:color;
                        c.Marker(pos,asset.Kind==InstallationKind.Headquarters?4:3,marker,asset.Id==selectedAsset);
                        if(asset.Id==selectedAsset)
                            c.MapLabel(asset.Definition.Symbol+asset.Id+(asset.Remaining>0?"*":""),new Vector2(pos.X+.005f,pos.Y-.007f),.085f,marker);
                    }
                    if(showScouts&&viewport.Zoom>=8)foreach(var scout in colony.Scouts)
                    {
                        if(!scout.Active||!viewport.Project(PlanetMapProjection.Coordinates(scout.Position),map,out pos))continue;
                        c.Marker(pos,2,color,false);
                    }
                    if(viewport.Project(PlanetMapProjection.Coordinates(colony.Centre),map,out pos))
                    {
                        c.Marker(pos,4,color,i==selected);
                        c.MapLabel(colony.Tag,new Vector2(pos.X+.008f,pos.Y-.008f),.10f,color);
                    }
                }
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
            c.Text(f.Name+" / "+f.Doctrine.Name,.045f,.754f,.62f,.82f,owner);
            if(capacitySource!=f){capacitySource=f;capacityCache=new InfrastructureCapacity(f);}
            var capacity=capacityCache;
            Installation inspected=null;
            foreach(var asset in f.Assets)if(asset.Id==selectedAsset){inspected=asset;break;}
            c.Text("Treasury "+CampaignRules.Money(f.Credits)+"  |  Net "+CampaignRules.Money(capacity.Income-capacity.Upkeep)+"/hour",.045f,.786f,.62f,.66f,Color.White);
            if(inspected!=null)
            {
                string status=inspected.Retiring?"Retiring":inspected.Level==0?"Construction":inspected.Remaining>0?"Upgrade to L"+inspected.TargetLevel:"Operational";
                c.Text(inspected.Name+" | Level "+(inspected.Level==0?"I pending":inspected.Level.ToString())+" | "+status+(inspected.Remaining>0?" ("+inspected.Remaining+"h remaining)":"")+" | Invested "+CampaignRules.Money(inspected.PaidCost),.045f,.816f,.62f,.66f,Color.White);
                c.Text("Virtual site: "+inspected.Position.X.ToString("F0",CultureInfo.InvariantCulture)+", "+inspected.Position.Y.ToString("F0",CultureInfo.InvariantCulture)+", "+inspected.Position.Z.ToString("F0",CultureInfo.InvariantCulture)+" | Upkeep "+CampaignRules.Money(inspected.Definition.Upkeep*inspected.Level)+"/h",.045f,.846f,.62f,.64f,ConquestCanvas.Muted);
            }
            else
            {
                c.Text("Installations "+capacity.Operational+" | Projects "+capacity.Projects+" | Area "+simulation.Area(f).ToString("N1",CultureInfo.InvariantCulture)+" km² | "+f.FrontierStatus,.045f,.816f,.62f,.66f,Color.White);
                c.Text("Admin "+capacity.AdminUsed+"/"+capacity.Admin+" | Supply "+capacity.SupplyUsed+"/"+capacity.Supply+" | Security "+capacity.SecurityUsed+"/"+capacity.Security+" | Work "+capacity.WorkUsed+"/"+capacity.Work,.045f,.846f,.62f,.64f,ConquestCanvas.Muted);
            }
            c.Text(string.IsNullOrEmpty(simulation.LastFailure)?"Scouts "+f.Scouts.Count+" | Contacts "+f.Contacts.Count+" | Audit text "+(simulation.DecisionChars*2.0/1048576).ToString("F1",CultureInfo.InvariantCulture)+" MiB (payload only)"+(advanceRemaining>0?" | Advancing "+advanceRemaining:""):simulation.LastFailure,.045f,.877f,.62f,.62f,ConquestCanvas.Muted);
            c.Button(ListToggle,showList?"Show campaign news":"Show installation list",showList);
            if(showList)installations.Draw(c,f,selectedAsset);else news.Draw(c);
        }
        public void Dispose(){political.Dispose();}
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using VRageMath;

namespace Conquest
{
    internal sealed partial class GalaxyCampaignScreen
    {
        private enum FactionPageMode { Orders, Sites, Build }
        private FactionPageMode factionMode;
        private int factionPage;
        private long factionSite;
        private string factionResult;
        private static readonly ConquestRect FactionTab=new ConquestRect(.376f,.104f,.101f,.041f);
        private static readonly ConquestRect FactionOrders=new ConquestRect(.459f,.212f,.143f,.038f),
            FactionSites=new ConquestRect(.608f,.212f,.149f,.038f),FactionBuild=new ConquestRect(.763f,.212f,.163f,.038f),
            FactionPrev=new ConquestRect(.459f,.727f,.091f,.035f),FactionNext=new ConquestRect(.834f,.727f,.091f,.035f),
            FactionUpgrade=new ConquestRect(.459f,.681f,.466f,.038f);
        private const int FactionRows=6;
        private static ConquestRect FactionRow(int i){return new ConquestRect(.459f,.330f+i*.054f,.466f,.045f);}
        private static readonly ConquestRect ScoutSurvey=new ConquestRect(.459f,.438f,.228f,.045f),ScoutSweepArea=new ConquestRect(.697f,.438f,.228f,.045f);
        private static string Credits(long value){return value.ToString("N0",CultureInfo.InvariantCulture)+" SC";}

        private List<GalaxyOperation> FactionFacilities(GalaxyCampaignSave s,int owner)
        {
            var sites=s.Operations.FindAll(x=>x.Owner==owner&&GalaxyOperations.Facility(x));
            sites.Sort((a,b)=>a.World==b.World?a.Id.CompareTo(b.Id):
                a.World==body?-1:b.World==body?1:a.World.CompareTo(b.World));
            return sites;
        }

        private static readonly InstallationDefinition[] FactionBuilds=Array.FindAll(AssetCatalogue.Entries,x=>
            x.Kind!=InstallationKind.Headquarters&&x.Kind!=InstallationKind.FrontierFort&&GalaxyFacilityBalance.Managed(x.Kind));
        private int FactionFirst(int count)
        {
            factionPage=Math.Max(0,Math.Min(factionPage,(Math.Max(0,count-1))/FactionRows));
            return factionPage*FactionRows;
        }
        private void FactionSwitch(FactionPageMode mode)
        {factionMode=mode;factionPage=0;factionResult=null;}
        private void FactionOrder(params string[] args){factionResult=runtime.FactionAction(args);}

        private void FactionInput(Vector2 cursor)
        {
            if(FactionOrders.Contains(cursor)){factionSite=0;FactionSwitch(FactionPageMode.Orders);return;}
            if(FactionSites.Contains(cursor)){FactionSwitch(FactionPageMode.Sites);return;}
            if(FactionBuild.Contains(cursor)){FactionSwitch(FactionPageMode.Build);return;}
            var state=runtime.State;int owner=runtime.ReconOwner();
            if(state==null||owner<0||runtime.FactionHq(owner)==null)return;
            if(FactionPrev.Contains(cursor)){factionPage=Math.Max(0,factionPage-1);return;}
            if(FactionNext.Contains(cursor)){factionPage++;return;}
            if(factionMode==FactionPageMode.Sites)
            {
                var sites=FactionFacilities(state,owner);int start=FactionFirst(sites.Count);
                for(int i=0;i<FactionRows&&start+i<sites.Count;i++)
                    if(FactionRow(i).Contains(cursor))
                    {factionSite=sites[start+i].Id;FactionSwitch(FactionPageMode.Orders);return;}
                return;
            }
            if(factionMode==FactionPageMode.Build)
            {
                int start=FactionFirst(FactionBuilds.Length);
                for(int i=0;i<FactionRows&&start+i<FactionBuilds.Length;i++)
                {
                    var def=FactionBuilds[start+i];
                    if(def.Kind!=InstallationKind.Mine&&FactionRow(i).Contains(cursor))
                    {FactionOrder("/cq","build",def.Symbol);return;}
                }
                return;
            }
            var site=state.Operations.Find(x=>x.Id==factionSite&&x.Owner==owner&&GalaxyOperations.Facility(x));
            if(site==null)
            {
                long scout=runtime.OwnScout(runtime.PreferredBody);
                if(FactionRow(0).Contains(cursor))
                {
                    if(runtime.ScoutPairExists(runtime.PreferredBody,owner,scout))FactionOrder("/cq","scout","board",scout.ToString(CultureInfo.InvariantCulture));
                    else FactionOrder("/cq","scout","buy");
                }
                if(scout!=0&&(ScoutSurvey.Contains(cursor)||ScoutSweepArea.Contains(cursor)))
                {bool sweep=ScoutSweepArea.Contains(cursor);body=runtime.PreferredBody;Switch(Mode.Planet);dispatchScout=scout;dispatchSweep=sweep;return;}
                if(scout!=0&&FactionRow(3).Contains(cursor))
                    FactionOrder("/cq","scout","recall",scout.ToString(CultureInfo.InvariantCulture));
                if(scout!=0&&FactionRow(4).Contains(cursor))factionResult=runtime.AssignScoutHomePad(scout);
                if(scout!=0&&FactionRow(5).Contains(cursor))runtime.RecheckScoutContact(scout,runtime.PreferredBody);
                return;
            }
            var kind=(InstallationKind)site.Kind;
            int level=GalaxyFacilityBalance.Level(site);
            var recipes=GalaxyProduction.Options(kind);
            int first=FactionFirst(recipes.Length);
            for(int i=0;i<FactionRows&&first+i<recipes.Length;i++)
            {
                var recipe=recipes[first+i];
                if(!FactionRow(i).Contains(cursor)||recipe.Level>level)continue;
                if(kind==InstallationKind.OrbitalPort&&recipe.Voyage!=0&&runtime.CanPlanVoyage(recipe.Voyage))
                {
                    Switch(Mode.System);Reset();voyageSite=site.Id;voyageKind=recipe.Voyage;voyageCell=-1;
                }
                else if(recipe.Kind<0&&recipe.Player)
                    FactionOrder("/cq","recruit",site.Id.ToString(CultureInfo.InvariantCulture),recipe.Code);
                return;
            }
            if(FactionUpgrade.Contains(cursor)&&CanOfferUpgrade(site))
                FactionOrder("/cq","upgrade",site.Id.ToString(CultureInfo.InvariantCulture));
        }

        private static bool CanOfferUpgrade(GalaxyOperation site)
        {return GalaxyFacilityBalance.Managed((InstallationKind)site.Kind)&&GalaxyFacilityBalance.Level(site)<5&&site.UpgradeReady==0;}

        private void DrawFactionPager(int count)
        {
            FactionFirst(count);
            if(count<=FactionRows)return;
            int pages=(count+FactionRows-1)/FactionRows;
            canvas.Button(FactionPrev,"Previous",false,factionPage>0);
            canvas.Button(FactionNext,"Next",false,factionPage+1<pages);
            canvas.Text("PAGE "+(factionPage+1)+" / "+pages,.649f,.733f,.149f,.55f,Muted);
        }

        private void DrawFactionManagement(GalaxyCampaignSave s)
        {
            DrawAtlasFrame();
            canvas.Rect(new ConquestRect(.051f,.183f,.378f,.656f),ConquestCanvas.Panel);
            canvas.Rect(new ConquestRect(.444f,.183f,.501f,.656f),ConquestCanvas.Panel);
            canvas.Section("YOUR FACTION",.067f,.207f,.335f,ConquestCanvas.Gold);
            var native=runtime.NativePlayerFaction();
            int owner=runtime.ReconOwner();
            if(native==null)
            {
                canvas.Text("You don’t have a faction",.067f,.257f,.339f,.78f,Color.White);
                canvas.Wrapped("Open the Space Engineers Terminal, choose Factions, then create or join one. Build and power a Conquest AI Core on your station to establish HQ.",
                    new ConquestRect(.067f,.313f,.335f,.2f),.61f,.031f,5,Muted);
                return;
            }
            canvas.Text(native.Name+" ["+native.Tag+"]",.067f,.255f,.339f,.78f,Color.White);
            var head=runtime.FactionHq(owner);
            if(s==null||owner<0||head==null)
            {
                canvas.Text("No headquarters",.067f,.320f,.339f,.72f,Color.White);
                canvas.Wrapped("Place one Conquest AI Core on your faction-owned station in a valid claim area and give it power. The station itself becomes HQ; there is no HQ to buy.",
                    new ConquestRect(.067f,.368f,.335f,.16f),.59f,.031f,5,Muted);
                canvas.Wrapped(runtime.CoreStatusText,new ConquestRect(.067f,.535f,.335f,.09f),.54f,.028f,3,ConquestCanvas.Gold);
                return;
            }
            canvas.Text("TREASURY  "+Credits(s.Factions[owner].Credits),.067f,.309f,.339f,.60f,ConquestCanvas.Gold);
            canvas.Section("HEADQUARTERS  /  TIER "+head.Level,.067f,.367f,.335f,Color.White);
            var world=GalaxyCampaignRules.Find(s,head.World);
            canvas.Text((world==null?"Unknown world":world.Name)+"  /  Sector "+(head.Cell+1),.067f,.411f,.339f,.59f,Muted);
            var hq=runtime.HqSurvey;
            if(hq.Available&&hq.World==head.World&&hq.Faction==native.FactionId)
            {
                canvas.Text(hq.GridName??"Core station",.067f,.453f,.339f,.68f,Color.White);
                canvas.Text(hq.Online?"CORE ONLINE":"CORE OFFLINE  /  RESTORE POWER",.067f,.492f,.339f,.57f,hq.Online?ConquestCanvas.Accent:ConquestCanvas.Gold);
                canvas.Text(hq.Blocks+" blocks   /   "+hq.Assemblers+" assemblers   /   "+hq.Refineries+" refineries",.067f,.534f,.339f,.56f,Muted);
                canvas.Text(GalaxyPlayerHq.PowerText(hq.Power)+" MW available output capacity",.067f,.568f,.339f,.56f,Muted);
                if(hq.Level>=5)canvas.Section("MAXIMUM TIER",.067f,.629f,.335f,ConquestCanvas.Accent);
                else
                {
                    canvas.Section("NEXT MILESTONE  /  TIER "+(hq.Level+1),.067f,.629f,.335f,ConquestCanvas.Accent);
                    var goals=hq.NextGoals();
                    for(int i=0;i<goals.Length;i++)canvas.Text(goals[i],.067f,.669f+i*.032f,.342f,.53f,Color.White);
                }
            }
            else canvas.Wrapped("HQ grid not available for inspection. Visit your Core station to see block and power requirements.",
                new ConquestRect(.067f,.468f,.335f,.12f),.59f,.031f,4,Muted);

            canvas.Button(FactionOrders,"Orders",factionMode==FactionPageMode.Orders);
            canvas.Button(FactionSites,"Facilities",factionMode==FactionPageMode.Sites);
            canvas.Button(FactionBuild,"Build here",factionMode==FactionPageMode.Build);
            if(factionMode==FactionPageMode.Sites)
            {
                var sites=FactionFacilities(s,owner);int start=FactionFirst(sites.Count);
                canvas.Section("SELECT A FACILITY",.459f,.278f,.466f,ConquestCanvas.Gold);
                if(sites.Count==0)canvas.Text("No facilities yet. Use Build here to commission one.",.459f,.337f,.466f,.58f,Muted);
                for(int i=0;i<FactionRows&&start+i<sites.Count;i++)
                {
                    var site=sites[start+i];var location=GalaxyCampaignRules.Find(s,site.World);
                    canvas.Button(FactionRow(i),GalaxyOperations.Name(site)+" #"+site.Id+"  |  T"+GalaxyFacilityBalance.Level(site)+
                        (location==null?"":"  |  "+location.Name));
                }
                DrawFactionPager(sites.Count);
            }
            else if(factionMode==FactionPageMode.Build)
            {
                canvas.Text("BUILD IN YOUR CURRENT SECTOR  /  "+runtime.LocationText,.459f,.278f,.466f,.55f,ConquestCanvas.Gold);
                int start=FactionFirst(FactionBuilds.Length);
                for(int i=0;i<FactionRows&&start+i<FactionBuilds.Length;i++)
                {
                    var def=FactionBuilds[start+i];
                    canvas.Button(FactionRow(i),def.Name+(def.Kind==InstallationKind.Mine?"  |  Ore verification unavailable":"  |  "+Credits(def.Cost)),
                        false,def.Kind!=InstallationKind.Mine);
                }
                DrawFactionPager(FactionBuilds.Length);
            }
            else
            {
                var site=s.Operations.Find(x=>x.Id==factionSite&&x.Owner==owner&&GalaxyOperations.Facility(x));
                if(site==null)
                {
                    canvas.Section("HQ REQUISITIONS",.459f,.278f,.466f,ConquestCanvas.Gold);
                    long scout=runtime.OwnScout(runtime.PreferredBody);
                    bool hasPair=runtime.ScoutPairExists(runtime.PreferredBody,owner,scout);
                    canvas.Button(FactionRow(0),hasPair?"Locate Scout #"+scout:scout!=0?"Spawn Scout":"Spawn Scout  |  "+runtime.FactionScoutPrice(owner));
                    if(scout!=0)
                    {
                        canvas.Button(ScoutSurvey,"Survey point");
                        canvas.Button(ScoutSweepArea,"Sweep area");
                        canvas.Button(FactionRow(3),"Recall scout");
                        canvas.Button(FactionRow(4),"Assign nearest Scout Pad");
                        canvas.Button(FactionRow(5),"Recheck last contact");
                    }
                    canvas.Text(runtime.ScoutCrewStatus(runtime.PreferredBody,owner,scout),.459f,.658f,.466f,.57f,ConquestCanvas.Gold);
                    canvas.Wrapped("Spawn Scout needs a Scout Bed and Scout Pad on the same base.",
                        new ConquestRect(.459f,.696f,.466f,.06f),.55f,.028f,2,Muted);
                }
                else
                {
                    var kind=(InstallationKind)site.Kind;int level=GalaxyFacilityBalance.Level(site);
                    var recipes=GalaxyProduction.Options(kind);int first=FactionFirst(recipes.Length);
                    canvas.Section(GalaxyOperations.Name(site)+" #"+site.Id+"  /  TIER "+level,.459f,.278f,.466f,ConquestCanvas.Gold);
                    if(recipes.Length==0)canvas.Text("This facility has no unit orders.",.459f,.337f,.466f,.58f,Muted);
                    for(int i=0;i<FactionRows&&first+i<recipes.Length;i++)
                    {
                        var recipe=recipes[first+i];bool voyage=kind==InstallationKind.OrbitalPort&&recipe.Voyage!=0;
                        bool enabled=recipe.Level<=level&&(voyage?runtime.CanPlanVoyage(recipe.Voyage):recipe.Kind<0&&recipe.Player);
                        long price=voyage?GalaxyExpeditions.Cost(recipe.Voyage):recipe.Cost;
                        if(runtime.DebugFreeShipOrders&&(voyage||recipe.Kind<0&&recipe.Kind!=GalaxyOperations.Troops))price=0;
                        canvas.Button(FactionRow(i),recipe.Name+"  |  "+(recipe.Level>level?"Needs Tier "+recipe.Level:enabled?
                            Credits(price):"Unavailable"),false,enabled);
                    }
                    DrawFactionPager(recipes.Length);
                    if(site.UpgradeReady>s.Turn)
                        canvas.Text("UPGRADE READY ON TURN "+site.UpgradeReady,.459f,.686f,.466f,.56f,Muted);
                    else if(CanOfferUpgrade(site))canvas.Button(FactionUpgrade,"Upgrade to Tier "+(level+1)+"  |  "+
                        Credits(GalaxyFacilityBalance.FacilityUpgradePrice(site))+" + "+
                        GalaxyFacilityBalance.FacilityUpgradeComponents(s,site)+" components");
                }
            }
            if(!string.IsNullOrEmpty(factionResult))
                canvas.Wrapped(factionResult,new ConquestRect(.459f,.779f,.466f,.056f),.54f,.026f,2,ConquestCanvas.Accent);
        }
    }
}

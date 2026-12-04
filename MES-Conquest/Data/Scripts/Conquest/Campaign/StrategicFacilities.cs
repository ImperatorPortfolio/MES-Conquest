using System;

namespace Conquest
{
    internal enum FacilityOrder { Rover, Drone, Research, Cutter }
    internal struct FacilityJob
    {
        public long Site;
        public FacilityOrder Order;
        public int Due,Branch;
    }
    internal struct Custody
    {
        public long Site,Origin;
        public int People,Due;
    }

    // Forecast-only services. No prefab spawning or live player/NPC mutations.
    // Paid jobs are tied to the exact installation that accepted them.
    internal static class StrategicFacilities
    {
        public static bool Specialized(InstallationKind kind){return kind>=InstallationKind.Barracks||kind==InstallationKind.Shipyard;}
        public static bool Online(CampaignState s,Installation site)
        {return site!=null&&site.Serviceable&&site.Integrity>=40&&!BattleSystem.UnderSiege(s,site.Id);}
        public static Installation Find(CampaignState s,CampaignColony c,InstallationKind kind)
        {foreach(var a in c.Assets)if(a.Kind==kind&&Online(s,a))return a;return null;}

        public static int MaxTier(CampaignColony c,Installation a)
        {
            if(a.Kind==InstallationKind.Headquarters)return a.Id!=c.CapitalId?2:(c.Research&4)!=0?5:4;
            return a.Kind>=InstallationKind.Barracks?1:4;
        }

        public static double Value(CampaignState s,CampaignColony c,InfrastructureCapacity cap,InstallationKind kind,int tier,int demand)
        {
            int reserved=cap.ReservedLevels[(int)kind];
            if(tier==0&&reserved>0||tier>0&&reserved>cap.Levels[(int)kind])return 0;
            int regions=c.GovernedRegions;
            bool industrial=(regions>=5&&(cap.IndustrialLevels>0||cap.RefineryLevels>0))||regions>=8&&cap.Counts[(int)InstallationKind.Mine]>0;
            bool force=cap.FormationSupport>0,armed=c.Forces.Count>0;
            bool contested=false;int ci=DiplomacySystem.Index(s,c.Id);
            for(int j=0;j<s.Colonies.Count;j++)if(s.WarIds[ci,j]!=0){contested=true;break;}
            double score;
            switch(kind)
            {
                case InstallationKind.Barracks:score=force&&armed&&demand>=2&&(contested||regions>=5)?67:0;break;
                case InstallationKind.VehicleFactory:score=industrial&&armed&&demand>=2&&c.StoredRovers<2?115:0;break;
                case InstallationKind.DroneFactory:score=industrial&&c.Scouts.Count>0?71:0;break;
                case InstallationKind.ScienceCenter:score=industrial&&c.Research!=7?84:0;break;
                case InstallationKind.IntelligenceCenter:score=regions>=4&&c.Contacts.Count>=2&&c.Scouts.Count>0?49:0;break;
                case InstallationKind.Relay:score=regions>=6&&c.Contacts.Count>=2&&(contested||c.Scouts.Count>=3)?32:0;break;
                case InstallationKind.SpecialOperations:score=industrial&&contested&&armed&&cap.Levels[(int)InstallationKind.IntelligenceCenter]>0?68:0;break;
                case InstallationKind.RepairYard:score=armed&&c.Forces.Exists(f=>f.VehicleDamage>0||f.Rovers==0)?69:0;break;
                case InstallationKind.FieldHospital:score=c.Wounded>0&&armed?75:0;break;
                case InstallationKind.DetentionWing:score=regions>=7&&contested&&force&&cap.Levels[(int)InstallationKind.Barracks]>0?59:0;break;
                case InstallationKind.FuelYard:score=industrial&&c.Freight.Count>=2?59:0;break;
                case InstallationKind.Airfield:score=regions>=8&&cap.Levels[(int)InstallationKind.FuelYard]>0&&(c.Freight.Count>=2||contested)?58:0;break;
                case InstallationKind.Agriculture:score=regions>=5&&c.Forces.Count>=2?26:0;break;
                case InstallationKind.OrbitalPort:score=industrial&&regions>=12&&(c.Research&4)!=0&&cap.Levels[(int)InstallationKind.FuelYard]>0?72:0;break;
                case InstallationKind.Shipyard:score=industrial&&cap.Levels[(int)InstallationKind.OrbitalPort]>0&&c.Orbitals<2?76:0;break;
                default:return 0;
            }
            if(tier>0){if(tier>=2&&(c.Research&4)==0)return 0;score*=.39/tier;}
            if((kind==InstallationKind.VehicleFactory||kind==InstallationKind.ScienceCenter)&&c.Doctrine.Name=="Development")score*=1.24;
            if((kind==InstallationKind.Barracks||kind==InstallationKind.SpecialOperations)&&c.Doctrine.Name=="Security")score*=1.18;
            return score;
        }

        private static bool Buy(CampaignState s,CampaignColony c,Installation site,int parts,long credits)
        {
            if(c.Components<parts||c.Credits<c.Doctrine.StrategicReserve(s,DiplomacySystem.Index(s,c.Id))+credits)return false;
            c.Components-=parts;
            TreasuryLedger.Post(s,c,CampaignTransactionKind.FacilityService,-credits,site.Id);
            return true;
        }

        public static void Note(CampaignState s,CampaignColony c,Installation site,string detail,long amount=0)
        {
            s.Record(CampaignEventKind.FacilityOperation,c,amount:amount,asset:site,subject:site.Id,location:site.Direction,detail:detail);
            s.Decisions.Add(c.Tag+" FACILITY "+site.Kind+" site="+site.Id+" "+detail);
        }

        public static void Advance(CampaignState s,CampaignColony c)
        {
            for(int i=c.FacilityJobs.Count-1;i>=0;i--)
            {
                var job=c.FacilityJobs[i];var site=c.Assets.Find(a=>a.Id==job.Site);
                if(site==null||site.Retiring){c.FacilityJobs.RemoveAt(i);continue;}
                if(!Online(s,site)){job.Due++;c.FacilityJobs[i]=job;continue;}
                if(job.Due>s.Hour)continue;
                c.FacilityJobs.RemoveAt(i);
                switch(job.Order)
                {
                    case FacilityOrder.Rover:c.StoredRovers++;break;
                    case FacilityOrder.Drone:c.StoredDrones++;break;
                    case FacilityOrder.Research:c.Research|=job.Branch;break;
                    case FacilityOrder.Cutter:c.Orbitals++;break;
                }
                Note(s,c,site,job.Order==FacilityOrder.Research?"completed research: "+ResearchName(job.Branch):"completed "+job.Order);
            }

            CustodyRound(s,c);
            foreach(var a in c.Assets)
            {
                if(!Specialized(a.Kind)||!Online(s,a))continue;
                int interval=Math.Max(3,8-a.Level);
                bool slot=(s.Hour+a.Id)%interval==0;
                switch(a.Kind)
                {
                    case InstallationKind.VehicleFactory:
                        if(c.StoredRovers<3)Queue(s,c,a,FacilityOrder.Rover,3,12000,Math.Max(2,5-a.Level));break;
                    case InstallationKind.DroneFactory:
                        if(c.StoredDrones<3)Queue(s,c,a,FacilityOrder.Drone,2,9000,Math.Max(2,5-a.Level));break;
                    case InstallationKind.ScienceCenter:
                        if(c.Research!=7&&!c.FacilityJobs.Exists(j=>j.Site==a.Id))
                        {
                            int branch=0;
                            var choice=new StrategicChoice(s,StrategicChoiceKind.Research,c.Id,a.Id,16);
                            if((c.Research&1)==0&&choice.Consider(1,c.Wounded>0?58:36))branch=1;
                            if((c.Research&2)==0&&choice.Consider(2,c.Freight.Count>=2?58:36))branch=2;
                            if((c.Research&4)==0&&choice.Consider(4,c.GovernedRegions>=10?63:36))branch=4;
                            if(Queue(s,c,a,FacilityOrder.Research,4,15000,Math.Max(9,17-2*a.Level),branch))
                                choice.Audit(s,c,a.Id,ResearchName(branch));
                        }
                        break;
                    case InstallationKind.FuelYard:
                        if(slot&&c.Fuel<6&&Buy(s,c,a,0,5500))
                        {c.Fuel=Math.Min(8,c.Fuel+2+a.Level);Note(s,c,a,"stocked fuel services",5500);}break;
                    case InstallationKind.Agriculture:
                        if(slot&&c.Rations<8){c.Rations=Math.Min(12,c.Rations+1+a.Level);Note(s,c,a,"harvested rations");}break;
                    case InstallationKind.FieldHospital:
                        if(slot&&c.Wounded>0&&c.Recovered<12&&Buy(s,c,a,0,2000))
                        {int n=Math.Min(Math.Min(c.Wounded,a.Level+((c.Research&1)!=0?2:1)),12-c.Recovered);c.Wounded-=n;c.Recovered+=n;Note(s,c,a,"returned "+n+" wounded to the reserve",2000);}break;
                    case InstallationKind.OrbitalPort:
                        if(slot&&c.Orbitals>0&&c.Fuel>0&&c.OrbitalFreight<3)
                        {c.Fuel--;c.OrbitalFreight++;Note(s,c,a,"scheduled a surface-orbit lift");}break;
                    case InstallationKind.Shipyard:
                        if(c.Orbitals<2&&Find(s,c,InstallationKind.OrbitalPort)!=null&&c.Fuel>=2&&!c.FacilityJobs.Exists(j=>j.Site==a.Id))
                            if(Queue(s,c,a,FacilityOrder.Cutter,10,65000,14))c.Fuel-=2;
                        break;
                }
            }
        }

        private static string ResearchName(int branch)
        {return branch==1?"Medical recovery":branch==2?"Freight coordination":"Advanced fabrication";}

        private static bool Queue(CampaignState s,CampaignColony c,Installation site,FacilityOrder kind,int parts,long price,int duration,int branch=0)
        {
            if(c.FacilityJobs.Exists(j=>j.Site==site.Id)||!Buy(s,c,site,parts,price))return false;
            c.FacilityJobs.Add(new FacilityJob{Site=site.Id,Order=kind,Due=s.Hour+duration,Branch=branch});
            Note(s,c,site,"ordered "+(kind==FacilityOrder.Research?ResearchName(branch):kind.ToString())+"; parts="+parts+" ETA="+duration+" rounds",price);
            return true;
        }

        public static void CapturePersonnel(CampaignState s,CampaignColony captor,CampaignColony origin,int routed)
        {
            var site=Find(s,captor,InstallationKind.DetentionWing);
            if(site==null||origin.Defeated||routed<1)return;
            int inUse=0;foreach(var captive in captor.Prisoners)if(captive.Site==site.Id)inUse+=captive.People;
            int held=Math.Min(origin.Wounded,Math.Min(routed,site.Level*6-inUse));
            if(held<=0)return;
            origin.Wounded=Math.Max(0,origin.Wounded-held);
            captor.Prisoners.Add(new Custody{Site=site.Id,Origin=origin.Id,People=held,Due=s.Hour+18});
            Note(s,captor,site,"accepted "+held+" captives from "+origin.Tag);
        }

        private static void CustodyRound(CampaignState s,CampaignColony captor)
        {
            int actor=DiplomacySystem.Index(s,captor.Id);
            for(int i=captor.Prisoners.Count-1;i>=0;i--)
            {
                var prisoner=captor.Prisoners[i];int prior=DiplomacySystem.Index(s,prisoner.Origin);
                var site=captor.Assets.Find(a=>a.Id==prisoner.Site);
                bool early=prior<0||captor.Defeated||site==null||site.Retiring||!site.Serviceable;
                bool peace=prior>=0&&s.WarIds[actor,prior]==0;
                if(!early&&!peace&&s.Hour<prisoner.Due)
                {
                    var origin=s.Colonies[prior];var team=Find(s,origin,InstallationKind.SpecialOperations);
                    if(team!=null&&s.Hour>=origin.SpecialReady&&origin.Contacts.Exists(contact=>contact.FactionId==captor.Id)&&
                        origin.Knowledge.Find(site.Id)!=null&&ForecastFrontier.Distance(team.Direction,site.Direction,s.PlanetRadius)<=90000&&Buy(s,origin,team,1,5000))
                    {
                        origin.SpecialReady=s.Hour+16;
                        origin.Recovered=Math.Min(12,origin.Recovered+prisoner.People);
                        Note(s,origin,team,"recovered "+prisoner.People+" detainees",5000);
                        captor.Prisoners.RemoveAt(i);
                    }
                    continue;
                }
                if(prior>=0&&!s.Colonies[prior].Defeated)
                    s.Colonies[prior].Recovered=Math.Min(12,s.Colonies[prior].Recovered+prisoner.People);
                if(site!=null)Note(s,captor,site,(peace?"exchanged ":"released ")+prisoner.People+" detainees");
                captor.Prisoners.RemoveAt(i);
            }
        }

        public static void Release(CampaignState s,CampaignColony captor)
        {CustodyRound(s,captor);captor.FacilityJobs.Clear();}

        public static void Validate(CampaignColony c)
        {
            if(c.StoredRovers<0||c.StoredDrones<0||c.Recovered<0||c.Recovered>12||c.Wounded<0||c.Wounded>24||
                c.Research<0||c.Research>7||c.Fuel<0||c.Fuel>8||c.Rations<0||c.Rations>12||c.Orbitals<0||c.OrbitalFreight<0||c.OrbitalFreight>3)
                throw new InvalidOperationException("Invalid facility stocks for "+c.Tag);
        }

        public static string Summary(CampaignColony c)
        {
            int captured=0;foreach(var p in c.Prisoners)captured+=p.People;
            return "rovers="+c.StoredRovers+" drones="+c.StoredDrones+" wounded="+c.Wounded+
                " recovered="+c.Recovered+" captives="+captured+" research="+c.Research+
                " fuel="+c.Fuel+" rations="+c.Rations+" orbitals="+c.Orbitals+" lifts="+c.OrbitalFreight+" jobs="+c.FacilityJobs.Count;
        }
    }
}

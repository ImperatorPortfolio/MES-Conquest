using System;
using VRageMath;

namespace Conquest
{
    internal enum CargoKind { Ore, Ingot, Component }

    internal struct MaterialStock
    {
        public int Ore,Ingots,Components;
        public bool Empty {get{return Ore==0&&Ingots==0&&Components==0;}}
        public int Get(CargoKind kind){return kind==CargoKind.Ore?Ore:kind==CargoKind.Ingot?Ingots:Components;}
        public void Add(CargoKind kind,int amount)
        {
            if(kind==CargoKind.Ore)Ore+=amount;
            else if(kind==CargoKind.Ingot)Ingots+=amount;
            else Components+=amount;
        }
    }

    internal struct ProspectingOrder
    {
        public long Id;
        public int Arrival;
        public Vector3D Direction;
    }

    // One identity and one custodian while in transit. A physical presentation
    // can bind to these IDs without inventing a second cargo or ownership record.
    internal struct MaterialFreight
    {
        public long Id,Source,Destination,Buyer,Escort;
        public int Units,Departure,Arrival;
        public CargoKind Cargo;
        public Vector3D From,To;
        public Vector3D Position(int hour)
        {
            double progress=Math.Max(0,Math.Min(1.0,(double)(hour-Departure)/(Arrival-Departure)));
            return Vector3D.Normalize(From*(1-progress)+To*progress);
        }
    }

    // Quantities are strategic units, not readings of live voxel contents.
    // Deposits are keyed to geography; changing owners does not reset them.
    internal static class ResourceEconomy
    {
        public const int Storage=32, ComponentReserve=16;
        public const long SurveyCost=24000, SurveyUpkeep=1500;
        private const int Columns=128,Rows=64;

        public static string CargoName(CargoKind kind)
        {return kind==CargoKind.Ore?"ore":kind==CargoKind.Ingot?"ingots":"components";}
        private static long Price(CargoKind kind)
        {return kind==CargoKind.Ore?6500L:kind==CargoKind.Ingot?27000L:48000L;}

        public static int Cell(Vector3D direction)
        {
            var uv=PlanetMapProjection.Coordinates(direction);
            int x=(int)Math.Floor(uv.X*Columns);
            x=(x%Columns+Columns)%Columns;
            int y=Math.Max(0,Math.Min(Rows-1,(int)Math.Floor(uv.Y*Rows)));
            return y*Columns+x;
        }
        public static int Reserve(CampaignState s,int cell)
        {
            uint roll=unchecked((uint)(s.Seed^(s.Seed>>32))+(uint)cell*2654435761u);
            roll^=roll>>13; roll=unchecked(roll*2246822519u); roll^=roll>>16;
            int used;
            s.ExtractedOre.TryGetValue(cell,out used);
            return 190+(int)(roll%211u)-used;
        }
        public static bool NeedsMaterial(CampaignColony c)
        {
            int ore=c.Ore,ingots=c.Ingots,parts=c.Components;
            foreach(var pair in c.SiteStock){ore+=pair.Value.Ore;ingots+=pair.Value.Ingots;parts+=pair.Value.Components;}
            return ore<8&&ingots<5&&parts<ComponentReserve+8;
        }
        public static int UpgradeUnits(int next){return next*2;}
        public static int RepairUnits(int tier){return 1+tier/2;}

        public static void OrderSurvey(CampaignState s,CampaignColony c,Vector3D point)
        {
            long id=s.NextAssetId++;
            c.Prospect=new ProspectingOrder{Id=id,Arrival=s.Hour+2,Direction=point};
            TreasuryLedger.Post(s,c,CampaignTransactionKind.Prospecting,-SurveyCost,id);
            s.Record(CampaignEventKind.ProspectorHired,c,amount:SurveyCost,subject:id,location:point);
        }

        private static MaterialStock Read(CampaignColony c,long site)
        {
            if(site==c.CapitalId)return new MaterialStock{Ore=c.Ore,Ingots=c.Ingots,Components=c.Components};
            MaterialStock stock;c.SiteStock.TryGetValue(site,out stock);return stock;
        }
        private static void Write(CampaignColony c,long site,MaterialStock stock)
        {
            if(site==c.CapitalId){c.Ore=stock.Ore;c.Ingots=stock.Ingots;c.Components=stock.Components;}
            else if(stock.Empty)c.SiteStock.Remove(site);
            else c.SiteStock[site]=stock;
        }
        private static bool Open(CampaignState s,Installation site)
        {return site!=null&&site.Serviceable&&!BattleSystem.UnderSiege(s,site.Id);}
        private static bool EnemyNear(CampaignState s,CampaignColony c,Vector3D point,double range)
        {
            int actor=DiplomacySystem.Index(s,c.Id);
            for(int j=0;j<s.Colonies.Count;j++)
            {
                if(s.Colonies[j].Defeated||s.WarIds[actor,j]==0)continue;
                foreach(var f in s.Colonies[j].Forces)
                    if(f.Strength>0&&f.Order!=FormationOrder.Destroyed&&f.Order!=FormationOrder.Training&&
                        ForecastFrontier.Distance(f.Position(s.Hour,s.PlanetRadius),point,s.PlanetRadius)<=range)
                        return true;
            }
            return false;
        }
        private static long NearbyEscort(CampaignState s,CampaignColony c,Vector3D point,long required=0)
        {
            foreach(var f in c.Forces)
                if((required==0||f.Id==required)&&f.Strength>=16&&(f.Order==FormationOrder.Guard||f.Order==FormationOrder.Patrol)&&
                    ForecastFrontier.Distance(f.Position(s.Hour,s.PlanetRadius),point,s.PlanetRadius)<=5000)
                    return f.Id;
            return 0;
        }

        private static void ReceiveFreight(CampaignState s,CampaignColony c,DiplomacySystem diplomacy,int actor)
        {
            for(int i=c.Freight.Count-1;i>=0;i--)
            {
                var trip=c.Freight[i];
                var point=trip.Position(s.Hour);
                bool covered=trip.Escort!=0&&NearbyEscort(s,c,point,trip.Escort)!=0;
                bool lost=EnemyNear(s,c,point,covered?650:2400);
                if(!lost&&s.Hour<trip.Arrival)continue;

                int buyerIndex=trip.Buyer==0?actor:DiplomacySystem.Index(s,trip.Buyer);
                CampaignColony receiver=buyerIndex<0?null:s.Colonies[buyerIndex];
                Installation destination=receiver==null?null:receiver.Assets.Find(a=>a.Id==trip.Destination);
                lost|=receiver==null||receiver.Defeated||!Open(s,destination);
                if(!lost&&trip.Buyer!=0&&s.Relations[actor,buyerIndex]<=0)lost=true;
                if(!lost)
                {
                    var stock=Read(receiver,trip.Destination);
                    bool room=stock.Get(trip.Cargo)+trip.Units<=Storage;
                    long payment=trip.Buyer==0?0:trip.Units*Price(trip.Cargo);
                    bool funded=payment==0||receiver.Credits>=receiver.Doctrine.Reserve+payment;
                    if(!room||!funded)
                    {
                        // Bounded queue at a full dock or insolvent market.
                        // A stalled shipment never creates a credit or a unit of inventory.
                        if(s.Hour-trip.Arrival<6)continue;
                        lost=true;
                    }
                    else
                    {
                        stock.Add(trip.Cargo,trip.Units);Write(receiver,trip.Destination,stock);
                        if(payment>0)
                        {
                            TreasuryLedger.Post(s,receiver,CampaignTransactionKind.TradePurchase,-payment,trip.Id);
                            TreasuryLedger.Post(s,c,CampaignTransactionKind.TradeSale,payment,trip.Id);
                        }
                    }
                }
                c.Freight.RemoveAt(i);
                s.Record(lost?CampaignEventKind.FreightLost:trip.Buyer==0?CampaignEventKind.FreightDelivered:CampaignEventKind.TradeDelivered,
                    c,trip.Buyer==0?null:receiver,count:trip.Units,
                    amount:!lost&&trip.Buyer!=0?trip.Units*Price(trip.Cargo):0,subject:trip.Id,location:point,detail:CargoName(trip.Cargo));
            }
        }

        private static bool Dispatch(CampaignState s,CampaignColony owner,int actor,DiplomacySystem diplomacy,
            Installation origin,Installation destination,CampaignColony receiver,CargoKind kind,ref MaterialStock stock,int maximum)
        {
            if(destination==null||maximum<=0||origin.Id==destination.Id)return false;
            double distance=ForecastFrontier.Distance(origin.Direction,destination.Direction,s.PlanetRadius);
            bool orbital=distance>60000&&owner.OrbitalFreight>0&&StrategicFacilities.Find(s,owner,InstallationKind.OrbitalPort)!=null;
            bool air=(distance>60000||distance>24000&&owner.Fuel>=4)&&!orbital&&owner.Fuel>0&&StrategicFacilities.Find(s,owner,InstallationKind.Airfield)!=null;
            if(distance>(orbital?120000:air?84000:60000)||!diplomacy.RouteAllowed(s,actor,-1,origin.Direction,destination.Direction))return false;
            int headroom=Storage-Read(receiver,destination.Id).Get(kind);
            foreach(var other in s.Colonies)
                foreach(var pending in other.Freight)
                    if(pending.Destination==destination.Id&&pending.Cargo==kind)headroom-=pending.Units;
            int units=Math.Min(maximum,Math.Min(Math.Min(6,stock.Get(kind)),headroom));
            if(units<=0)return false;

            long escort=NearbyEscort(s,owner,origin.Direction);
            long cost=(escort!=0?2400:1800)+(orbital?5000:air?2600:0)-((owner.Research&2)!=0?300:0);
            if(owner.Credits<owner.Doctrine.Reserve+cost)return false;
            var freight=new MaterialFreight{Id=s.NextAssetId++,Source=origin.Id,Destination=destination.Id,
                Buyer=receiver.Id==owner.Id?0:receiver.Id,Escort=escort,Cargo=kind,Units=units,Departure=s.Hour,
                Arrival=s.Hour+(orbital?2:air?Math.Max(1,DiplomacySystem.TravelHours(origin.Direction,destination.Direction,s.PlanetRadius)-1):DiplomacySystem.TravelHours(origin.Direction,destination.Direction,s.PlanetRadius)),
                From=origin.Direction,To=destination.Direction};
            TreasuryLedger.Post(s,owner,CampaignTransactionKind.Freight,-cost,freight.Id);
            if(orbital)owner.OrbitalFreight--;else if(air)owner.Fuel--;
            owner.Freight.Add(freight);stock.Add(kind,-units);
            s.Record(CampaignEventKind.FreightDeparted,owner,freight.Buyer==0?null:receiver,count:units,amount:cost,subject:freight.Id,
                location:origin.Direction,detail:CargoName(kind)+(orbital?" (orbital lift)":air?" (air freight)":""));
            return true;
        }

        private static Installation Receiver(CampaignState s,CampaignColony c,Installation source,CargoKind kind)
        {
            Installation best=null;double score=double.MaxValue;
            foreach(var a in c.Assets)
            {
                if(a.Id==source.Id||!Open(s,a)||Read(c,a.Id).Get(kind)>=Storage-3)continue;
                bool processor=kind==CargoKind.Ore&&a.Kind==InstallationKind.Refinery||
                    kind==CargoKind.Ingot&&a.Kind==InstallationKind.IndustrialComplex;
                if(!processor&&a.Id!=c.CapitalId)continue;
                double rank=ForecastFrontier.Distance(source.Direction,a.Direction,s.PlanetRadius)+(processor?0:60000);
                if(rank<score){best=a;score=rank;}
            }
            return best;
        }

        private static bool TryExport(CampaignState s,CampaignColony c,int actor,DiplomacySystem diplomacy,
            Installation market,CargoKind kind,ref MaterialStock stock)
        {
            int surplus=stock.Get(kind)-(kind==CargoKind.Component?ComponentReserve:8);
            if(surplus<2)return false;
            for(int j=0;j<s.Colonies.Count;j++)
            {
                var buyer=s.Colonies[j];
                if(j==actor||buyer.Defeated||s.Relations[actor,j]<=0||buyer.Credits<buyer.Doctrine.Reserve+Price(kind)*6)continue;
                Installation target=buyer.Assets.Find(a=>a.Id==buyer.CapitalId);
                if(!Open(s,target)||Read(buyer,target.Id).Get(kind)>=6)continue;
                if(Dispatch(s,c,actor,diplomacy,market,target,buyer,kind,ref stock,surplus))return true;
            }
            return false;
        }

        public static void Advance(CampaignState s,CampaignColony c,DiplomacySystem diplomacy)
        {
            var mission=c.Prospect;
            if(mission.Id!=0&&s.Hour>=mission.Arrival)
            {
                bool lost=EnemyNear(s,c,mission.Direction,2400);
                int cell=Cell(mission.Direction);
                if(!lost)c.SurveyedDeposits[cell]=mission.Direction;
                s.Record(lost?CampaignEventKind.ProspectorLost:CampaignEventKind.DepositSurveyed,c,
                    count:lost?0:Reserve(s,cell),subject:mission.Id,location:mission.Direction);
                c.Prospect=new ProspectingOrder();
            }

            int actor=DiplomacySystem.Index(s,c.Id);
            ReceiveFreight(s,c,diplomacy,actor);
            int transport=4;
            foreach(var depot in c.Assets)
                if(depot.Kind==InstallationKind.LogisticsDepot&&Open(s,depot))transport+=depot.Level;
            long sales=0;
            foreach(var a in c.Assets)
            {
                if(!Open(s,a))continue;
                var stock=Read(c,a.Id);
                int work=Math.Max(1,a.Level*a.Integrity/100);
                if(a.Kind==InstallationKind.Mine)
                {
                    int cell=Cell(a.Direction),used;
                    int mined=Math.Min(12-stock.Ore,Math.Min(Reserve(s,cell),2*work));
                    if(mined>0)
                    {
                        s.ExtractedOre.TryGetValue(cell,out used);s.ExtractedOre[cell]=used+mined;
                        stock.Ore+=mined;
                        if(Reserve(s,cell)==0)s.Record(CampaignEventKind.DepositDepleted,c,asset:a,location:a.Direction);
                    }
                    if((stock.Ore>=4||stock.Ore>0&&Reserve(s,cell)==0)&&c.Freight.Count<transport)
                        Dispatch(s,c,actor,diplomacy,a,Receiver(s,c,a,CargoKind.Ore),c,CargoKind.Ore,ref stock,6);
                }
                else if(a.Kind==InstallationKind.Refinery&&a.Integrity>=50)
                {
                    int refined=Math.Min(work,Math.Min(stock.Ore/2,Storage-stock.Ingots));
                    stock.Ore-=refined*2;stock.Ingots+=refined;
                    if(stock.Ingots>=1&&c.Freight.Count<transport)
                        Dispatch(s,c,actor,diplomacy,a,Receiver(s,c,a,CargoKind.Ingot),c,CargoKind.Ingot,ref stock,6);
                }
                else if(a.Kind==InstallationKind.IndustrialComplex&&a.Integrity>=50)
                {
                    int assembled=Math.Min(work,Math.Min(stock.Ingots,Storage-stock.Components));
                    stock.Ingots-=assembled;stock.Components+=assembled;
                    if(stock.Components>=1&&c.Freight.Count<transport)
                        Dispatch(s,c,actor,diplomacy,a,Receiver(s,c,a,CargoKind.Component),c,CargoKind.Component,ref stock,6);
                }
                else if(a.Id==c.CapitalId||a.Kind==InstallationKind.TradingStation)
                {
                    // Material already delivered to this market can be sold once.
                    if(c.Freight.Count<transport)
                    {
                        bool moved=false;
                        if(a.Id==c.CapitalId)
                            foreach(var kind in Inputs)
                            {
                                Installation target=Receiver(s,c,a,kind);
                                if(target!=null&&Dispatch(s,c,actor,diplomacy,a,target,c,kind,ref stock,6)){moved=true;break;}
                            }
                        if(!moved)
                            foreach(var kind in SalePriority)
                            {
                                if(TryExport(s,c,actor,diplomacy,a,kind,ref stock))break;
                                if(a.Id!=c.CapitalId)continue;
                                int surplus=stock.Get(kind)-(kind==CargoKind.Component?ComponentReserve:8);
                                if(surplus<3)continue;
                                var marketSite=c.Assets.Find(site=>site.Kind==InstallationKind.TradingStation&&Open(s,site));
                                if(Dispatch(s,c,actor,diplomacy,a,marketSite,c,kind,ref stock,surplus))break;
                            }
                    }
                    int market=a.Kind==InstallationKind.TradingStation?work:1;
                    foreach(var kind in SalePriority)
                    {
                        int keep=a.Id==c.CapitalId&&kind==CargoKind.Component?ComponentReserve:0;
                        int sold=Math.Min(kind==CargoKind.Ore?2*market:market,Math.Max(0,stock.Get(kind)-keep));
                        stock.Add(kind,-sold);sales+=sold*Price(kind);market-=kind==CargoKind.Ore?(sold+1)/2:sold;
                    }
                }
                Write(c,a.Id,stock);
            }
            c.GoodsIncome=sales;
            c.SmoothedGoodsIncome=(c.SmoothedGoodsIncome*7+sales)/8;
        }

        private static readonly CargoKind[] Inputs={CargoKind.Ore,CargoKind.Ingot};
        private static readonly CargoKind[] SalePriority={CargoKind.Component,CargoKind.Ingot,CargoKind.Ore};

        public static void Validate(CampaignState s)
        {
            foreach(var c in s.Colonies)
            {
                foreach(var trip in c.Freight)
                    if(trip.Id<=0||trip.Id>=s.NextAssetId||trip.Source==trip.Destination||trip.Departure>=trip.Arrival||trip.Units<1||trip.Units>6)
                        throw new InvalidOperationException("Invalid freight for "+c.Tag);
                foreach(var pair in c.SiteStock)
                {
                    var stock=pair.Value;
                    if(stock.Empty||stock.Ore<0||stock.Ore>Storage||stock.Ingots<0||stock.Ingots>Storage||
                        stock.Components<0||stock.Components>Storage||!c.Assets.Exists(a=>a.Id==pair.Key))
                        throw new InvalidOperationException("Invalid site stockpile for "+c.Tag);
                }
                if(c.Ore<0||c.Ore>Storage||c.Ingots<0||c.Ingots>Storage||c.Components<0||c.Components>Storage||
                    c.GoodsIncome<0||c.EmergencyCommandKits<0||c.EmergencyCommandKits>1||c.Prospect.Id>=s.NextAssetId)
                    throw new InvalidOperationException("Invalid material or prospecting state for "+c.Tag);
            }
            foreach(var entry in s.ExtractedOre)
                if(entry.Value<=0||Reserve(s,entry.Key)<0)
                    throw new InvalidOperationException("Ore extracted beyond deposit yield: "+entry.Key);
        }
    }
}

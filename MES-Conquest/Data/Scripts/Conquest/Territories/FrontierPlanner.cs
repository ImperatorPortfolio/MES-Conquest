using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    // Provisional peaceful frontier policy, isolated from transaction orchestration.
    // Stage 04 replaces fixed counts with capacity and individual installation records.
    internal sealed class FrontierPlanner
    {
        private readonly double radius;
        private readonly InstallationGeography geography;
        public FrontierPlanner(double planetRadius,InstallationGeography geography){radius=planetRadius;this.geography=geography;}
        private double Distance(Vector3D a,Vector3D b)
        {return ForecastFrontier.Distance(a,b,radius);}
        private bool Available(CampaignState state,int index,ForecastFrontier target,string candidate,InfrastructureCapacity capacity,long reserve)
        {
            string tag=state.Colonies[index].Tag;
            if(target==null)
            {state.Decisions.Add(tag+" CANDIDATE "+candidate+" reject: invalid geometry/link");return false;}
            if(!target.Encloses(state.Colonies[index].Holding,radius))
            {state.Decisions.Add(tag+" CANDIDATE "+candidate+" reject: does not preserve/increase holding");return false;}
            var colony=state.Colonies[index];
            int newForts=0,supply=0;
            var definition=AssetCatalogue.Get(InstallationKind.FrontierFort);
            for(int i=0;i<target.Points.Length;i++)
            {
                var point=target.Points[i];
                for(int j=0;j<i;j++)if(Distance(point,target.Points[j])<CampaignRules.FortSpacing-.01)
                {state.Decisions.Add(tag+" CANDIDATE "+candidate+" reject: frontier fort separation");return false;}
                bool existing=false;
                foreach(var old in colony.Holding.Points)if((old-point).LengthSquared()<1e-14){existing=true;break;}
                if(!existing)
                {
                    foreach(var a in colony.Assets)if(a.Kind==InstallationKind.FrontierFort&&!a.Retiring&&(a.Direction-point).LengthSquared()<1e-14){existing=true;break;}
                    if(!existing&&!geography.Clear(InstallationKind.FrontierFort,point)){state.Decisions.Add(tag+" CANDIDATE "+candidate+" reject: installation separation");return false;}
                    if(!existing){newForts++;supply+=InfrastructureCapacity.SupplyDemand(colony,point,definition,1);}
                }
            }
            if(newForts==0||capacity.WorkUsed+newForts>capacity.Work||capacity.AdminUsed+newForts>capacity.Admin||capacity.SupplyUsed+supply>capacity.Supply||capacity.ReservedUpkeep+newForts*definition.Upkeep>capacity.Income||colony.Credits<newForts*definition.Cost+reserve)
            {state.Decisions.Add(tag+" CANDIDATE "+candidate+" reject: frontier resource/capacity reservation");return false;}
            for(int j=0;j<state.Colonies.Count;j++)
            {
                if(j==index)continue;
                var other=state.Colonies[j];
                if(!target.Disjoint(other.PendingHolding??other.Holding,radius,CampaignRules.Clearance))
                {state.Decisions.Add(tag+" CANDIDATE "+candidate+" reject: unavailable claim clearance");return false;}
            }
            state.Decisions.Add(tag+" CANDIDATE "+candidate+" valid areaKm2="+CampaignRules.Number(target.Area));
            return true;
        }
        // Directional preference uses only observed contact positions and known relation metadata.
        // Global claim validation remains separate and cannot disclose hidden positions.
        private double Score(CampaignState state,int index,ForecastFrontier target)
        {
            var c=state.Colonies[index];double gain=target.Area-c.Holding.Area,adjustment=0;
            foreach(var contact in c.Contacts)
            {
                int relation=0;
                for(int j=0;j<state.Colonies.Count;j++)
                    if(state.Colonies[j].Id==contact.FactionId){relation=state.Relations[index,j];break;}
                double prior=Distance(c.Centre,contact.Position)-c.Holding.Radius;
                if(!c.Holding.IsCap)
                {
                    prior=Distance(c.Centre,contact.Position);
                    foreach(var point in c.Holding.Points)prior=Math.Min(prior,Distance(point,contact.Position));
                }
                double nearest=Distance(c.Centre,contact.Position);
                foreach(var point in target.Points)nearest=Math.Min(nearest,Distance(point,contact.Position));
                double advance=Math.Max(0,prior-nearest)/1000;
                double weight=relation<0?(c.Doctrine.Name=="Raider"||c.Doctrine.Name=="Security"?2:c.Doctrine.Name=="Commerce"?-2:-.5)
                    :relation>0&&c.Doctrine.Name=="Commerce"?1:0;
                adjustment+=advance*weight;
            }
            double score=gain+Math.Max(-gain*.5,Math.Min(gain,adjustment));
            state.Decisions.Add(c.Tag+" FRONTIER SCORE areaGain="+CampaignRules.Number(gain)+" observedContactAdjustment="+CampaignRules.Number(adjustment)+" score="+CampaignRules.Number(score));
            return score;
        }
        public ForecastFrontier ChooseExpansion(CampaignState state,int index,InfrastructureCapacity capacity,long reserve,out int build,out int retire)
        {
            var c=state.Colonies[index];var old=c.Holding;
            build=retire=0;
            ForecastFrontier best=null;double bestScore=double.NegativeInfinity;
            if(old.IsCap)
            {
                // Initial four-point loop must enclose the 5 km HQ cap.
                // Try different orientations and sizes, not a single preset chain.
                for(int rotation=0;rotation<4;rotation++)
                for(int size=0;size<2;size++)
                {
                    var points=new Vector3D[4];
                    double extent=7500+size*1000;
                    for(int i=0;i<4;i++)
                    {
                        double t=c.Doctrine.Bearing+(i+rotation/4.0)*Math.PI/2;
                        points[i]=ForecastFrontier.AtDistance(old.Centre,c.U*Math.Cos(t)+c.V*Math.Sin(t),extent,radius);
                    }
                    var target=ForecastFrontier.Create(old.Centre,points,radius,CampaignRules.MaxLink);
                    if(Available(state,index,target,"initial rotation="+rotation+" extent="+extent,capacity,reserve))
                    {double score=Score(state,index,target);if(score>bestScore){bestScore=score;best=target;}}
                }
                if(best!=null)build=4;
                return best;
            }
            int count=old.Points.Length;
            // Explicit ordered edits: replace one vertex or insert one along an
            // existing edge. No hull over unrelated bases or automatic annexation.
            for(int i=0;i<count;i++)
            for(int scale=0;scale<3;scale++)
            {
                double step=CampaignRules.FortSpacing+CampaignRules.FrontierStep*.5*c.Doctrine.ExpansionStep/(1<<scale);
                var moved=(Vector3D[])old.Points.Clone();
                moved[i]=ForecastFrontier.AtDistance(old.Centre,moved[i],Distance(old.Centre,moved[i])+step,radius);
                var target=ForecastFrontier.Create(old.Centre,moved,radius,CampaignRules.MaxLink);
                if(Available(state,index,target,"relocate vertex="+i+" step="+step,capacity,reserve))
                {double score=Score(state,index,target);if(score>bestScore){bestScore=score;best=target;build=1;retire=1;}}
                // Split a frontier link with a new point slightly beyond its midpoint.
                var inserted=new Vector3D[count+1];
                for(int j=0;j<=i;j++)inserted[j]=old.Points[j];
                Vector3D mid=Vector3D.Normalize(old.Points[i]+old.Points[(i+1)%count]);
                inserted[i+1]=ForecastFrontier.AtDistance(old.Centre,mid,Distance(old.Centre,mid)+step,radius);
                for(int j=i+1;j<count;j++)inserted[j+1]=old.Points[j];
                target=ForecastFrontier.Create(old.Centre,inserted,radius,CampaignRules.MaxLink);
                if(Available(state,index,target,"insert edge="+i+" step="+step,capacity,reserve))
                {double score=Score(state,index,target);if(score>bestScore){bestScore=score;best=target;build=1;retire=0;}}
            }
            // ConstructionSystem reserves overlapping replacement demand before handover.
            return best;
        }
        private static string Coordinates(Vector3D d){return CampaignRules.Number(d.X)+","+CampaignRules.Number(d.Y)+","+CampaignRules.Number(d.Z);}
        public static string Vertices(ForecastFrontier f)
        {
            var text=new System.Text.StringBuilder();
            foreach(var p in f.Points){if(text.Length>0)text.Append(";");text.Append(Coordinates(p));}
            return text.ToString();
        }
    }
}

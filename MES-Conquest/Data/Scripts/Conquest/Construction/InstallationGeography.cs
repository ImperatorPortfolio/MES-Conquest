using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    // One planet-wide placement index. Existing installations, paid projects and
    // abandoned sites occupy physical space; ownership changes never move them.
    internal sealed class InstallationGeography
    {
        private readonly double radius;
        private readonly SphericalIndex<Installation> sites;
        private readonly List<Installation> nearby=new List<Installation>();
        public InstallationGeography(double radius)
        {this.radius=radius;sites=new SphericalIndex<Installation>(radius,CampaignRules.HeadquartersSpacing);}
        public void Rebuild(CampaignState state)
        {sites.Clear();foreach(var c in state.Colonies)foreach(var a in c.Assets)sites.Add(a.Direction,a);}
        public void Add(Installation site){sites.Add(site.Direction,site);}
        public static double Separation(InstallationKind a,InstallationKind b)
        {
            if(a!=b)return CampaignRules.SiteSpacing;
            switch(a)
            {
                case InstallationKind.Headquarters:return CampaignRules.HeadquartersSpacing;
                case InstallationKind.MilitaryBase:return CampaignRules.MilitaryBaseSpacing;
                case InstallationKind.Mine:return CampaignRules.MineSpacing;
                case InstallationKind.FrontierFort:return CampaignRules.FortSpacing;
                default:return CampaignRules.SiteSpacing;
            }
        }
        public bool Clear(InstallationKind kind,Vector3D point,long ignoreId=0)
        {
            sites.Query(point,nearby);
            foreach(var a in nearby)
            {
                // New-site validation ignores only the site itself.
                if(a.Id==ignoreId)continue;
                double minimum=Separation(kind,a.Kind);
                if(Vector3D.Dot(point,a.Direction)>Math.Cos(Math.Min(Math.PI,minimum/radius))+1e-12)return false;
            }
            return true;
        }
    }
}

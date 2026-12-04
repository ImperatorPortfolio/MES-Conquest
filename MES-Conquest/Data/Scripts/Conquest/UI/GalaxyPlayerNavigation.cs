using System;
using System.Collections.Generic;
using System.Globalization;
using VRageMath;

namespace Conquest
{
    internal static class GalaxyPlayerNavigation
    {
        internal static bool AtSurface(double radius,double altitude)
        {return Math.Abs(altitude)<=Math.Max(10000,radius*.45);}

        internal static string SectorLabel(GalaxyCampaignSave s,GalaxyWorld world,Vector3D point)
        {
            if(world==null)return "Deep space";
            var radial=point-world.Centre;
            if(!AtSurface(world.Radius,radial.Length()-world.Radius))return world.Name+" orbit";
            int cell=TerritorialControl.Region(Vector3D.Normalize(radial));int slot=world.Control[cell];
            return world.Name+" / sector "+(cell+1).ToString("000",CultureInfo.InvariantCulture)+
                " / "+(slot<0?"Unclaimed":s.Factions[slot].Name+" ("+s.Factions[slot].Tag+")");
        }

        internal static string FirstCoreBlocker(GalaxyCampaignSave s,GalaxyWorld world,int cell,Vector3D point)
        {
            int owner=world.Control[cell];
            if(owner>=0||GalaxyFronts.Site(s,world.Id,cell)!=null)
                return "Sector "+(cell+1).ToString("000",CultureInfo.InvariantCulture)+" is held by "+
                    (owner>=0?s.Factions[owner].Name+" ("+s.Factions[owner].Tag+")":"another HQ")+".";
            if(GalaxyMarketCatalog.Overlaps(s,point,1200))return "Too close to a native trade station.";
            if(!GalaxyCampaignRules.Separated(s,world,point,true))
                return "Too close to an HQ ("+(GalaxyCampaignRules.StarterCoreGap(world)/1000).ToString("0.#",CultureInfo.InvariantCulture)+
                    " km minimum).";
            return null;
        }

        internal static string ForeignSector(GalaxyCampaignSave s,GalaxyWorld world,Vector3D point,long faction)
        {
            if(world==null)return null;
            var radial=point-world.Centre;
            if(!AtSurface(world.Radius,radial.Length()-world.Radius))return null;
            int cell=TerritorialControl.Region(Vector3D.Normalize(radial));int slot=world.Control[cell];
            if(slot<0||s.Factions[slot].NativeId==faction)return null;
            var claimant=s.Factions[slot];
            return "Conquest AI Core rejected: "+world.Name+" sector "+(cell+1).ToString("000",CultureInfo.InvariantCulture)+
                " belongs to "+claimant.Name+" ("+claimant.Tag+").";
        }
    }
}

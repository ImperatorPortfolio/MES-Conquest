using System;
using VRage.Game;
using VRage.Game.ModAPI;
using VRageMath;

namespace Conquest
{
    internal static class GalaxyScoutLivery
    {
        // Only the two authored replaceable paint swatches. Dark panels,
        // camera trim, skins, and light settings are not faction colors.
        private static readonly Vector3 Hull=new Vector3(0,.15f,.25f);
        private static readonly Vector3 Highlight=new Vector3(0,-.8f,.55f);
        private static readonly Color[] Fallback={
            new Color(124,175,214),new Color(208,90,82),new Color(94,159,99),new Color(213,157,63),
            new Color(146,105,181),new Color(66,156,151),new Color(191,104,57),new Color(185,100,146),
            new Color(145,164,76),new Color(119,130,193),new Color(177,159,127),new Color(89,144,133)
        };

        internal static void Apply(MyObjectBuilder_CubeGrid scout,IMyFaction clan)
        {
            // Faction background and icon colors already use SE paint masks.
            Vector3 primary=clan.CustomColor,secondary=clan.IconColor;
            if(primary==Vector3.Zero&&secondary==Vector3.Zero)
            {
                // Older / generated factions may have no native emblem colors.
                // Keep their fallback stable across saves and faction roster order.
                uint hash=2166136261;
                foreach(char c in clan.Tag??string.Empty)hash=unchecked((hash^char.ToUpperInvariant(c))*16777619);
                var preferred=string.Equals(clan.Tag,"FSTC",StringComparison.OrdinalIgnoreCase)?
                    new Color(72,134,204):Fallback[(int)(hash%(uint)Fallback.Length)];
                primary=preferred.ColorToHSVDX11();
                secondary=Highlight;
            }
            foreach(var block in scout.CubeBlocks)
            {
                Vector3 paint=block.ColorMaskHSV;
                if(paint==Hull)block.ColorMaskHSV=primary;
                else if(paint==Highlight)block.ColorMaskHSV=secondary;
            }
        }
    }
}

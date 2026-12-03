using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Utils;
using VRageMath;

namespace Conquest
{
    internal sealed class PlanetMapWindow : MyModScreen
    {
        private const int Width = 128, Height = 64;
        private const float X = .06f, Y = .16f, W = .88f, H = .58f;
        private readonly CampaignData data;
        private readonly SphericalTerritories geometry;
        private readonly FactionRegistry factions;
        private readonly PlanetGeography geography;
        private readonly CampaignVictory victory;
        private readonly Func<Vector3D> playerDirection;
        private readonly List<Run> runs = new List<Run>();
        private readonly List<Run> borders = new List<Run>();
        private readonly MyStringId square = MyStringId.GetOrCompute("Square");
        private static readonly MyGuiDrawAlignEnum Align = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP;
        private float alpha;
        private struct Run { public int X, Y, Length, Territory; }
        public bool HasDrawn { get; private set; }

        public PlanetMapWindow(CampaignData data, SphericalTerritories geometry, FactionRegistry factions,
            PlanetGeography geography, CampaignVictory victory, Func<Vector3D> playerDirection) : base("Conquest.EarthMap")
        {
            this.data = data; this.geometry = geometry; this.factions = factions; this.playerDirection = playerDirection;
            this.geography = geography; this.victory = victory;
            EnabledBackgroundFade = true; CloseOnEscape = true; DrawMouseCursor = true;
            PausesGameInSinglePlayer = true;
            var cells = new int[Width, Height];
            for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                cells[x, y] = geometry.Classify(PlanetMapProjection.Direction((x + .5) / Width, (y + .5) / Height));
            }
            for (int y = 0; y < Height; y++)
            {
                int x = 0;
                while (x < Width)
                {
                    int end = x + 1, t = cells[x, y];
                    while (end < Width && cells[end, y] == t) end++;
                    runs.Add(new Run { X = x, Y = y, Length = end - x, Territory = t });
                    x = end;
                }
                for (x = 0; x < Width; x++)
                    if (cells[x, y] != cells[(x + Width - 1) % Width, y] ||
                        (y > 0 && cells[x, y] != cells[x, y - 1]))
                        borders.Add(new Run { X = x, Y = y, Length = 1 });
            }
        }

        protected override void OnOpened()
        {
            HasDrawn = false;
            MyLog.Default.WriteLineAndConsole("[MES-Conquest] MAP OPENED");
        }

        private void Rect(float x, float y, float w, float h, Color c)
        {
            MyScreenSpaceSprite.Draw(square, new Vector2(x, y), new Vector2(w, h), c * alpha, Align, 0, MyScreenSpaceLayer.BelowHud);
        }

        private void Text(string s, float x, float y, float width, float scale, Color c)
        {
            MyScreenSpaceText.Draw("White", s, new Vector2(x, y), scale, c * alpha, Align, width, MyScreenSpaceLayer.BelowHud);
        }

        private Vector2 Project(Vector3D d)
        {
            Vector2 uv = PlanetMapProjection.Coordinates(d);
            return new Vector2(X + W * uv.X, Y + H * uv.Y);
        }

        protected override void OnDraw(float transitionAlpha)
        {
            alpha = transitionAlpha;
            if (!HasDrawn)
            {
                HasDrawn = true;
                MyLog.Default.WriteLineAndConsole("[MES-Conquest] MAP FIRST DRAW");
            }
            Rect(.035f, .045f, .93f, .91f, new Color(12, 21, 30));
            Text(data.VictoryAchieved ? "CONQUEST / EARTHLIKE — CAMPAIGN COMPLETE" : "CONQUEST / EARTHLIKE",
                .06f, .065f, .88f, 1.05f, data.VictoryAchieved ? new Color(224,190,115) : Color.White);
            Text(geography.Status + " | Objectives " + victory.Secured + "/" + victory.Objectives +
                " | Hostile " + victory.Hostile, .06f, .115f, .88f, .65f, new Color(174, 192, 204));
            if (geography.Ready)
                MyScreenSpaceSprite.Draw(geography.Texture.MaterialId, new Vector2(X,Y), new Vector2(W,H),
                    Color.White * alpha, Align, 0, MyScreenSpaceLayer.BelowHud);
            foreach (Run run in runs)
            {
                Relation relation = factions.Relationship(data.Territories[run.Territory]);
                float opacity = geography.Ready ? (relation == Relation.Unassigned ? .08f : .27f) : .82f;
                Rect(X + W * run.X / Width, Y + H * run.Y / Height, W * run.Length / Width, H / Height,
                    FactionRegistry.PoliticalColor(relation) * opacity);
            }
            foreach (Run run in borders)
                Rect(X + W * run.X / Width, Y + H * run.Y / Height, W / Width, H / Height, new Color(22, 35, 44));
            for (int i = 0; i < data.Territories.Count; i++)
            {
                var r = data.Territories[i];
                Vector2 pos = Project(geometry.Seed(i));
                Text(r.Id.ToString("00") + " " + (r.CapturedBy != 0 ? r.CapturedTag : r.AssignedTag), Math.Min(.82f, pos.X), Math.Min(.70f, pos.Y), .12f, .7f, Color.White);
            }
            Vector3D player = playerDirection();
            if (player.LengthSquared() > 0)
            {
                Vector2 pos = Project(player);
                Rect(pos.X - .006f, pos.Y - .007f, .012f, .014f, Color.White);
                Text("YOU", Math.Min(.89f, pos.X + .009f), Math.Min(.71f, pos.Y), .05f, .62f, Color.White);
            }
            for (int i = 0; i < data.Territories.Count; i++)
            {
                var r = data.Territories[i];
                float x = .06f + (i / 4) * .45f, y = .76f + (i % 4) * .038f;
                Color c = FactionRegistry.PoliticalColor(factions.Relationship(r));
                Rect(x, y + .004f, .015f, .019f, c);
                string hq = r.CapturedBy != 0 ? " / CAPTURED" :
                    r.HasHeadquarters ? (r.StrategicHeadquarters ? " / STRATEGIC HQ" : " / HQ planned") :
                    r.FactionId == 0 ? " / No HQ" :
                    HeadquartersPlanner.CanSurvey(r) ? " / HQ survey pending" : " / HQ recovery blocked";
                Text(r.Id.ToString("00") + " " + factions.Label(r) + hq, x + .022f, y, .41f, .61f, Color.White);
            }
        }
    }
}

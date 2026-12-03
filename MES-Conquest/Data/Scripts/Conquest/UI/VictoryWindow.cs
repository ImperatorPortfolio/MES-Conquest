using Sandbox.ModAPI;
using VRage.Utils;
using VRageMath;

namespace Conquest
{
    internal sealed class VictoryWindow : MyModScreen
    {
        private readonly CampaignData data;
        private readonly MyStringId square = MyStringId.GetOrCompute("Square");
        private const MyGuiDrawAlignEnum Align = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP;

        public VictoryWindow(CampaignData data) : base("Conquest.Victory")
        {
            this.data = data;
            EnabledBackgroundFade = true; CloseOnEscape = true;
            DrawMouseCursor = true; PausesGameInSinglePlayer = true;
        }

        protected override void OnDraw(float alpha)
        {
            MyScreenSpaceSprite.Draw(square, new Vector2(.13f,.19f), new Vector2(.74f,.62f),
                new Color(12,21,30) * alpha, Align, 0, MyScreenSpaceLayer.BelowHud);
            MyScreenSpaceSprite.Draw(square, new Vector2(.13f,.19f), new Vector2(.74f,.009f),
                new Color(224,190,115) * alpha, Align, 0, MyScreenSpaceLayer.BelowHud);
            Text("EARTHLIKE / CAMPAIGN COMPLETE", .18f,.25f,1.2f,new Color(224,190,115),alpha);
            Text(data.VictoryWinner, .18f,.34f,.9f,Color.White,alpha);
            Text("Enemy objectives captured: " + data.VictoryObjectiveCount + " / " + data.VictoryObjectiveCount,
                .18f,.44f,.85f,Color.White,alpha);
            Text("Territories controlled: " + data.VictoryControlledCount + " / " + data.Territories.Count,
                .18f,.50f,.85f,Color.White,alpha);
            Text("Unassigned territories: " + data.VictoryUnassignedCount,.18f,.56f,.85f,Color.White,alpha);
            Text("All hostile territorial objectives have fallen.",.18f,.65f,.73f,new Color(174,192,204),alpha);
            Text("ESC to continue | /cq victory to review",.18f,.73f,.68f,new Color(174,192,204),alpha);
        }

        private static void Text(string s,float x,float y,float scale,Color color,float alpha)
        {
            MyScreenSpaceText.Draw("White",s,new Vector2(x,y),scale,color * alpha,Align,.64f,MyScreenSpaceLayer.BelowHud);
        }
    }
}

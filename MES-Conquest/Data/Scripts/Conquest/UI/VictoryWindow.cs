using Sandbox.ModAPI;
using VRage.Utils;
using VRageMath;

namespace Conquest
{
    internal sealed class VictoryWindow : MyModScreen
    {
        private readonly CampaignData data;
        private readonly ConquestCanvas canvas = new ConquestCanvas();

        public VictoryWindow(CampaignData data) : base("Conquest.Victory",new Vector2(.5f,.5f),new Vector2(.74f,.62f),Vector4.One)
        {
            this.data = data;
            EnabledBackgroundFade = true; CloseOnEscape = true; CloseButtonEnabled = true;
            DrawMouseCursor = true; PausesGameInSinglePlayer = true;
        }

        protected override void OnDraw(float alpha)
        {
            canvas.Alpha=alpha;
            canvas.Text("EARTHLIKE / CAMPAIGN COMPLETE",.18f,.25f,.62f,1.20f,ConquestCanvas.Gold);
            canvas.Text(data.VictoryWinner,.18f,.33f,.62f,.92f,Color.White);
            canvas.Rect(new ConquestRect(.18f,.39f,.64f,.001f),ConquestCanvas.Hairline);
            canvas.Text(data.VictoryObjectiveCount+" / "+data.VictoryObjectiveCount,.18f,.42f,.27f,1.46f,Color.White);
            canvas.Text(data.VictoryControlledCount+" / "+data.Territories.Count,.52f,.42f,.28f,1.46f,Color.White);
            canvas.Text("Enemy objectives captured",.18f,.49f,.30f,.70f,ConquestCanvas.Muted);
            canvas.Text("Territories controlled",.52f,.49f,.28f,.70f,ConquestCanvas.Muted);
            canvas.Text("Unassigned territories: "+data.VictoryUnassignedCount,.18f,.56f,.62f,.76f,Color.White);
            canvas.Rect(new ConquestRect(.18f,.62f,.64f,.001f),ConquestCanvas.Hairline);
            canvas.Text("All hostile territorial objectives have fallen.",.18f,.65f,.62f,.78f,ConquestCanvas.Gold);
            canvas.Text("ESC to continue  /  /cq victory to review",.18f,.73f,.62f,.68f,ConquestCanvas.Muted);
        }
    }
}

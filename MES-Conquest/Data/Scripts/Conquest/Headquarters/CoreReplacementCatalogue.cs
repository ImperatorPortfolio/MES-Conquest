using System;
using Sandbox.Definitions;
using VRage.Game;
using VRage.Game.ModAPI;
using VRageMath;

namespace Conquest
{
    // Ordered block-family policy, independent of decorative DLC subtype IDs.
    // A null variant is deliberate: do not replace a component-driven block until
    // its native component/container configuration has been authored and verified.
    internal static class CoreReplacementCatalogue
    {
        internal sealed class Rule
        {
            public readonly string Family, Variant;
            public Rule(string family, string variant) { Family = family; Variant = variant; }
        }

        public const string Remote = "CQ_LargeControlCore";
        public const string Battery = "CQ_LargeBatteryControlCore";
        private static readonly Rule[] Rules = {
            new Rule("RemoteControl", Remote),
            new Rule("BasicMissionBlock", null),
            new Rule("FlightMovementBlock", null),
            new Rule("PathRecorderBlock", null),
            new Rule("OffensiveCombatBlock", null),
            new Rule("DefensiveCombatBlock", null),
            new Rule("MyProgrammableBlock", "CQ_LargeProgrammableControlCore"),
            new Rule("EventControllerBlock", null),
            new Rule("TimerBlock", "CQ_LargeTimerControlCore"),
            new Rule("TransponderBlock", "CQ_LargeRelayControlCore"),
            new Rule("SensorBlock", "CQ_LargeSensorControlCore"),
            new Rule("RadioAntenna", null),
            new Rule("Beacon", null),
            new Rule("BatteryBlock", Battery)
        };

        public static bool IsCore(IMySlimBlock block)
        {
            if (block == null) return false;
            var id = block.BlockDefinition.Id;
            string type = id.TypeId.ToString();
            foreach (var rule in Rules)
                if (rule.Variant != null && id.SubtypeName == rule.Variant &&
                    (type == rule.Family || type == "MyObjectBuilder_" + rule.Family)) return true;
            return false;
        }

        public static int Priority(IMySlimBlock block)
        {
            if (block == null || block.FatBlock == null) return int.MaxValue;
            string type = block.BlockDefinition.Id.TypeId.ToString();
            for (int i = 0; i < Rules.Length; i++)
                if (type == Rules[i].Family || type == "MyObjectBuilder_" + Rules[i].Family) return i;
            return int.MaxValue;
        }

        public static string Variant(IMySlimBlock block, out string reason)
        {
            reason = null;
            int priority = Priority(block);
            if (priority == int.MaxValue) { reason = "not in control-block catalogue"; return null; }
            var rule = Rules[priority];
            if (rule.Variant == null) { reason = "native functional variant not authored"; return null; }

            MyCubeBlockDefinition source, target;
            var id = block.BlockDefinition.Id;
            if (!MyDefinitionManager.Static.TryGetCubeBlockDefinition(id, out source) || source == null ||
                source.Context == null || !source.Context.IsBaseGame)
            { reason = "not an approved native definition"; return null; }
            if (source.Size != Vector3I.One || block.FatBlock.Min != block.FatBlock.Max)
            { reason = "not a one-cell footprint"; return null; }
            if (rule.Variant == Battery &&
                id.SubtypeName != "LargeBlockBatteryBlock" && id.SubtypeName != "LargeBlockBatteryBlockWarfare2")
            { reason = "battery capacity not approved"; return null; }
            if (!MyDefinitionManager.Static.TryGetCubeBlockDefinition(new MyDefinitionId(id.TypeId, rule.Variant), out target) ||
                target == null || target.Size != source.Size || target.CubeSize != source.CubeSize)
            { reason = "compatible core definition unavailable"; return null; }
            return rule.Variant;
        }
    }
}

using System;
using System.Collections.Generic;
using Sandbox.Definitions;
using Sandbox.ModAPI;
using VRage.Game;

namespace Conquest
{
    // Explicit, read-only export of the installed definitions. No blueprint
    // spawning, production, inventory or voxel writes. Candidate names do not
    // constitute approved role/tier templates.
    internal static class NativeIndustryCatalogue
    {
        public const string FileName="ConquestIndustryCatalogue.txt";
        public static string Export(CampaignData live)
        {
            var definitions=MyDefinitionManager.Static;
            int recipes=0,materials=0,blocks=0,templates=0,invalid=0;
            using(var writer=MyAPIGateway.Utilities.WriteFileInLocalStorage(FileName,typeof(NativeIndustryCatalogue)))
            {
                writer.WriteLine("MES CONQUEST NATIVE INDUSTRY EVIDENCE v1 | planet="+live.PlanetId);
                writer.WriteLine("Blueprint quantities are raw native units; not converted to kg or adjusted for production settings.");
                writer.WriteLine("Prefab names are candidates only. Approved current HQ BOMs are calculated below.");
                var names=new List<string>();
                foreach(var pair in definitions.GetPrefabDefinitions())names.Add(pair.Key);
                names.Sort(StringComparer.Ordinal);
                foreach(var name in names)writer.WriteLine("PREFAB_CANDIDATE "+name);
                foreach(var material in definitions.GetVoxelMaterialDefinitions())
                {
                    if(material==null)continue;
                    writer.WriteLine("VOXEL_MATERIAL "+material.Id+" ore="+material.MinedOre+" ratio="+CampaignRules.Number(material.MinedOreRatio)+" harvestable="+material.CanBeHarvested);materials++;
                }
                foreach(var definition in definitions.GetAllDefinitions())
                {
                    var detector=definition as MyOreDetectorDefinition;
                    if(detector!=null)writer.WriteLine("ORE_DETECTOR "+detector.Id+" rangeM="+CampaignRules.Number(detector.MaximumRange));
                    var production=definition as MyProductionBlockDefinition;
                    if(production==null||!(production is MyAssemblerDefinition||production is MyRefineryDefinition))continue;
                    blocks++;writer.WriteLine("PRODUCTION_BLOCK "+production.Id+" enabled="+production.Enabled);
                    if(production.BlueprintClasses!=null)foreach(var group in production.BlueprintClasses)
                    {
                        if(group==null)continue;
                        writer.WriteLine("BLUEPRINT_CLASS "+production.Id+" class="+group.Id);
                        foreach(var recipe in group)writer.WriteLine("PRODUCTION_RECIPE "+production.Id+" recipe="+recipe.Id);
                    }
                }
                foreach(var recipe in definitions.GetBlueprintDefinitions())
                {
                    if(recipe==null||recipe.Prerequisites==null||recipe.Results==null)continue;
                    recipes++;
                    writer.WriteLine("RECIPE "+recipe.Id+" seconds="+CampaignRules.Number(recipe.BaseProductionTimeInSeconds)+" atomic="+recipe.Atomic+" ignoreEfficiency="+recipe.IgnoreEfficiencyMultiplier+" enabled="+recipe.Enabled);
                    foreach(var item in recipe.Prerequisites)writer.WriteLine("  INPUT "+item.Id+" amount="+item.Amount);
                    foreach(var item in recipe.Results)writer.WriteLine("  OUTPUT "+item.Id+" amount="+item.Amount);
                }
                var requested=new HashSet<string>();
                foreach(var record in live.Territories)if(record.HqCommissioned&&!string.IsNullOrEmpty(record.HqPrefab))requested.Add(record.HqPrefab);
                // Only explicitly requested templates are expanded. Avoid loading
                // every lazy prefab into memory during an ordinary forecast tick.
                const string request="ConquestIndustryPrefabs.txt";
                if(MyAPIGateway.Utilities.FileExistsInLocalStorage(request,typeof(NativeIndustryCatalogue)))
                using(var reader=MyAPIGateway.Utilities.ReadFileInLocalStorage(request,typeof(NativeIndustryCatalogue)))
                {
                    int lines=0;string line;
                    while(lines++<32&&(line=reader.ReadLine())!=null)
                    {string name=line.Trim();if(name.Length>0&&!name.StartsWith("#",StringComparison.Ordinal))requested.Add(name);}
                }
                var selected=new List<string>(requested);selected.Sort(StringComparer.Ordinal);
                foreach(var name in selected)
                {
                    try
                    {
                        var prefab=definitions.GetPrefabDefinition(name);
                        if(prefab==null||prefab.CubeGrids==null||prefab.CubeGrids.Length==0)throw new InvalidOperationException("Prefab grids missing");
                        var bom=new Dictionary<string,long>();int count=0,pcu=0,detectors=0,refineries=0,assemblers=0,drills=0;double range=0;
                        foreach(var grid in prefab.CubeGrids)
                        {
                            if(grid==null||grid.CubeBlocks==null)throw new InvalidOperationException("Grid blocks missing");
                            foreach(var block in grid.CubeBlocks)
                            {
                                if(block==null||block.TypeId.ToString().Contains("CompoundCubeBlock"))throw new InvalidOperationException("Unsupported compound or null block; manifest not certified");
                                var definition=definitions.GetCubeBlockDefinition(block);
                                if(definition==null||definition.Components==null)throw new InvalidOperationException("Block components unavailable");
                                if(definition.IsGeneratedBlock)continue;
                                if(definition.Components.Length==0)throw new InvalidOperationException("Empty component stack; manifest not certified");
                                count++;pcu=checked(pcu+definition.PCU);
                                var detector=definition as MyOreDetectorDefinition;
                                if(detector!=null){detectors++;range=Math.Max(range,detector.MaximumRange);}
                                if(definition is MyRefineryDefinition)refineries++;
                                if(definition is MyAssemblerDefinition)assemblers++;
                                if(definition is MyShipDrillDefinition)drills++;
                                foreach(var component in definition.Components)
                                {
                                    if(component.Definition==null||component.Count<=0)throw new InvalidOperationException("Invalid component stack");
                                    string id=component.Definition.Id.ToString();long previous;bom.TryGetValue(id,out previous);bom[id]=checked(previous+component.Count);
                                }
                            }
                        }
                        if(count==0||bom.Count==0)throw new InvalidOperationException("Empty build manifest");
                        writer.WriteLine("TEMPLATE "+name+" (full-build, excludes generated blocks) grids="+prefab.CubeGrids.Length+" blocks="+count+" pcu="+pcu+" detectors="+detectors+" detectorRangeM="+CampaignRules.Number(range)+" refineries="+refineries+" assemblers="+assemblers+" drills="+drills);
                        var ids=new List<string>(bom.Keys);ids.Sort(StringComparer.Ordinal);
                        foreach(var id in ids)writer.WriteLine("  COMPONENT "+id+" count="+bom[id]);
                        templates++;
                    }
                    catch(Exception ex){invalid++;writer.WriteLine("TEMPLATE_REJECTED "+name+" reason="+ex.Message);}
                }
                writer.WriteLine("COMPLETE candidates="+names.Count+" templates="+templates+" invalid="+invalid+" recipes="+recipes+" voxelMaterials="+materials+" productionBlocks="+blocks);
            }
            return "Exported "+FileName+" | BOMs "+templates+" | recipes "+recipes+" | rejected "+invalid;
        }
    }
}

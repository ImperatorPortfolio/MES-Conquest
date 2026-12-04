using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace Conquest
{
    // One planet and nearby wall pieces only. Ships and spectators use camera
    // position; showing the map or switching worlds does not alter sovereignty.
    internal sealed class GalaxySurfaceBorders
    {
        private readonly GalaxyCampaignRuntime runtime;
        private readonly Action<string> log;
        private GalaxyWorld world;
        private EarthPlanet planet;
        private BorderRenderer renderer;
        private int[] owners,influence;
        private bool groundRules,seenWall,seenSign;
        private List<GalaxyBorderMap.Pin> oldPins=new List<GalaxyBorderMap.Pin>();
        private List<GalaxyBorderMap.Pin> pins=new List<GalaxyBorderMap.Pin>();
        internal bool Enabled=true;

        internal GalaxySurfaceBorders(GalaxyCampaignRuntime runtime,Action<string> log){this.runtime=runtime;this.log=log;}

        internal void Refresh(Vector3D camera)
        {
            var state=runtime.State;
            if(state==null){Clear();return;}
            GalaxyWorld next=null;EarthPlanet surface=null;double best=double.MaxValue;
            foreach(var body in state.Worlds)
            {
                var p=runtime.Surface(body.Id);if(p==null)continue;
                double r=Vector3D.Distance(camera,p.Centre);
                if(r<p.MinimumRadius-BorderRenderer.Range||r>p.MaximumRadius+BorderRenderer.Range+BorderRenderer.Height)continue;
                double distance=Math.Abs(r-p.Radius);
                if(distance<best){best=distance;next=body;surface=p;}
            }
            if(next==null){Clear();return;}
            GalaxyBorderMap.CollectPins(runtime,state,next,pins);
            bool changed=renderer==null||world==null||world.Id!=next.Id||planet.Entity!=surface.Entity||
                groundRules!=state.GroundRules||!Same(owners,next.Control)||!Same(influence,next.Influence)||
                !GalaxyBorderMap.SamePins(oldPins,pins);
            if(world==null||world.Id!=next.Id){seenWall=false;seenSign=false;}
            world=next;planet=surface;
            if(!changed)return;
            var prior=oldPins;oldPins=pins;pins=prior;
            owners=(int[])world.Control.Clone();influence=world.Influence==null?null:(int[])world.Influence.Clone();
            groundRules=state.GroundRules;
            var arcs=GalaxyBorderMap.Trace(GalaxyBorderMap.Paint(state,world,oldPins));
            renderer=new BorderRenderer(planet,null,null,null,arcs,GalaxyBorderMap.Ahead,Label);
        }

        internal void Update(Vector3D camera)
        {if(Enabled&&renderer!=null)renderer.Update(camera,false);}

        internal void Draw(IMyCamera camera,bool showSign)
        {
            if(!Enabled||renderer==null)return;
            renderer.Draw(camera,-1,showSign);
            if(!seenWall&&renderer.DrawnQuads>0){seenWall=true;log("GALAXY BORDER drew walls on "+world.Name);}
            if(!seenSign&&renderer.SignDrawn){seenSign=true;log("GALAXY BORDER drew faction sign on "+world.Name);}
        }

        internal bool Nearest(Vector3D viewer,out Vector3D position,out string worldName)
        {
            position=Vector3D.Zero;worldName=null;
            Refresh(viewer);
            if(renderer==null)return false;
            var direction=renderer.Nearest(Vector3D.Normalize(viewer-planet.Centre));
            if(direction.LengthSquared()<.1)return false;
            position=planet.Surface(direction);worldName=world.Name;return true;
        }

        internal void Clear()
        {
            if(renderer!=null)renderer.Clear();
            renderer=null;world=null;planet=null;owners=null;influence=null;
            oldPins.Clear();pins.Clear();
        }

        private BorderRenderer.Sign Label(int slot)
        {
            var state=runtime.State;
            if(state==null||slot<0||slot>=state.Factions.Count)
                return new BorderRenderer.Sign{Name="Unclaimed land",Status="UNCLAIMED TERRITORY",
                    Location=world.Name,Colour=FactionRegistry.PoliticalColor(Relation.Unassigned)};
            var f=state.Factions[slot];var relation=runtime.PlayerRelation(f);
            if(relation==Relation.Missing||relation==Relation.Unassigned)relation=Relation.Neutral;
            return new BorderRenderer.Sign{Name=f.Name+" ("+f.Tag+")",
                Status=relation==Relation.Player?"YOUR TERRITORY":relation.ToString().ToUpperInvariant()+" TERRITORY",
                Location=world.Name,Colour=FactionRegistry.PoliticalColor(relation)};
        }

        private static bool Same(int[] a,int[] b)
        {
            if(a==b)return true;if(a==null||b==null||a.Length!=b.Length)return false;
            for(int i=0;i<a.Length;i++)if(a[i]!=b[i])return false;
            return true;
        }
    }
}
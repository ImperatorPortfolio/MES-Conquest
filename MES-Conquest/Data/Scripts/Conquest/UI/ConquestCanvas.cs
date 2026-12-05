using System;
using Sandbox.ModAPI;
using VRage.Utils;
using VRageMath;

namespace Conquest
{
    // Shared layout, hit testing and rendering for the two conquest scopes.
    internal struct ConquestRect
    {
        public readonly float X,Y,W,H;
        public ConquestRect(float x,float y,float w,float h) { X=x;Y=y;W=w;H=h; }
        public bool Contains(Vector2 p) { return p.X>=X && p.X<X+W && p.Y>=Y && p.Y<Y+H; }
        public ConquestRect Inset(float x,float y){return new ConquestRect(X+x,Y+y,W-2*x,H-2*y);}
        public static ConquestRect FitMap(ConquestRect frame,Vector2 unit)
        {
            float ratio=Math.Max(1,unit.X)/(2*Math.Max(1,unit.Y));
            float width=Math.Min(frame.W,frame.H/ratio),height=width*ratio;
            return new ConquestRect(frame.X+(frame.W-width)/2,frame.Y+(frame.H-height)/2,width,height);
        }
        public RectangleF Bounds { get { return new RectangleF(X,Y,W,H); } }
        public Rectangle Pixels
        {
            get
            {
                Vector2 a=MyScreenSpace.NormalizedToPixels(new Vector2(X,Y));
                Vector2 b=MyScreenSpace.NormalizedToPixels(new Vector2(X+W,Y+H));
                int x=(int)Math.Round(a.X),y=(int)Math.Round(a.Y);
                return new Rectangle(x,y,Math.Max(1,(int)Math.Round(b.X)-x),Math.Max(1,(int)Math.Round(b.Y)-y));
            }
        }
    }

    internal sealed class ConquestCanvas
    {
        private readonly MyStringId square=MyStringId.GetOrCompute("Square");
        private const MyGuiDrawAlignEnum Align=MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP;
        public static readonly Color Muted=new Color(183,203,216), Gold=new Color(224,190,115),
            Accent=new Color(118,199,244), Ink=new Color(11,23,33),
            Hairline=new Color(87,115,137,135), Panel=new Color(15,26,38,235),
            Surface=new Color(23,39,55,218), Hover=new Color(38,64,86,240),
            Selected=new Color(29,60,78,244), Alert=new Color(247,133,117);
        private readonly MyStringId circle=MyStringId.GetOrCompute("Circle");
        private readonly MyStringId ring=MyStringId.GetOrCompute("CircleHollow");
        private bool circleAvailable,ringAvailable,materialsChecked;
        public void Prepare()
        {
            if(materialsChecked)return;
            circleAvailable=MyScreenSpaceSprite.IsMaterialAvailable(circle);
            ringAvailable=MyScreenSpaceSprite.IsMaterialAvailable(ring);
            materialsChecked=true;
        }
        private float widthFactor=1f;
        private RectangleF workspaceSafe;
        public float WidthFactor {get{return widthFactor;}}
        public void SetWorkspaceWidth(bool wide)
        {
            var session=MyAPIGateway.Session;
            var camera=session==null?null:session.Camera;
            var safe=MyScreenSpace.GetSafeGuiArea();workspaceSafe=safe;
            if(!wide||camera==null||safe.Width<1){widthFactor=1;return;}
            var view=camera.ViewportSize;
            var offset=camera.ViewportOffset;
            // Expand symmetrically inside the render viewport, with a cap for extra-wide displays.
            double centre=safe.X+safe.Width*.5;
            double room=2*Math.Min(centre-offset.X,offset.X+view.X-centre)-12;
            double width=Math.Min(room,Math.Min(view.X,safe.Height*2.35));
            widthFactor=(float)Math.Max(1,Math.Min(1.40,width/safe.Width));
        }

        public Vector2 ToPixels(Vector2 point)
        {
            if(widthFactor==1)return MyScreenSpace.NormalizedToPixels(point);
            return new Vector2(workspaceSafe.X+workspaceSafe.Width*(.5f+(point.X-.5f)*widthFactor),
                workspaceSafe.Y+workspaceSafe.Height*point.Y);
        }
        public Vector2 FromPixels(Vector2 pixel)
        {
            var p=MyScreenSpace.PixelsToNormalized(pixel);
            return new Vector2(.5f+(p.X-.5f)/widthFactor,p.Y);
        }
        public Vector2 PixelSize(Vector2 size)
        {var v=MyScreenSpace.PixelSizeToNormalized(size);return new Vector2(v.X/widthFactor,v.Y);}
        public Rectangle Pixels(ConquestRect rect)
        {
            if(widthFactor==1)return rect.Pixels;
            Vector2 a=ToPixels(new Vector2(rect.X,rect.Y)),b=ToPixels(new Vector2(rect.X+rect.W,rect.Y+rect.H));
            int x=(int)Math.Round(a.X),y=(int)Math.Round(a.Y);
            return new Rectangle(x,y,Math.Max(1,(int)Math.Round(b.X)-x),Math.Max(1,(int)Math.Round(b.Y)-y));
        }
        public MyScreenSpace.MyScissorScope Clip(ConquestRect rect)
        {return MyScreenSpace.UsingScissorRectanglePixels(Pixels(rect),MyScreenSpaceLayer.BelowHud);}
        public bool TryCursor(out Vector2 cursor)
        {
            Vector2 pixel;
            bool available=MyScreenSpace.TryGetCursorPositionPixels(out pixel);
            cursor=available?FromPixels(pixel):Vector2.Zero;
            return available;
        }
        public Vector2 Measure(string text,float scale)
        {
            Vector2 size=MyScreenSpaceText.Measure("White",text,scale);
            return new Vector2(size.X/widthFactor,size.Y);
        }

        public float Alpha;
        public Vector2 Cursor;
        public bool HasCursor;
        public void Rect(ConquestRect r,Color color)
        {
            FillPixels(Pixels(r),color);
        }
        public void Text(string text,float x,float y,float width,float scale,Color color)
        {
            if(string.IsNullOrEmpty(text)||width<=0)return;
            // Keep native font metrics authoritative at the player's current UI scale.
            float measured=Measure(text,scale).X;
            if(measured>width)scale*=width/measured;
            MyScreenSpaceText.DrawPixels("White",text,ToPixels(new Vector2(x,y)),scale,color*Alpha,Align,
                MyScreenSpace.NormalizedSizeToPixels(new Vector2(width*widthFactor,0)).X,MyScreenSpaceLayer.BelowHud);
        }
        public void Section(string title,float x,float y,float width,Color color)
        {Text(title,x,y,width,.82f,color);}

        public void Wrapped(string text,ConquestRect bounds,float scale,float lineHeight,int lines,Color color)
        {
            if(string.IsNullOrEmpty(text)||lines<1)return;
            var words=text.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
            string row="";int line=0;
            foreach(string word in words)
            {
                string next=row.Length==0?word:row+" "+word;
                if(row.Length>0&&Measure(next,scale).X>bounds.W)
                {
                    bool last=line+1==lines;
                    Text(last?row+" ...":row,bounds.X,bounds.Y+line*lineHeight,bounds.W,scale,color);
                    if(last)return;
                    line++;row=word;
                }
                else row=next;
            }
            Text(row,bounds.X,bounds.Y+line*lineHeight,bounds.W,scale,color);
        }

        public void Stat(ConquestRect r,string label,string value,Color color)
        {
            Rect(r,Surface);
            Text(label,r.X+.009f,r.Y+.004f,r.W-.018f,.58f,Muted);
            Text(value,r.X+.009f,r.Y+.023f,r.W-.018f,.73f,color);
        }

        public void Button(ConquestRect r,string text,bool selected=false,bool enabled=true)
        {CommandButton(r,text,selected,enabled);}
        // List selection is a quiet leading rule rather than another button tile.
        public void ListRow(ConquestRect r,string label,Color status,bool selected)
        {
            bool hover=HasCursor&&r.Contains(Cursor);
            CommandRound(r,5,hover?Hover:selected?Selected:Surface*.64f);
            if(selected)Rect(new ConquestRect(r.X,r.Y+.004f,.002f,r.H-.008f),Accent);
            Text(label,r.X+.010f,r.Y+.006f,r.W-.033f,.67f,selected?Color.White:Muted);
            Marker(new Vector2(r.X+r.W-.012f,r.Y+r.H/2),5,status,false);
        }
        // Native LCD/GUI sprite glyphs are pixel-square, independent of screen aspect.
        public void Marker(Vector2 centre,int radius,Color color,bool selected)
        {
            Vector2 p=ToPixels(centre);
            int x=(int)Math.Round(p.X),y=(int)Math.Round(p.Y);
            int outer=radius+3;
            MyScreenSpaceSprite.DrawPixels(circleAvailable?circle:square,
                new Rectangle(x-outer,y-outer,outer*2,outer*2),null,Ink*Alpha,0,MyScreenSpaceLayer.BelowHud);
            MyScreenSpaceSprite.DrawPixels(circleAvailable?circle:square,
                new Rectangle(x-radius,y-radius,radius*2,radius*2),null,color*Alpha,0,MyScreenSpaceLayer.BelowHud);
            if(selected&&ringAvailable)
            {
                int rim=radius+6;
                MyScreenSpaceSprite.DrawPixels(ring,new Rectangle(x-rim,y-rim,rim*2,rim*2),
                    null,Gold*Alpha,0,MyScreenSpaceLayer.BelowHud);
            }
        }
        public void FillPixels(Rectangle bounds,Color color)
        {
            MyScreenSpaceSprite.DrawPixels(square,bounds,null,color*Alpha,0,MyScreenSpaceLayer.BelowHud);
        }
        public void LinePixels(Vector2 start,Vector2 end,Color color)
        {
            Vector2 d=end-start;
            float length=d.Length();
            if(length<.7f)return;
            int w=Math.Max(1,(int)Math.Round(length)+1);
            var mid=(start+end)*.5f;
            MyScreenSpaceSprite.DrawPixels(square,new Rectangle((int)Math.Round(mid.X-w*.5f),(int)Math.Round(mid.Y-.5f),w,1),
                null,color*Alpha,(float)Math.Atan2(d.Y,d.X),MyScreenSpaceLayer.BelowHud);
        }

        public void RingPixels(Vector2 centre,float radius,Color color)
        {
            if(radius<1)return;
            if(ringAvailable&&radius<=30)
            {
                int r=(int)Math.Round(radius);
                MyScreenSpaceSprite.DrawPixels(ring,new Rectangle((int)Math.Round(centre.X)-r,(int)Math.Round(centre.Y)-r,r*2,r*2),
                    null,color*Alpha,0,MyScreenSpaceLayer.BelowHud);
                return;
            }
            const int segments=100;
            var old=centre+new Vector2(radius,0);
            for(int i=1;i<=segments;i++)
            {
                double a=i*(Math.PI*2/segments);
                var p=centre+new Vector2((float)Math.Cos(a)*radius,(float)Math.Sin(a)*radius);
                LinePixels(old,p,color);old=p;
            }
        }


        public void Texture(MyStringId id,ConquestRect bounds,Rectangle? source)
        {
            MyScreenSpaceSprite.DrawPixels(id,Pixels(bounds),source,Color.White*Alpha,0,MyScreenSpaceLayer.BelowHud);
        }
        public void TexturePixels(MyStringId id,Rectangle bounds)
        {MyScreenSpaceSprite.DrawPixels(id,bounds,null,Color.White*Alpha,0,MyScreenSpaceLayer.BelowHud);}

        // Rounded chrome and fades are scoped to the command surface; screen-space
        // strips preserve the curve at native resolution without a custom GUI DLL.
        public void CommandRound(ConquestRect rect,int radius,Color colour)
        {
            var p=Pixels(rect);
            radius=Math.Min(radius,Math.Min(p.Width,p.Height)/2);
            if(radius<2){FillPixels(p,colour);return;}
            FillPixels(new Rectangle(p.X,p.Y+radius,p.Width,p.Height-2*radius),colour);
            for(int y=0;y<radius;y++)
            {
                double d=radius-y-.5;
                int inset=radius-(int)Math.Ceiling(Math.Sqrt(radius*radius-d*d));
                FillPixels(new Rectangle(p.X+inset,p.Y+y,p.Width-2*inset,1),colour);
                FillPixels(new Rectangle(p.X+inset,p.Bottom-1-y,p.Width-2*inset,1),colour);
            }
        }
        public void CommandFade(ConquestRect rect,Color colour,bool darkAtTop)
        {
            var p=Pixels(rect);
            for(int i=0;i<16;i++)
            {
                float f=(darkAtTop?15-i:i)/15f;
                int y=p.Y+p.Height*i/16, end=p.Y+p.Height*(i+1)/16;
                if(end>y&&f>0)FillPixels(new Rectangle(p.X,y,p.Width,end-y),colour*(f*f));
            }
        }
        public void CommandPanel(ConquestRect rect)
        {
            var inset=PixelSize(new Vector2(1,1));
            CommandRound(rect,9,new Color(72,97,117));
            var inner=rect.Inset(inset.X,inset.Y);
            CommandRound(inner,8,new Color(12,21,32));
            CommandFade(new ConquestRect(inner.X+.003f,inner.Y+.007f,inner.W-.006f,inner.H*.55f),new Color(23,36,49,175),true);
        }
        public void CommandButton(ConquestRect r,string label,bool active=false,bool enabled=true)
        {
            bool over=enabled&&HasCursor&&r.Contains(Cursor);
            var pixel=PixelSize(new Vector2(1,1));
            CommandRound(r,6,active?new Color(102,215,250):over?new Color(129,153,172):new Color(68,88,105));
            CommandRound(r.Inset(pixel.X,pixel.Y),5,active?new Color(21,62,82):over?new Color(35,59,76):new Color(19,30,43));
            if(active)CommandFade(r.Inset(.003f,.004f),new Color(48,151,192,113),false);
            if(string.IsNullOrEmpty(label))return;
            float scale=.65f, width=r.W-.010f;
            Vector2 size=Measure(label,scale);
            if(size.X>width){scale*=width/size.X;size=Measure(label,scale);}
            Text(label,r.X+(r.W-size.X)/2,r.Y+(r.H-size.Y)/2,width,scale,enabled?Color.White:Muted*.56f);
        }

        public void WorkspaceShell()
        {
            Rect(new ConquestRect(.004f,.019f,.992f,.936f),new Color(9,17,26));
            CommandFade(new ConquestRect(.005f,.020f,.990f,.151f),new Color(33,47,63,230),true);
            Rect(new ConquestRect(.019f,.105f,.962f,.001f),Hairline);
        }

        public void MapLabel(string label,Vector2 p,float width,Color color)
        {
            Vector2 shadow=PixelSize(new Vector2(1.5f,1.5f));
            Text(label,p.X-shadow.X,p.Y,width,.65f,Color.Black);
            Text(label,p.X+shadow.X,p.Y+shadow.Y,width,.65f,Color.Black);
            Text(label,p.X,p.Y,width,.65f,color);
        }
    }
}

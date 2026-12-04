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
        public float Alpha;
        public Vector2 Cursor;
        public bool HasCursor;
        public void Rect(ConquestRect r,Color color)
        {
            MyScreenSpaceSprite.Draw(square,new Vector2(r.X,r.Y),new Vector2(r.W,r.H),
                color*Alpha,Align,0,MyScreenSpaceLayer.BelowHud);
        }
        public void Text(string text,float x,float y,float width,float scale,Color color)
        {
            if(string.IsNullOrEmpty(text)||width<=0)return;
            // Keep native font metrics authoritative at the player's current UI scale.
            float measured=MyScreenSpaceText.Measure("White",text,scale).X;
            if(measured>width)scale*=width/measured;
            MyScreenSpaceText.Draw("White",text,new Vector2(x,y),scale,color*Alpha,Align,width,MyScreenSpaceLayer.BelowHud);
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
                if(row.Length>0&&MyScreenSpaceText.Measure("White",next,scale).X>bounds.W)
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
        {
            bool hover=enabled && HasCursor && r.Contains(Cursor);
            Rect(r,!enabled?Ink*.72f:hover?Hover:selected?Selected:Surface);
            if(selected||hover)
                Rect(new ConquestRect(r.X,r.Y+r.H-.002f,r.W,.002f),selected?Accent:Hairline);
            float scale=.72f,width=r.W-.012f;
            Vector2 size=MyScreenSpaceText.Measure("White",text,scale);
            if(size.X>width){scale*=width/size.X;size=MyScreenSpaceText.Measure("White",text,scale);}
            Text(text,r.X+(r.W-size.X)/2,r.Y+(r.H-size.Y)/2,width,scale,
                !enabled?Muted*.60f:selected||hover?Accent:Color.White);
        }
        // List selection is a quiet leading rule rather than another button tile.
        public void ListRow(ConquestRect r,string label,Color status,bool selected)
        {
            bool hover=HasCursor&&r.Contains(Cursor);
            Rect(r,hover?Hover:selected?Selected:Surface*.64f);
            if(selected)Rect(new ConquestRect(r.X,r.Y+.004f,.002f,r.H-.008f),Accent);
            Text(label,r.X+.010f,r.Y+.006f,r.W-.033f,.67f,selected?Color.White:Muted);
            Marker(new Vector2(r.X+r.W-.012f,r.Y+r.H/2),5,status,false);
        }
        // Native LCD/GUI sprite glyphs are pixel-square, independent of screen aspect.
        public void Marker(Vector2 centre,int radius,Color color,bool selected)
        {
            Vector2 p=MyScreenSpace.NormalizedToPixels(centre);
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
            MyScreenSpaceSprite.DrawPixels(id,bounds.Pixels,source,Color.White*Alpha,0,MyScreenSpaceLayer.BelowHud);
        }
        public void TexturePixels(MyStringId id,Rectangle bounds)
        {MyScreenSpaceSprite.DrawPixels(id,bounds,null,Color.White*Alpha,0,MyScreenSpaceLayer.BelowHud);}
        public void MapLabel(string label,Vector2 p,float width,Color color)
        {
            Vector2 shadow=MyScreenSpace.PixelSizeToNormalized(new Vector2(1.5f,1.5f));
            Text(label,p.X-shadow.X,p.Y,width,.65f,Color.Black);
            Text(label,p.X+shadow.X,p.Y+shadow.Y,width,.65f,Color.Black);
            Text(label,p.X,p.Y,width,.65f,color);
        }
    }
}

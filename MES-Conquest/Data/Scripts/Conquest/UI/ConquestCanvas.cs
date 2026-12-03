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
        public static readonly Color Background=new Color(12,21,30), Panel=new Color(20,33,45),
            Raised=new Color(35,51,65), Muted=new Color(166,187,203), Gold=new Color(224,190,115);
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
            MyScreenSpaceText.Draw("White",text,new Vector2(x,y),scale,color*Alpha,Align,width,MyScreenSpaceLayer.BelowHud);
        }
        public void Button(ConquestRect r,string text,bool selected=false,bool enabled=true)
        {
            bool hover=enabled && HasCursor && r.Contains(Cursor);
            Rect(r,selected?new Color(45,76,108):hover?Raised:Panel);
            if(selected) Rect(new ConquestRect(r.X,r.Y+r.H-.003f,r.W,.003f),new Color(91,161,225));
            Text(text,r.X+.009f,r.Y+.006f,r.W-.016f,.66f,enabled?Color.White:Muted*.65f);
        }
        public void Texture(MyStringId id,ConquestRect bounds,Rectangle? source)
        {
            MyScreenSpaceSprite.DrawPixels(id,bounds.Pixels,source,Color.White*Alpha,0,MyScreenSpaceLayer.BelowHud);
        }
        public void MapLabel(string label,Vector2 p,float width,Color color)
        {
            Vector2 shadow=MyScreenSpace.PixelSizeToNormalized(new Vector2(1.5f,1.5f));
            Text(label,p.X-shadow.X,p.Y,width,.65f,Color.Black);
            Text(label,p.X+shadow.X,p.Y+shadow.Y,width,.65f,Color.Black);
            Text(label,p.X,p.Y,width,.65f,color);
        }
    }
}

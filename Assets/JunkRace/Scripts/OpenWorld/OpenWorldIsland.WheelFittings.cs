using UnityEngine;
using static UnityEngine.Vector3;

namespace JunkRace
{
    sealed partial class OpenWorldIsland
    {
        sealed partial class Fittings
        {
            // A band around the axle. Hide the inner wall inside the tire or rim.
            void Band(float radius, float inner, float offset, float width, Tone color, int count = 20)
            {
                var a = right * (offset - width*.5f);
                var b = right * (offset + width*.5f);
                for (int i=0; i<count; i++)
                {
                    Vector3 u = Circle(i,count), v = Circle(i+1,count);
                    Face(a+u*radius,a+v*radius,b+v*radius,b+u*radius,color);
                    Face(b+u*inner,b+u*radius,b+v*radius,b+v*inner,color);
                    Face(a+v*inner,a+v*radius,a+u*radius,a+u*inner,color);
                }
            }

            void Hub(float depth, float radius, int bolts)
            {
                for (int sign=-1; sign<=1; sign+=2)
                {
                    var n = right*sign;
                    Pin(n*(depth-.036f),n,radius,.038f,Tone.Black,Tone.Iron,12);
                    Pin(n*depth,n,radius*.45f,.019f,Tone.Rust,Tone.Steel,8);
                    Pin(n*(depth+.014f),n,radius*.28f,.02f,Tone.Iron,Tone.Brass);
                    for (int i=0; i<bolts; i++)
                        Bolt(n*(depth+.002f)+Circle(i,bolts)*(radius*.74f),n,radius*.105f);
                }
            }

            void Tread(float radius, float halfWidth, float depth, int count)
            {
                // Alternating halves of a chevron, pitched around the rolling axis.
                for (int i=0; i<count; i++)
                {
                    var n = Circle(i,count);
                    var tangent = Vector3.Cross(n,right);
                    for (int sign=-1; sign<=1; sign+=2)
                    {
                        var center = n*radius + right*(sign*halfWidth*.49f);
                        Box(center,(right+tangent*(sign*.41f))*(halfWidth*.47f),
                            tangent*(radius*1.72f/count),n*depth,i%3==0 ? Tone.Tire : Tone.Dust);
                    }
                }
            }

            bool Wheel(string design)
            {
                switch (design)
                {
                    case "Колесо":
                        Tread(.373f,.054f,.015f,24);
                        Band(.236f,.207f,0,.148f,Tone.Iron);
                        Band(.222f,.211f,0,.156f,Tone.Zinc);
                        Hub(.098f,.117f,5);
                        break;
                    case "Колесо квадроцикла":
                        Tread(.406f,.109f,.027f,16);
                        Band(.246f,.207f,0,.17f,Tone.Iron);
                        Band(.224f,.212f,0,.18f,Tone.Brass);
                        Hub(.104f,.132f,6);
                        break;
                    case "Колесо от телеги":
                        Band(.605f,.553f,0,.113f,Tone.Iron);
                        Hub(.104f,.152f,6);
                        for (int i=0; i<10; i++)
                            for (int s=-1; s<=1; s+=2)
                                Bolt(Circle(i,10)*.51f+right*(s*.073f),right*s,.016f);
                        break;
                    case "Велосипедное колесо":
                        Band(.507f,.495f,0,.047f,Tone.Brass,24);
                        Hub(.07f,.041f,0);
                        for (int s=-1; s<=1; s+=2)
                        {
                            var p = up*(s*.37f) + forward*(s*.018f);
                            Block(p,.031f,.143f,.05f,Tone.Iron);
                            Block(p,.038f,.112f,.028f,Tone.Orange);
                        }
                        break;
                    case "Иллюминатор":
                        Band(.352f,.332f,0,.074f,Tone.Iron,16);
                        Band(.259f,.235f,0,.16f,Tone.Brass,16);
                        for (int i=1; i<16; i+=2)
                            Bolt(Circle(i,16)*.294f+right*.078f,right,.012f);
                        break;
                    case "Люк":
                        Band(.354f,.32f,0,.111f,Tone.Iron,16);
                        Hub(.071f,.073f,4);
                        for (int i=0; i<16; i++)
                        {
                            var n = Circle(i,16);
                            Box(n*.315f,right*.058f,Vector3.Cross(n,right)*.014f,n*.027f,Tone.Steel);
                        }
                        break;
                    case "Спасательный круг":
                        // Lifeline with four canvas loops, leaving the centre open.
                        for (int i=0; i<20; i++)
                        {
                            var n = Circle(i,20);
                            Bar(n*.414f,Circle(i+1,20)*.414f,.012f,Tone.Rope);
                            if (i%5==0) Box(n*.397f,right*.021f,Vector3.Cross(n,right)*.034f,n*.025f,Tone.Teal);
                        }
                        break;
                    default: return false;
                }
                return true;
            }
        }
    }
}

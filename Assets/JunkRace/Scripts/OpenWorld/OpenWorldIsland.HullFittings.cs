using UnityEngine;
using static UnityEngine.Vector3;

namespace JunkRace
{
    sealed partial class OpenWorldIsland
    {
        sealed partial class Fittings
        {
            void Hull(string design)
            {
                switch (design)
                {
                    case "Ванна":
                        // Follow the sixteen original facets, including the rolled enamel lip.
                        Vector3 Lip(int i) => new Vector3(.998f*Circle(i,16).y,0,1.495f*Circle(i,16).z) + up*.638f;
                        for (int i=0; i<16; i++)
                        {
                            var a=Lip(i);
                            var b=Lip(i+1);
                            Bar(a,b,.032f,Tone.Ivory);
                            if (i%2==0) Pin(a*.946f+up*.043f,up,.022f,.009f,Tone.Iron,Tone.Brass);
                        }
                        // Split the rear repair plate at the crease between the two rear facets.
                        for (int s=-1; s<=1; s+=2)
                        {
                            var x = new Vector3(.151f,0,s*.049f);
                            var y = new Vector3(0,.108f,-.057f);
                            var p = new Vector3(0,.246f,-1.318f)+x*s;
                            Box(p,-x,y,new Vector3(0,.014f,-.026f),Tone.Orange);
                            for(int j=-1;j<=1;j+=2)
                                Bolt(p+x*(s*.67f)+y*(j*.62f)+back*.025f,Vector3.Cross(-x,y).normalized,.025f);
                        }
                        break;
                    case "Паллет":
                        for (int i=-2; i<=2; i++)
                            for (int j=-1; j<=1; j++)
                                Pin(new Vector3(i*.32f,.084f,j*1.04f),up,.029f,.022f,Tone.Black,Tone.Iron);
                        for (int s=-1;s<=1;s+=2)
                            Plate(new Vector3(.64f*s,.099f,0),right*.102f,back*.316f,Tone.Iron,.019f);
                        break;
                    case "Стол":
                        for (int s=-1;s<=1;s+=2)
                            for (int t=-1;t<=1;t+=2)
                            {
                                var p = new Vector3(.63f*s,.142f,.96f*t);
                                Block(p,.188f,.108f,.18f,Tone.Iron);
                                Bolt(p+right*(s*.094f),right*s,.026f);
                                Bolt(p+forward*(t*.09f),forward*t,.026f);
                                Block(p+up*.566f,.172f,.06f,.152f,Tone.Rust);
                            }
                        break;
                    case "Шкаф":
                        Block(new Vector3(0,-.022f,0),.018f,.021f,1.9f,Tone.Wood);
                        for (int s=-1;s<=1;s+=2)
                        {
                            Handle(new Vector3(s*.078f,-.026f,0),.11f,Tone.Brass);
                            for (int t=-1;t<=1;t+=2)
                            {
                                var p=new Vector3(s*.368f,-.018f,t*.714f);
                                Plate(p,right*.051f,back*.106f,Tone.Iron,.011f);
                                Bar(p+right*(s*.045f)-forward*.109f,p+right*(s*.045f)+forward*.109f,.018f,Tone.Brass);
                            }
                        }
                        break;
                    case "Диван":
                        for (int s=-1;s<=1;s+=2)
                        {
                            var p = new Vector3(-.334f,.5f,s*.398f);
                            Bar(p-forward*.294f,p+forward*.294f,.011f,Tone.Wine);
                            for (int j=-1;j<=1;j++)
                            {
                                var button = new Vector3(-.21f,.262f,s*.398f+j*.19f);
                                Pin(button+left*.012f,right,.034f,.018f,Tone.Wine,Tone.Wine,8);
                                Pin(button,right,.018f,.011f,Tone.Wine,Tone.Stitch);
                            }
                            Bar(new Vector3(.376f,-.017f,s*.1f),new Vector3(.376f,-.017f,s*.686f),.014f,Tone.Wine);
                        }
                        break;
                    case "Надувной фламинго":
                        for(int i=0;i<24;i++)
                        {
                            Vector3 Seam(int j) => new Vector3(.55f*Circle(j,24).y,-.133f,.747f*Circle(j,24).z-.148f);
                            Bar(Seam(i),Seam(i+1),.01f,Tone.Pink);
                        }
                        var valve = new Vector3(0,.102f,-.683f);
                        Pin(valve,up,.057f,.02f,Tone.Pink,Tone.Ivory,10);
                        Pin(valve+up*.016f,up,.031f,.031f,Tone.Teal,Tone.Iron,8);
                        break;
                    case "Дверь":
                        Handle(new Vector3(-.283f,-.016f,0),.092f,Tone.Brass);
                        for(int s=-1;s<=1;s+=2)
                        {
                            var p = new Vector3(.328f,-.012f,s*.677f);
                            Plate(p,right*.068f,back*.082f,Tone.Iron,.011f);
                            Bar(p+right*.063f+back*.09f,p+right*.063f+forward*.09f,.016f,Tone.Rust);
                        }
                        break;
                    case "Доска для сёрфинга":
                        for(int i=0;i<6;i++)
                            Block(new Vector3(0,-.004f,-.79f+.065f*i),.204f+.018f*i,.018f,.048f,Tone.Teal);
                        Pin(new Vector3(0,-.005f,-.932f),up,.042f,.014f,Tone.Steel,Tone.Iron,10);
                        break;
                    case "Строительный ковш":
                        Plate(new Vector3(0,.225f,-1.246f),left*.303f,new Vector3(0,.127f,-.022f),Tone.Orange,.024f);
                        for (int s=-1;s<=1;s+=2)
                            for(int j=-1;j<=1;j++)
                            {
                                var n=right*s;
                                Pin(n*.798f+up*.238f+forward*(.678f*j),n,.08f,.062f,Tone.Rust,Tone.Iron,10);
                                Bolt(n*.86f+up*.238f+forward*(.678f*j),n,.035f);
                            }
                        break;
                    case "Рыбацкая лодка":
                        for (int s=-1;s<=1;s+=2)
                        {
                            var p=new Vector3(.453f*s,-.108f,-1.449f);
                            foreach(var b in new[]{new Vector3(.475f*s,-.108f,-.609f),new Vector3(.464f*s,-.108f,.059f),
                                new Vector3(.416f*s,-.1f,.609f),new Vector3(.314f*s,-.056f,1.072f),new Vector3(.153f*s,-.03f,1.406f)})
                            {
                                Bar(p,b,.026f,Tone.Wood);
                                Bolt(p+right*(s*.013f),right*s,.015f);
                                p=b;
                            }
                            Bolt(new Vector3(.295f*s,-.218f,-.926f),up,.02f);
                            Bolt(new Vector3(.258f*s,-.218f,.495f),up,.02f);
                        }
                        break;
                    case "Тележка":
                        var grip = new Vector3(0,.394f,-.725f);
                        for(int s=-1;s<=1;s+=2)
                        {
                            Pin(grip+right*(s*.144f),right*s,.043f,.19f,Tone.Tire,Tone.Orange,10);
                            for(int j=0;j<4;j++)
                                Pin(grip+right*(s*(.164f+j*.047f)),right*s,.046f,.012f,Tone.Dust,Tone.Dust,10);
                        }
                        Plate(new Vector3(0,.146f,-.59f),left*.155f,new Vector3(0,.063f,-.008f),Tone.Orange,.012f);
                        break;
                }
            }

            void Handle(Vector3 p, float span, Tone paint)
            {
                for(int s=-1;s<=1;s+=2)
                    Pin(p+forward*(span*s),up,.024f,.057f,Tone.Iron,paint);
                Bar(p+up*.052f-forward*span,p+up*.052f+forward*span,.018f,paint);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ScadLira;

namespace SmartMesher
{
    // One random stream per ID. Generating a subset cannot perturb later cases.
    internal sealed class PlanCase
    {
        public readonly int Id;
        public readonly string Family,Shape,Text;
        public readonly double Step;
        public double Area,Length;
        public int Holes;
        public bool Holdout {get{return Id>800;}}
        public string Key {get{return Id.ToString("0000",CultureInfo.InvariantCulture);}}
        readonly Random rng;
        readonly List<string> lines=new List<string>();
        double Pick(int low,int high){return rng.Next(low,high+1)/10.0;}
        void Row(string key,params double[] data)
        {
            lines.Add(key+" "+string.Join(" ",data.Select(x=>Math.Round(x,6).ToString("0.######",CultureInfo.InvariantCulture))));
        }
        void Ring(string key,params double[] a)
        {
            Row(key,a);
            double sum=0;
            for(int i=0;i<a.Length;i+=2)
            {
                int j=(i+2)%a.Length;
                double x=a[j]-a[i],y=a[j+1]-a[i+1];
                Length+=Math.Sqrt(x*x+y*y);
                sum+=a[i]*a[j+1]-a[j]*a[i+1];
            }
            Area+=Math.Abs(sum)*.5*(key=="void"?-1:1);
            if(key=="void")Holes++;
        }
        void Shaft(double x,double y,double w,double h)
        {
            Row("opening",x,y,x+w,y+h);
            Area-=w*h;Length+=2*(w+h);Holes++;
        }
        public PlanCase(int seed,int id)
        {
            Plan.Check(id>=1 && id<=1000 && seed>=0 && seed<=1000000,"Invalid benchmark seed or ID.");
            Id=id;
            rng=new Random(seed+id*1000003);
            int k=(id-1)%10,index=(id-1)/10;
            Step=Pick(5,8);
            Row("plate",3000000,.2,Pick(2,5));
            Row("frame",Pick(-450,450),Pick(-450,450),Pick(-50,100),Pick(-880,880));
            double w=Pick(150,236),h=Pick(116,168);
            double a=Pick(40,61),b=w-Pick(39,59),c=Pick(32,44),d=h-Pick(35,47);
            if(k==0 || k==4)
            {
                Family=k==0?"rectangle":"skew";
                if(k==0)
                {
                    Shape="bands";
                    Ring("contour",0,0,w,0,w,h,0,h);
                }
                else if(index%2==0)
                {
                    Shape="wing";
                    double rise=Pick(32,56);
                    Ring("contour",0,0,w,0,w,h,w-rise,h+rise,-rise*.5,h*.62,0,h*.62-rise*.5);
                }
                else
                {
                    Shape="trapezoid";
                    double offset=Pick(12,Holdout?68:40);
                    Ring("contour",0,0,w,0,w+offset,h,offset*.5,h);
                }
                Row("bearing",a,2,a,5,Pick(4,7));
                Row("bearing",a,5,b,5,.5);
                Row("bearing",b,2,b,2,.6);
                if(index%3==0)Row("bearing",a+1,2.4,b,3.8,.4);
                lines.Add("cross-field");
            }
            else if(k<=2)
            {
                Family="returns";
                int shape=Holdout?4+(index+k)%2:(index*2+k)%4;
                Shape=new[]{"L","U","T","Z","H","comb"}[shape];
                if(shape==0)Ring("polygon",0,0,w,0,w,c,a,c,a,h,0,h);
                if(shape==1)Ring("polygon",0,0,w,0,w,h,b,h,b,c,a,c,a,h,0,h);
                if(shape==2)Ring("polygon",a,0,b,0,b,d,w,d,w,h,0,h,0,d,a,d);
                if(shape==3)Ring("polygon",0,0,b,0,b,d,w,d,w,h,a,h,a,c,0,c);
                if(shape==4)Ring("polygon",0,0,a,0,a,c,b,c,b,0,w,0,w,h,b,h,b,d,a,d,a,h,0,h);
                if(shape==5)Ring("polygon",0,0,w,0,w,h,b,h,b,c,b-1,c,b-1,h-1,a+1,h-1,a+1,c,a,c,a,h,0,h);
                if(shape==2 || shape==3)
                {
                    Row("wall",a+1,1,a+1,d);
                    Row("column",b-1,2,.6,.4);
                }
                else
                {
                    Row("wall",2,1,2,h-1);
                    Row("column",w-2,1.5,.5,.5);
                }
            }
            else if(k==3)
            {
                Family="skew";Shape=index%2==0?"ridge":"valley";
                double peak=Pick(8,Holdout?34:20)*(index%2==0?1:-1);
                Ring("polygon",0,0,w,0,w,h,b,h+peak,a,h+peak*.5,0,h);
                Row("wall",2,1,2,6);Row("wall",2,4,b,4);
                Row("column",b,6,.6,.4);
            }
            else if(k<=6)
            {
                Family="openings";Shape=k==5?"shafts":"courtyard";
                if(k==5)Ring("polygon",0,0,a,0,a,1.4,b,1.4,b,0,w,0,w,h,0,h);
                else Ring("polygon",0,0,w,0,w,h,b,h,b,h-1,a,h-1,a,h,0,h);
                Shaft(2.5,2.5,Pick(10,21),Pick(12,22));
                Shaft(w-5,2.5,Pick(12,23),Pick(12,22));
                if(k==6)Shaft(5.5,5.4,w-11,h-7.5);
                else Shaft(3,h-4,Pick(14,26),Pick(12,25));
                if(Holdout)Shaft(w-4,h-4,1.4,1.8);
                Row("wall",1,2,1,h-1);Row("wall",w-1,2,w-1,h-1);
                Row("column",w*.5,3,.6,.6);
            }
            else if(k==7)
            {
                Family="supports";Shape="offset-grid";
                Ring("polygon",0,0,w,0,w,h,0,h);
                for(int i=0;i<4;i++)for(int j=0;j<3;j++)
                {
                    if(rng.Next(6)==0)continue;
                    Row("column",2+i*(w-4)/3+Pick(-6,6),2+j*(h-4)/2+Pick(-5,5),Pick(4,9),Pick(4,8));
                }
                Row("wall",1,3.4,w-1,3.4);Row("wall",4,3.4,4,h-1);
                if(Holdout)Row("wall",w-4,1,w-4,h-1);
            }
            else if(k==8)
            {
                Family="supports";Shape="footprints";
                w=Pick(122,146);h=Pick(99,128);
                Step=.38;
                Ring("contour",0,0,w,0,w,h,0,h);
                Row("wall-face",1,1,3,6,3,.4);Row("wall-face",2,5,1,5,8,.4);
                Row("column-face",3,2,1.4,.4,.4,0);
                Row("pier-face",4,w-3.5,5,Pick(9,14),.4,Pick(30,Holdout?810:420));
                Row("column-face",5,8,8,.4,.4,0);
                if(index%2==0)Row("wall-face",6,1,8,5,8,.4);
                lines.Add("cross-field");
            }
            else
            {
                Family="combined";Shape=Holdout?"offset-wings":"split-core";
                double r=Pick(6,15);
                Ring("polygon",0,0,a,0,a,2,b,2,b,0,w,0,w,h,b,h+r,b,h-3,a,h-3,a,h-.8,0,h-.8);
                Shaft(1.2,4,1.6,2.2);Shaft(w-3.2,4,1.6,2.2);
                if(Holdout)Shaft(a+.6,4,b-a-1.2,1.8);
                Row("wall",1,7,w-1,7);Row("wall",a,3,a,7);Row("wall",b,3,b,7);
                Row("column",2,1.5,.6,.6);Row("column",w-2,1.5,.6,.6);
                Row("column",w-2,h-2,.4,.8);
            }
            Text="# Smart Mesher benchmark v1 / seed "+seed+" / case "+Key+" / "+Shape+" / metres\n"+
                string.Join("\n",lines)+"\n";
        }
    }
}

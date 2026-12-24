using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        sealed partial class Transfer
        {
            public bool Pressure;
            // Nodal forces are the dual of the original Q4 pressure basis.
            // Recover p from M p = f, then integrate N_target * p in source cells.
            static double[] Recover(int[][] cells,double[][] mass,double[] f)
            {
                int n=f.Length;
                var diag=new double[n];var r=(double[])f.Clone();
                var d=new double[n];var y=new double[n];var x=new double[n];
                for(int k=0;k<cells.Length;k++)
                    for(int i=0;i<4;i++)diag[cells[k][i]]+=mass[k][5*i];
                double norm=0;
                for(int j=0;j<n;j++)
                {
                    if(diag[j]==0){Plan.Check(f[j]==0,"Load outside pressure field.");continue;}
                    d[j]=r[j]/diag[j];norm+=r[j]*d[j];
                }
                if(norm==0)return x;
                double start=norm;
                for(int it=0;it<160;it++)
                {
                    Array.Clear(y,0,n);
                    for(int k=0;k<cells.Length;k++)
                    {
                        var q=cells[k];var m=mass[k];
                        for(int i=0;i<4;i++)
                            for(int j=0;j<4;j++)y[q[i]]+=m[4*i+j]*d[q[j]];
                    }
                    double denom=0;
                    for(int j=0;j<n;j++)denom+=d[j]*y[j];
                    Plan.Check(denom>0 && !double.IsInfinity(denom),"Pressure matrix is singular.");
                    double alpha=norm/denom,next=0;
                    for(int j=0;j<n;j++)if(diag[j]>0)
                    {
                        x[j]+=alpha*d[j];r[j]-=alpha*y[j];
                        next+=r[j]*r[j]/diag[j];
                    }
                    if(next<start*1e-26)return x;
                    for(int j=0;j<n;j++)if(diag[j]>0)d[j]=r[j]/diag[j]+(next/norm)*d[j];
                    norm=next;
                }
                throw new InvalidDataException("Pressure recovery did not converge.");
            }

            // Gauss-Legendre on [0,1]^2. Use 2x2 for the consistent mass
            // and 8x8 for the nonmatching target basis.
            static void Integrate(V[] p,int[] q,bool fine,Action<V,double[],double> add)
            {
                double[] x=fine?new[]{.1834346424956498,.5255324099163290,.7966664774136267,.9602898564975363}:new[]{1/Math.Sqrt(3)};
                double[] w=fine?new[]{.3626837833783620,.3137066458778873,.2223810344533745,.1012285362903763}:new[]{1.0};
                V a=p[q[0]],b=p[q[1]]-a,c=p[q[3]]-a,d=p[q[2]]-a-b-c;
                var shape=new double[4];
                for(int i=0;i<2*x.Length;i++)for(int j=0;j<2*x.Length;j++)
                {
                    double u=.5*(1+(i%2==0?1:-1)*x[i/2]),v=.5*(1+(j%2==0?1:-1)*x[j/2]);
                    double det=Cross(b+d*v,c+d*u);
                    Plan.Check(det>0,"Invalid source pressure cell.");
                    shape[0]=(1-u)*(1-v);shape[1]=u*(1-v);shape[2]=u*v;shape[3]=(1-u)*v;
                    add(a+b*u+c*v+d*(u*v),shape,det*w[i/2]*w[j/2]*.25);
                }
            }

            void Remap(string dir,Index tree,Paving job,V[] uv,Deck result)
            {
                var cells=original.Plates.Where(q=>q[0]==property).Select(q=>q.Skip(1).ToArray()).ToArray();
                var mass=new double[cells.Length][];
                for(int k=0;k<cells.Length;k++)
                {
                    var m=mass[k]=new double[16];
                    Integrate(originalUV,cells[k],false,(pt,h,w)=>{
                        for(int i=0;i<4;i++)for(int j=0;j<4;j++)m[i*4+j]+=w*h[i]*h[j];
                    });
                }
                int[] cases=original.Cases.Keys.ToArray();
                var field=new List<double[]>();var forces=new List<double[]>();
                using(var sw=new StreamWriter(Path.Combine(dir,"source-pressure.csv")))
                {
                    sw.WriteLine("case,source_node,pressure_tf_m2");
                    foreach(int lc in cases)
                    {
                        var f=new double[originalUV.Length];
                        foreach(var pair in original.Cases[lc])if(original.Owner[pair.Key]==property)f[pair.Key]=pair.Value;
                        if(Removed!=null)for(int i=0;i<f.Length;i++)f[i]-=Removed[lc][i];
                        var pressure=Recover(cells,mass,f);
                        for(int i=0;i<f.Length;i++)if(original.Owner[i]==property)sw.WriteLine(Line(lc,i+1,pressure[i]));
                        field.Add(pressure);forces.Add(new double[uv.Length]);
                    }
                }
                var candidates=new List<int>();
                foreach(var q in cells)
                    Integrate(originalUV,q,true,(pt,h,w)=>{
                        var shares=Project(pt,tree,job,uv,candidates);
                        for(int j=0;j<cases.Length;j++)
                        {
                            double value=0;
                            for(int i=0;i<4;i++)value+=field[j][q[i]]*h[i];
                            foreach(var s in shares)forces[j][s.Id]+=s.Factor*value*w;
                        }
                    });
                using(var sw=new StreamWriter(Path.Combine(dir,"pressure-loads.csv")))
                {
                    sw.WriteLine(FrozenContacts?"case,node,previous_tf,combined_tf,change_tf":"case,node,point_tf,pressure_tf,change_tf");
                    for(int j=0;j<cases.Length;j++)
                    {
                        var dst=result.Cases[cases[j]];
                        for(int i=0;i<uv.Length;i++)
                        {
                            double point;dst.TryGetValue(i,out point);
                            double value=forces[j][i]+(Applied==null?0:Applied[cases[j]][i]);
                            Plan.Check(!double.IsNaN(value) && !double.IsInfinity(value),"Invalid recovered force.");
                            sw.WriteLine(Line(cases[j],i+1,point,value,value-point));
                            if(value==0)dst.Remove(i);else dst[i]=value;
                        }
                    }
                }
            }
        }
    }
}

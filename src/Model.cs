using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ScadLira
{
    internal enum Dialect { Scad, Lira }

    internal static class Numbers
    {
        public static string F(double value)
        {
            if (double.IsInfinity(value) || double.IsNaN(value)) throw new InvalidDataException("Numeric overflow.");
            return value == 0 ? "0" : value.ToString("R", CultureInfo.InvariantCulture);
        }

        public static int I(string s)
        {
            int v;
            if (!int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v) || v > 10000000)
                throw new InvalidDataException("Expected a non-negative integer up to 10000000, got " + s);
            return v;
        }

        public static double D(string s)
        {
            double v;
            if (!double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v)
                || double.IsNaN(v) || double.IsInfinity(v) || Math.Abs(v) > 1e30)
                throw new InvalidDataException("Invalid or excessive numeric value " + s);
            return v;
        }

        public static string Words(IEnumerable<double> values) { return string.Join(" ", values.Select(F)); }
        public static void Require(bool ok, string error) { if (!ok) throw new InvalidDataException(error); }
        public static bool Near(double a, double b)
        {
            return Math.Abs(a - b) <= 1e-9 + 1e-10 * Math.Max(Math.Abs(a), Math.Abs(b));
        }
    }

    internal class Element
    {
        public int Type, Property;
        public int[] Nodes;
        public string Key { get { return Type + " " + Property + " " + string.Join(" ", Nodes); } }
    }

    internal class PropertySet
    {
        public string Type;  // GEI, S0 or SPRING
        public double[] Values;
        public double? Density, Nu;
        public double Area { get { return Values[1] * Values[2] / 10000.0; } }
    }

    internal class Load
    {
        public int Case, Kind, Dir, Target;
        public double Value;
        public string Key { get { return Case + "/" + Kind + "/" + Dir + "/" + Target; } }
    }

    internal class Model
    {
        public string Title = "Model";
        public int Scheme;
        public readonly List<double[]> Nodes = new List<double[]>();
        public readonly List<Element> Elements = new List<Element>();
        public readonly SortedDictionary<int,PropertySet> Properties = new SortedDictionary<int,PropertySet>();
        public readonly SortedDictionary<int,string> Cases = new SortedDictionary<int,string>();
        public readonly SortedDictionary<int,SortedSet<int>> Supports = new SortedDictionary<int,SortedSet<int>>();
        public readonly List<Load> Loads = new List<Load>();
        public readonly List<string> Notes = new List<string>();
        public void Warn(string message) { if (!Notes.Contains(message)) Notes.Add(message); }

        public void Validate()
        {
            Numbers.Require(Scheme == 5, "Only spatial schemes with scheme code 5 are supported.");
            Numbers.Require(Nodes.Count > 0 && Elements.Count > 0, "Both nodes and elements are required.");
            foreach (var e in Elements)
            {
                Numbers.Require(e.Nodes.All(n => n > 0 && n <= Nodes.Count) && e.Nodes.Distinct().Count() == e.Nodes.Length,
                    "Unknown or repeated node in element " + e.Key);
                var propertyType = e.Type == 51 ? "SPRING" : e.Type == 10 ? "S0" : "GEI";
                Numbers.Require(Properties.ContainsKey(e.Property) && Properties[e.Property].Type == propertyType,
                    "Missing or incompatible stiffness #" + e.Property + " in " + e.Key);
                if (e.Type != 51) Geometry.Measure(this, e);
            }
            foreach (var p in Properties)
            {
                var a = p.Value;
                if (a.Type == "S0") Numbers.Require(a.Values.All(v => v > 0), "Non-positive rectangular section.");
                if (a.Type == "GEI") Numbers.Require(a.Values[0] > 0 && a.Values[1] > -1 && a.Values[1] < .5 &&
                    a.Values[2] > 0, "Invalid plate E, Poisson ratio or thickness.");
                if (a.Density.HasValue) Numbers.Require(a.Density.Value >= 0, "Negative density.");
                if (a.Nu.HasValue) Numbers.Require(a.Nu.Value > -1 && a.Nu.Value < .5, "Invalid Poisson ratio.");
            }
            foreach (var p in Supports)
                Numbers.Require(p.Key > 0 && p.Key <= Nodes.Count && p.Value.All(v => v >= 1 && v <= 6),
                    "Invalid restraint on node " + p.Key);
            Numbers.Require(Cases.Count <= 10000 && !Cases.Keys.Where((id, i) => id != i+1).Any(),
                "Load cases must be numbered consecutively from 1, without gaps.");
            foreach (var l in Loads)
            {
                Numbers.Require(Cases.ContainsKey(l.Case) && l.Dir >= 1 && l.Dir <= 6,
                    "Unknown case or invalid load direction " + l.Key);
                Numbers.Require(l.Kind == 0 || l.Kind == 6 || l.Kind == 16, "Unsupported load type " + l.Kind);
                Numbers.Require(l.Target > 0 && l.Target <= (l.Kind == 0 ? Nodes.Count : Elements.Count),
                    "Invalid load target " + l.Key);
                if (l.Kind != 0)
                {
                    var e = Elements[l.Target-1];
                    Numbers.Require(e.Type != 51 && l.Dir <= 3, "Unsupported element load " + l.Key);
                    if (l.Kind == 6) Warn("Local uniform loads are checked in their own axes. Global totals exclude them.");
                }
            }
            if (Loads.Count == 0) Warn("No explicit load applications found. No load match can be established.");
        }
    }

    internal static class Geometry
    {
        public static double[] Sub(double[] a, double[] b) { return new[] {a[0]-b[0], a[1]-b[1], a[2]-b[2]}; }
        public static double[] Cross(double[] a, double[] b)
        {
            return new[] {a[1]*b[2]-a[2]*b[1], a[2]*b[0]-a[0]*b[2], a[0]*b[1]-a[1]*b[0]};
        }
        static double Dot(double[] a, double[] b) { return a[0]*b[0]+a[1]*b[1]+a[2]*b[2]; }
        static double Length(double[] a) { return Math.Sqrt(Dot(a,a)); }
        // Return integrated area/length and the centroid in global coordinates.
        public static double[] Measure(Model m, Element e)
        {
            var p = e.Nodes.Select(id => m.Nodes[id-1]).ToArray();
            if (p.Length == 2)
            {
                double d = Length(Sub(p[0],p[1]));
                Numbers.Require(d > 0, "Zero length bar.");
                return new[] {d, (p[0][0]+p[1][0])/2, (p[0][1]+p[1][1])/2, (p[0][2]+p[1][2])/2};
            }
            if (p.Length == 4) p = new[] {p[0],p[1],p[3],p[2]};
            double[] n = Cross(Sub(p[1],p[0]),Sub(p[2],p[0]));
            double area = Length(n)/2;
            Numbers.Require(area > 0, "Degenerate shell.");
            if (p.Length == 4)
            {
                Numbers.Require(Math.Abs(Dot(n,Sub(p[3],p[0]))) <= 2e-6 * area,
                    "Warped shell. Planar geometry is required for uniform load integration.");
                for (int i=0;i<4;i++)
                    Numbers.Require(Dot(n,Cross(Sub(p[(i+1)%4],p[i]),Sub(p[(i+3)%4],p[i]))) > 0,
                        "Concave or crossed shell. Expected solver node order A B D C.");
            }
            double second = p.Length == 4 ? Length(Cross(Sub(p[2],p[0]),Sub(p[3],p[0])))/2 : 0;
            var result = new double[] {area+second,0,0,0};
            for (int i=0;i<3;i++)
                result[i+1] = (area*(p[0][i]+p[1][i]+p[2][i]) + second*(p[0][i]+p[2][i]+p[p.Length-1][i]))/(3*result[0]);
            return result;
        }
    }
}

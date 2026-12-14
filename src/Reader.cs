using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;

namespace ScadLira
{
    internal sealed class Reader
    {
        readonly Model model = new Model();
        readonly Dictionary<int,List<string>> docs = new Dictionary<int,List<string>>();
        readonly bool scad;
        readonly Dictionary<int,double[]> values = new Dictionary<int,double[]>();
        int lastCase, declaredCount;
        bool explicitUnits;
        PropertySet last;
        const int Limit = 2000000;
        public static readonly Encoding Ansi = Encoding.GetEncoding(1251, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        static readonly Regex NamePattern = new Regex(@"(?:^|\s)Name\s*=\s*(""[^""]*""|[^\s:]+)", RegexOptions.IgnoreCase);

        Reader(Dialect dialect) { scad = dialect == Dialect.Scad; }

        public static Model Read(string path, Dialect dialect)
        {
            var info = new FileInfo(path);
            Numbers.Require(info.Extension.Equals(".txt", StringComparison.OrdinalIgnoreCase),
                "Export a text archive (.txt) in the source application first. Native binary files cannot be read as text.");
            Numbers.Require(info.Length > 0 && info.Length <= 128*1024*1024, "Expected a non-empty TXT file up to 128 MiB.");
            return ReadBytes(File.ReadAllBytes(path), dialect);
        }

        internal static Model ReadBytes(byte[] b, Dialect dialect)
        {
            Numbers.Require(!b.Contains((byte)0), "Binary or UTF-16 input. Use a UTF-8 or Windows-1251 text archive.");
            string s;
            try { s = new UTF8Encoding(false,true).GetString(b); }
            catch (DecoderFallbackException) { s = Ansi.GetString(b); }
            return new Reader(dialect).Parse(s.TrimStart('\uFEFF'));
        }

        static string[] Tokens(string s) { return s.Split((char[])null, StringSplitOptions.RemoveEmptyEntries); }
        static void Check(bool ok, string error) { Numbers.Require(ok,error); }
        static int I(string v) { return Numbers.I(v); }
        static double D(string v) { return Numbers.D(v); }
        static string Label(string text)
        {
            text = text.Trim().Trim('"');
            Check(text.Length > 0 && text.Length <= 128 && !Regex.IsMatch(text, @"[;/()""\r\n]"), "Unsupported name " + text);
            return text;
        }

        // Scan documents before interpreting their bodies. Do not ignore unsupported sections.
        void Scan(string text)
        {
            string body = Regex.Replace(text, @"(?m)^[ \t]*\*[^\r\n]*", "");
            int offset=0;
            while (offset < body.Length)
            {
                if (char.IsWhiteSpace(body[offset])) { offset++; continue; }
                Check(body[offset]=='(', "Expected a document at character " + offset);
                int start=body.IndexOf('/',offset);
                Check(start>offset,"Missing document header delimiter.");
                var header=body.Substring(offset+1,start-offset-1).Trim();
                if (header.Contains(";"))
                {
                    Check(scad && Regex.IsMatch(header,@"^0\s*;\s*Version\s*=\s*(21|23|25)(\.\d+)*\s*;?$",RegexOptions.IgnoreCase),
                        "Unsupported header or wrong source format " + header);
                    header="0";
                }
                int doc=I(header);
                Check(doc==0 || doc==1 || doc==3 || doc==4 || doc==5 || doc==6 || doc==7,
                    "Document " + doc + " is outside the supported static profile. Nothing was converted.");
                if (!docs.ContainsKey(doc)) docs[doc]=new List<string>();
                int row=start+1;
                bool quote=false,closed=false;
                for (offset=row;offset<body.Length;offset++)
                {
                    char c=body[offset];
                    if (c=='"') quote=!quote;
                    if (quote) continue;
                    if (c=='(') throw new InvalidDataException("Nested document in section "+doc);
                    if (c!='/' && c!=')') continue;
                    string r=body.Substring(row,offset-row).Trim();
                    if (r.Length>0)
                    {
                        Check(c=='/',"Missing trailing slash in document " + doc);
                        Check(docs[doc].Count<Limit,"Document row limit exceeded.");
                        docs[doc].Add(r);
                    }
                    row=offset+1;
                    if (c==')') { offset++; closed=true;break; }
                }
                Check(closed,"Unterminated document " + doc);
            }
        }

        void Rows(int id, Action<string> action)
        {
            if (!docs.ContainsKey(id)) return;
            int k=0;
            foreach (var row in docs[id])
            {
                k++;
                try { action(row); }
                catch (Exception ex) { throw new InvalidDataException("Document " + id + ", record " + k + ". " + ex.Message,ex); }
            }
        }

        void Info(string row)
        {
            int k=row.IndexOf(';');
            Check(k>0, "Invalid header row.");
            int id=I(row.Substring(0,k).Trim());
            string value=row.Substring(k+1).Trim();
            switch (id)
            {
                case 1: model.Title=Label(value); break;
                case 2: Check(model.Scheme==0,"Duplicate scheme."); model.Scheme=I(value);break;
                case 5:
                    Check(!scad, "Unsupported SCAD header field 5.");
                    declaredCount=I(value); Check(declaredCount<=10000,"Excessive load case count.");break;
                case 33:
                    var units=Tokens(value);
                    Check(units.Length==8 && D(units[1])==1 && D(units[3])==100 && D(units[5])==1 && D(units[7])==1,
                        "Export in metres, centimetres for sections, tonne-force and degrees Celsius.");
                    string symbols=string.Join(" ",new[]{units[0],units[2],units[4]}).ToUpperInvariant()
                        .Replace("ТС","TF").Replace('М','M').Replace('С','C').Replace('Т','T');
                    Check(symbols=="M CM T" || symbols=="M CM TF",
                        "Unsupported unit labels. Export with m, cm and tf.");
                    explicitUnits=true;
                    break;
                case 39:
                    Check(!scad, "Unexpected load names in SCAD header.");
                    foreach (var t in value.Split(';'))
                    {
                        if (t.Trim().Length==0) continue;
                        int pos=t.IndexOf(':');
                        Check(pos>0,"Invalid case name entry.");
                        int number=I(t.Substring(0,pos).Trim());
                        model.Cases.Add(number,Label(t.Substring(pos+1)));
                    }
                    break;
                case 28: case 50: case 51: case 52: case 53: case 54: case 55:
                    Check(!scad,"Unexpected SCAD header option "+id);
                    model.Warn("LIRA display and solver options in header fields 28 and 50-55 are not transferred.");
                    break;
                default: throw new InvalidDataException("Unsupported header field "+id);
            }
        }

        static IEnumerable<int> Ids(string text)
        {
            string s=Regex.Replace(text.Trim(),@"(?<=\d)\s*-\s*(?=\d)","-");
            var list=Tokens(s);Check(list.Length>0,"Empty target list.");
            int n=0;
            foreach (string token in list)
            {
                var parts=token.Split('-');
                int a=I(parts[0]),b=I(parts[parts.Length-1]);
                Check(parts.Length<=2 && a>0 && a<=b && b-a<Limit,"Invalid range " + token);
                for (int j=a;j<=b;j++)
                {
                    Check(++n<=Limit,"Too many targets.");
                    yield return j;
                }
            }
        }

        void Properties(string row)
        {
            var names=NamePattern.Match(row);
            if (names.Success) { model.Warn("Non-structural stiffness labels omitted.");row=NamePattern.Replace(row," "); }
            var v=Tokens(row);
            Check(v.Length>=3,"Incomplete stiffness.");
            int id=I(v[0]); string mode=v[1].ToUpperInvariant();int next;
            if (id==0)
            {
                Check(!scad && last!=null,"Unexpected stiffness continuation."); next=1;
            }
            else
            {
                last=new PropertySet();model.Properties.Add(id,last);
                if (mode=="GEI" || mode=="GE" || mode=="S0")
                {
                    Check(v.Length>=5,"Missing stiffness parameters.");
                    last.Type=mode=="S0" ? "S0" : "GEI";
                    last.Values=v.Skip(2).Take(3).Select(D).ToArray();
                    next=5;
                }
                else
                {
                    Check(!scad || mode=="SPRING","Unsupported section " + mode);
                    if (!scad) Check(v.Length==7,"Only 6-axis springs or GEI/S0 sections are supported.");
                    next=scad?8:7;
                    Check(v.Length>=next,"Six spring coefficients are required.");
                    last.Type="SPRING"; last.Values=v.Skip(next-6).Take(6).Select(D).ToArray();
                    Check(last.Values.All(q=>q>=0) && last.Values.Any(q=>q>0),"Invalid spring.");
                }
            }
            for (;next<v.Length;next+=2)
            {
                Check(next+1<v.Length,"Incomplete property option.");
                string opt=v[next].ToUpperInvariant();double val=D(v[next+1]);
                if (opt=="TYPE" && last.Type=="SPRING" && val==51) continue;
                if (opt=="RO" && last.Type!="SPRING" && !last.Density.HasValue)
                    last.Density=(!scad && last.Type=="S0") ? val / last.Area : val;
                else if ((opt=="MU" || opt=="NU") && last.Type=="S0" && !last.Nu.HasValue) last.Nu=val;
                else throw new InvalidDataException("Unsupported or duplicate stiffness option " + opt);
            }
        }

        void Support(string row)
        {
            string dirs,targets;
            if (scad)
            {
                var s=row.Split(':');Check(s.Length==2,"Expected a SCAD restraint list.");
                dirs=Regex.Replace(s[0],@"(?i)\s+Type\s*=\s*0\s*$","");targets=s[1];
            }
            else
            {
                var a=Tokens(row); Check(a.Length>1,"Missing restraint directions.");
                targets=a[0];dirs=string.Join(" ",a.Skip(1));
            }
            var d=Ids(dirs).ToArray();Check(d.Length<=6 && d.All(x=>x<=6),"Unsupported DOF.");
            foreach (int i in Ids(targets))
            {
                if (!model.Supports.ContainsKey(i)) model.Supports[i]=new SortedSet<int>();
                model.Supports[i].UnionWith(d);
            }
        }

        void GeometryRows(int id, Action<double[]> append)
        {
            var rows=new List<double[]>();
            Rows(id,delegate(string row) {
                if (NamePattern.IsMatch(row)) {model.Warn("Node and element labels omitted.");row=NamePattern.Replace(row," ");}
                if (Regex.IsMatch(row,@"^[rR]\s"))
                {
                    var r=row.Split(':');var a=Tokens(r[0]);
                    Check(r.Length==2 && (a.Length==2 || a.Length==3),"Unsupported repetition.");
                    int count=I(a[1]),repeat=a.Length==3?I(a[2]):1;
                    var delta=Tokens(r[1]).Select(D).ToArray();
                    Check(count>0 && count<=rows.Count && repeat>0 && rows.Count+(long)count*repeat<=Limit,"Bad repetition count.");
                    for (int j=0;j<count*repeat;j++)
                    {
                        var v=(double[])rows[rows.Count-count].Clone();
                        Check(delta.Length<=v.Length,"Excess repetition increments.");
                        for (int k=0;k<delta.Length;k++) v[k]+=delta[k];
                        append(v);rows.Add(v);
                    }
                }
                else
                {
                    var v=Tokens(row).Select(D).ToArray();
                    if (id==4 && v.Length<3) Array.Resize(ref v,3);
                    Check(rows.Count<Limit,"Expanded row limit exceeded.");append(v);rows.Add(v);
                }
            });
        }

        void CaseOrValue(string row)
        {
            if (scad)
            {
                Match name=NamePattern.Match(row);
                string body=Regex.Replace(NamePattern.Replace(row," "),@"(?i)\s+Type\s*=\s*0(?=\s|$)"," ");
                int id=I(body.Trim());
                model.Cases.Add(id,name.Success ? Label(name.Groups[1].Value) : "Case "+id);
            }
            else
            {
                var fields=Tokens(row);
                Check(fields.Length>=2 && fields.Length<=5,"Expected a scalar force reference.");
                var a=fields.Skip(1).Select(D).ToArray();
                Check(a.Skip(1).All(q=>q==0),"Unsupported additional load parameters.");
                int id=I(fields[0]);Check(id>0,"Zero load reference.");values.Add(id,a);
            }
        }

        void Bind(string row)
        {
            int kind,dir;string targets;double value;
            if (scad)
            {
                var s=row.Split(':');Check(s.Length==2,"Expected a SCAD load and target list.");
                var match=Regex.Match(s[0],@"(?i)\s+Load\s*=\s*(\d+)\s*$");
                if (match.Success) lastCase=I(match.Groups[1].Value);
                var a=Tokens(match.Success ? s[0].Substring(0,match.Index) : s[0]);
                Check(a.Length==3 && lastCase>0,"Explicit first case and one magnitude required.");
                kind=I(a[0]);dir=I(a[1]);value=D(a[2]);targets=s[1];
                Check(model.Cases.ContainsKey(lastCase),"Undeclared SCAD case "+lastCase);
            }
            else
            {
                var a=Tokens(row); Check(a.Length==5,"Expected target / type / direction / value ID / case ID.");
                targets=a[0];kind=I(a[1]);dir=I(a[2]);int id=I(a[3]);lastCase=I(a[4]);
                Check(values.ContainsKey(id),"Unknown load value ID "+id);
                value=values[id][0];
                Check(lastCase>0 && lastCase<=10000 && (declaredCount==0 || lastCase<=declaredCount),"Invalid case number.");
                if (!model.Cases.ContainsKey(lastCase)) model.Cases.Add(lastCase,"Case "+lastCase);
            }
            foreach (var n in Ids(targets))
            {
                Check(model.Loads.Count<Limit,"Too many expanded loads.");
                model.Loads.Add(new Load {Case=lastCase,Kind=kind,Dir=dir,Target=n,Value=value});
            }
        }

        Model Parse(string text)
        {
            Scan(text);
            Rows(0,Info);
            if (!explicitUnits) model.Warn("No explicit unit record. Assumed m, cm for bar sections and tf.");
            if (docs.ContainsKey(7) && !docs.ContainsKey(6))
                throw new InvalidDataException("Load definitions require both documents 6 and 7.");
            GeometryRows(4,v=>{Check(v.Length==3,"Expected XYZ coordinates.");model.Nodes.Add(v);});
            GeometryRows(1,v=>{
                Check(v.Length>=3 && v.All(q=>q>0 && q<=10000000 && q==Math.Floor(q)),"Invalid element record.");
                int type=(int)v[0];int count=0;
                if (type==(scad?51:56)) {type=51;count=1;}
                else if (type==10) count=2;
                else if (type==42) count=3;
                else if (type==44 || type==41) count=4;
                Check(count>0 && count+2==v.Length,"Unsupported FE type or node count for FE "+type);
                model.Elements.Add(new Element {Type=type, Property=(int)v[1], Nodes=v.Skip(2).Select(q=>(int)q).ToArray()});
            });
            Rows(3,Properties);Rows(5,Support);
            Rows(scad?6:7,CaseOrValue);Rows(scad?7:6,Bind);
            if (!scad && declaredCount>0)
            {
                Check(model.Cases.Keys.All(k=>k<=declaredCount),"Case metadata exceeds declared count.");
                for (int i=1;i<=declaredCount;i++) if (!model.Cases.ContainsKey(i)) model.Cases.Add(i,"Case "+i);
            }
            model.Validate();
            return model;
        }
    }
}

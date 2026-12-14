using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace SmartMesher
{
    // GUI only. Solver files, command-line output, scripts and report schemas stay invariant.
    internal static class Ui
    {
        public static bool Russian;
        internal static string Settings=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SCAD LIRA Toolbox","Smart Mesher","language.txt");
        static readonly Dictionary<string,string> translations=LoadTable();

        static Dictionary<string,string> LoadTable()
        {
            var result=new Dictionary<string,string>();
            using(var file=Assembly.GetExecutingAssembly().GetManifestResourceStream("ru.tsv"))
            using(var reader=new StreamReader(file))
            {
                string line;
                while((line=reader.ReadLine())!=null)
                {
                    if(line.Length==0 || line.StartsWith("# "))continue;
                    var pair=line.Replace("\\n","\r\n").Split('\t');
                    if(pair.Length!=2 || pair[1]=="")throw new InvalidDataException("Invalid language entry "+line);
                    result.Add(pair[0],pair[1]);
                }
            }
            return result;
        }
        public static void Load()
        {
            Russian=CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ru";
            try
            {
                if(!File.Exists(Settings))return;
                string code=File.ReadAllText(Settings).Trim();
                if(code=="en" || code=="ru")Russian=code=="ru";
            }
            catch(IOException){}
            catch(UnauthorizedAccessException){}
        }
        public static void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Settings));
            File.WriteAllText(Settings,Russian?"ru":"en");
        }
        public static string T(string key)
        {
            string value;
            return Russian && translations.TryGetValue(key,out value)?value:key;
        }
        public static string F(string key,params object[] args)
        {
            return string.Format(Russian?CultureInfo.GetCultureInfo("ru-RU"):CultureInfo.InvariantCulture,T(key),args);
        }
        public static string Diagnostic(string text)
        {
            if(!Russian)return text;
            string result;
            if(translations.TryGetValue(text,out result))return result;
            var line=Regex.Match(text,@"^Line (\d+) \| (.*)$");
            if(line.Success)return F("Line {0}",line.Groups[1].Value)+"   /   "+Diagnostic(line.Groups[2].Value);
            foreach(string prefix in new[]{"Invalid or excessive numeric value ","Unknown keyword ","Missing result file ",
                "Force or moment imbalance in case ","Force or moment imbalance on level or tier ","Solver TXT mismatch for "})
                if(text.StartsWith(prefix,StringComparison.Ordinal))return T(prefix.TrimEnd())+" "+text.Substring(prefix.Length);
            var number=Regex.Match(text,@"\b[0-9]+\b");
            if(number.Success)
            {
                string key=text.Remove(number.Index,number.Length).Insert(number.Index,"{0}");
                if(translations.ContainsKey(key))return F(key,number.Value);
            }
            if(text.StartsWith("Grid exceeds 120,000"))return T("Grid exceeds 120,000 candidate cells.");
            if(text.StartsWith("Stations only "))return T("Check guide spacing.")+"\r\n"+text;
            return T("Technical details")+"\r\n"+text;
        }
        public static void Error(IWin32Window owner,Exception e,string title)
        {
            MessageBox.Show(owner,Diagnostic(e.Message),T(title),MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
    }
}

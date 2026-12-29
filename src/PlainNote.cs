using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace QuickLook.Plugin.PureRef
{
    // Bounded plain-text fallback for non-XML notes. Never resolve a URI.
    internal sealed class PlainNote
    {
        internal string Text, Color;
        internal double Size;
        static readonly Regex FontSize = new Regex(@"font-size:\s*([0-9.]{1,16})(px|pt)",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(80));
        internal static PlainNote Read(string source,string color,LoadBudget budget)
        {
            if(source.Length>budget.Limits.MaxChars)throw new FieldLimitException();
            string text=Extract(source,budget);
            int lines=1;
            for(int i=0;i<text.Length;i++)if(text[i]=='\n'||text[i]=='\r')lines++;
            if(!budget.Text(source.Length,lines))throw new FieldLimitException();
            double size=22;
            try
            {
                var match=FontSize.Match(source);
                double parsed;
                if(match.Success && double.TryParse(match.Groups[1].Value,NumberStyles.Float,CultureInfo.InvariantCulture,out parsed))
                    size=parsed*(match.Groups[2].Value.Equals("pt",StringComparison.OrdinalIgnoreCase)?96.0/72:1);
            }
            catch(RegexMatchTimeoutException){throw new FieldLimitException();}
            return new PlainNote {Text=text,Size=Math.Max(4,Math.Min(512,size)),Color=color};
        }
        static string Extract(string html,LoadBudget budget)
        {
            int body=html.IndexOf("<body",StringComparison.OrdinalIgnoreCase);
            int i=body<0?0:body;
            var output=new StringBuilder(Math.Min(html.Length,4096));
            while(i<html.Length)
            {
                if((i&511)==0)budget.Check();
                if(html[i]!='<'){ output.Append(html[i++]);continue; }
                if(i+4<=html.Length && string.CompareOrdinal(html,i,"<!--",0,4)==0)
                {
                    int end=html.IndexOf("-->",i+4,StringComparison.Ordinal);
                    if(end<0)break;
                    i=end+3;
                    continue;
                }
                bool closing=i+1<html.Length && html[i+1]=='/';
                int p=i+(closing?2:1),start=p;
                while(p<html.Length && p-start<=32 && char.IsLetterOrDigit(html[p]))p++;
                if(p==start || p>=html.Length || p-start>32 ||
                    !(char.IsWhiteSpace(html[p]) || html[p]=='>' || html[p]=='/'))
                {output.Append(html[i++]);continue;}
                string tag=html.Substring(start,p-start).ToLowerInvariant();
                int finish=EndTag(html,p);
                if(finish<0){output.Append(html,i,html.Length-i);break;}
                switch(tag)
                {
                    case "script": case "style": case "head": case "iframe": case "object":
                        if(!closing && html[finish-1]!='/')
                        {
                            int stop=html.IndexOf("</"+tag,finish+1,StringComparison.OrdinalIgnoreCase);
                            if(stop<0)return WebUtility.HtmlDecode(output.ToString()).Trim();
                            finish=html.IndexOf('>',stop);
                            if(finish<0)return WebUtility.HtmlDecode(output.ToString()).Trim();
                        }
                        break;
                    case "body":
                        if(closing)return WebUtility.HtmlDecode(output.ToString()).Trim();
                        break;
                    case "br": output.Append('\n');break;
                    case "p": case "div": case "li": case "tr": if(closing)output.Append('\n');break;
                    case "img":case "link":case "meta":case "html":case "span":case "b":case "i":
                    case "a":case "strong":case "em":case "u":case "s":case "font":case "small":
                    case "sub":case "sup":case "table":case "td":case "pre":case "ul":case "ol": break;
                    default: output.Append(html,i,finish-i+1);break;
                }
                i=finish+1;
            }
            return WebUtility.HtmlDecode(output.ToString()).Trim();
        }
        static int EndTag(string s,int offset)
        {
            char quote='\0';
            for(int j=offset;j<s.Length;j++)
            {
                char c=s[j];
                if(quote!='\0'){ if(c==quote)quote='\0'; }
                else if(c=='\'' || c=='"')quote=c;
                else if(c=='>')return j;
            }
            return -1;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Xml;

namespace QuickLook.Plugin.PureRef
{
    internal static partial class RichNote
    {
        internal static readonly Color DefaultPanel=Color.FromRgb(18,18,18);
        static readonly Color DefaultText=Color.FromRgb(224,224,224);
        internal static bool VisibleColor(string value)
        {
            return ((SolidColorBrush)ColorBrush(value,Colors.Transparent)).Color.A>0;
        }
        sealed class Style
        {
            public string Font = "Open Sans";
            public TextAlignment Alignment;
            public double Size = 22;
            public Brush Foreground = Brushes.White, Highlight;
            public bool Bold, Light, Italic, Underline, Strike;
            public Style Copy() { return (Style)MemberwiseClone(); }
        }
        sealed class Run { public int Start, Length; public Style Style; }
        internal static Brush ColorBrush(object raw, Color fallback)
        {
            string color = raw as string;
            if(color!=null && color.Length<64 && color.StartsWith("rgb",StringComparison.OrdinalIgnoreCase))
            {
                var m=Regex.Match(color,@"^rgba?\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})(?:\s*,\s*([\d.]+))?\s*\)$",RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(50));
                byte r,g,b;double a=1;
                if(m.Success && byte.TryParse(m.Groups[1].Value,out r) && byte.TryParse(m.Groups[2].Value,out g) &&
                    byte.TryParse(m.Groups[3].Value,out b) && (!m.Groups[4].Success || double.TryParse(m.Groups[4].Value,
                    NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out a)) && a>=0 && a<=1)
                    return new SolidColorBrush(Color.FromArgb((byte)Math.Round(a*255),r,g,b));
            }
            if (!string.IsNullOrWhiteSpace(color) && color.Length < 64 && (color.StartsWith("#",StringComparison.Ordinal) || Regex.IsMatch(color,"^[A-Za-z]{1,48}$",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(50))))
                try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); } catch (FormatException) { } catch (NotSupportedException) { }
            return new SolidColorBrush(fallback);
        }
        static void Apply(Style style, XmlElement element)
        {
            string tag = element.LocalName.ToLowerInvariant();
            if (tag == "b" || tag == "strong") style.Bold = true;
            if (tag == "i" || tag == "em") style.Italic = true;
            if (tag == "u") style.Underline = true;
            if (tag == "s" || tag == "strike" || tag == "del") style.Strike = true;
            Align(style,element.GetAttribute("align"));
            foreach (string declaration in element.GetAttribute("style").Split(';'))
            {
                int colon = declaration.IndexOf(':'); if (colon < 0) continue;
                string key = declaration.Substring(0, colon).Trim().ToLowerInvariant(), value = declaration.Substring(colon + 1).Trim();
                if (key=="text-align") Align(style,value);
                else if (key == "font-family" && value.Length < 128 && value.IndexOfAny(new[]{'/','\\',':','#'}) < 0) style.Font = value.Split(',')[0].Trim(' ', '\'', '"');
                else if (key == "font-size")
                {
                    Match m = Regex.Match(value, @"^([\d.]{1,16})(px|pt)?$",RegexOptions.None,TimeSpan.FromMilliseconds(50)); double n;
                    if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out n)) style.Size = Math.Max(4, Math.Min(512, n * (m.Groups[2].Value == "pt" ? 96.0 / 72 : 1)));
                }
                else if (key == "font-weight")
                {
                    int n;int.TryParse(value,out n);
                    style.Bold=value=="bold" || n>=600;
                    style.Light=n>0 && n<=300;
                }
                else if (key == "font-style") style.Italic = value == "italic" || value == "oblique";
                else if (key == "color") style.Foreground = ColorBrush(value, Colors.White);
                else if (key == "background-color") style.Highlight = ColorBrush(value, Colors.Transparent);
                else if (key == "text-decoration") { style.Underline = value.Contains("underline"); style.Strike = value.Contains("line-through"); }
            }
        }
        static void Align(Style s,string value)
        {
            switch(value.ToLowerInvariant())
            {
                case "left":s.Alignment=TextAlignment.Left;break;
                case "center":s.Alignment=TextAlignment.Center;break;
                case "right":s.Alignment=TextAlignment.Right;break;
                case "justify":s.Alignment=TextAlignment.Justify;break;
            }
        }
        sealed class Paragraph
        {
            internal readonly StringBuilder Text=new StringBuilder();
            internal readonly List<Run> Runs=new List<Run>();
            internal Style Style;
            internal FormattedText Layout;
            internal double Height,BaselineShift;
        }
        sealed class Document
        {
            internal readonly List<Paragraph> Blocks=new List<Paragraph>();
            Paragraph current;
            int spans;
            internal void End(){current=null;}
            internal void Append(string text,Style style)
            {
                if(++spans>2048)throw new InvalidDataException(UiText.FormattingLimit);
                if(current==null){current=new Paragraph{Style=style};Blocks.Add(current);}
                if(text.Length==0)return;
                current.Runs.Add(new Run{Start=current.Text.Length,Length=text.Length,Style=style});
                current.Text.Append(text);
            }
        }
        static void Walk(XmlNode node,Style inherited,Document doc,int depth)
        {
            if(depth>64)throw new InvalidDataException(UiText.FormattingLimit);
            if(node is XmlText || node is XmlCDataSection || node is XmlSignificantWhitespace || node is XmlWhitespace)
            {
                // Do not discard a space just because it is the only child of a span.
                if(node is XmlWhitespace && node.ParentNode!=null)
                {
                    var parent=node.ParentNode.LocalName.ToLowerInvariant();
                    if((parent=="body" || parent=="html" || parent=="div") &&
                       (node.PreviousSibling==null || node.NextSibling==null ||
                        node.PreviousSibling.LocalName=="p" || node.NextSibling.LocalName=="p"))return;
                }
                doc.Append(node.Value,inherited);
                return;
            }
            var element=node as XmlElement;if(element==null)return;
            string tag=element.LocalName.ToLowerInvariant();
            if(tag=="script" || tag=="style" || tag=="img" || tag=="iframe" || tag=="head" || tag=="object")return;
            if(tag=="br"){doc.Append("\n",inherited);return;}
            Style style=inherited.Copy();Apply(style,element);
            bool block=tag=="p" || tag=="li" || tag=="div";
            if(block)doc.End();
            if(tag=="p" || tag=="li")doc.Append("",style);
            foreach(XmlNode child in element.ChildNodes)Walk(child,style,doc,depth+1);
            if(block)doc.End();
        }
        static readonly Lazy<FontFamily> OpenSans=new Lazy<FontFamily>(delegate{
            // WPF font resources are private to this assembly, including when
            // the host loads the viewer from its portable plugin directory.
            var root=System.IO.Packaging.PackUriHelper.Create(new Uri("application:///"));
            const string folder="/QuickLook.Plugin.PureRef;component/Fonts/";
            // A console host may load the viewer before WPF registers pack resources.
            if(Application.Current==null)
            {
                try
                {
                    var asset=Application.GetResourceStream(new Uri(root,folder+"OpenSans-Regular.ttf"));
                    if(asset!=null)asset.Stream.Dispose();
                }
                catch(IOException) {}
                catch(InvalidOperationException) {}
            }
            return new FontFamily(root,folder+"#Open Sans, Tahoma, SimSun");
        });
        static FontFamily Family(Style s)
        {
            return s.Font.Equals("Open Sans",StringComparison.OrdinalIgnoreCase)?OpenSans.Value:new FontFamily(s.Font);
        }
        static bool HasCjk(string text,int start,int length)
        {
            for(int i=start;i<start+length;i++)if(text[i]>=0x2e80 && text[i]<=0x9fff)return true;
            return false;
        }
        static double LineBox(Style s,bool cjk)
        {
            // Qt's built-in Open Sans and its CJK fallback have different ascent and descent.
            if(!s.Font.Equals("Open Sans",StringComparison.OrdinalIgnoreCase))return 0;
            return Math.Ceiling(s.Size*(cjk?1.5:2789.0/2048));
        }
        static double Measure(Paragraph p,double wrap,LoadBudget budget)
        {
            string text=p.Text.ToString();
            // WPF does not measure a final empty line unless it has a run.
            if(text.Length==0 || text.EndsWith("\n",StringComparison.Ordinal))text+=" ";
            var style=p.Style;
            var f=new FormattedText(text,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
                new Typeface(Family(style),FontStyles.Normal,FontWeights.Normal,FontStretches.Normal),
                style.Size,style.Foreground,1.0);
            f.Trimming=TextTrimming.None;
            if(wrap>0)f.MaxTextWidth=wrap;
            double line=0;
            foreach(var run in p.Runs)
            {
                if(budget!=null)budget.Check();
                int length=Math.Min(run.Length,text.Length-run.Start);if(length<=0)continue;
                Style s=run.Style;
                bool cjk=HasCjk(text,run.Start,length);
                double box=LineBox(s,cjk);
                line=Math.Max(line,box);
                // Align the WPF fallback's baseline inside the Qt line box.
                if(box>0 && cjk)p.BaselineShift=Math.Max(p.BaselineShift,s.Size/14);
                f.SetFontFamily(Family(s),run.Start,length);
                f.SetFontSize(s.Size,run.Start,length);
                f.SetFontWeight(s.Bold?FontWeights.Bold:s.Light?FontWeights.Light:FontWeights.Normal,run.Start,length);
                f.SetFontStyle(s.Italic?FontStyles.Italic:FontStyles.Normal,run.Start,length);
                f.SetForegroundBrush(s.Foreground,run.Start,length);
                if(s.Underline || s.Strike)
                {
                    var d=new TextDecorationCollection();
                    if(s.Underline)d.Add(TextDecorations.Underline[0]);
                    if(s.Strike)d.Add(TextDecorations.Strikethrough[0]);
                    f.SetTextDecorations(d,run.Start,length);
                }
            }
            if(line==0 && p.Runs.Count==0)line=LineBox(style,false);
            if(line>0 && f.Height>line*1.5)f.LineHeight=line;
            p.Height=Math.Max(line,f.Height);
            p.Layout=f;
            return f.WidthIncludingTrailingWhitespace;
        }
        static Drawing Layout(Document doc,object background,double width,double height,bool compact,LoadBudget budget=null)
        {
            if(!(width>8 && width<=100000))width=-1;
            if(!(height>0 && height<=100000))height=-1;
            double inset=compact?4:16,radius=compact?8:4;
            double wrap=width<0?-1:Math.Max(1,width-inset*2),natural=0,total=0;
            foreach(var p in doc.Blocks)
            {
                if(budget!=null)budget.Check();
                natural=Math.Max(natural,Measure(p,wrap,budget));
                total+=p.Height;
            }
            width=Math.Max(width,natural+2*inset);
            height=Math.Max(height,total+2*inset);
            // The item matrix positions the centre of a note, including fixed-size
            // slack, not the start of the first glyph. Text flows from the top.
            var rect=new Rect(-width*.5,-height*.5,width,height);
            var drawing=new DrawingGroup();
            using(var dc=drawing.Open())
            {
                dc.DrawRoundedRectangle(ColorBrush(background,DefaultPanel),null,rect,radius,radius);
                double y=rect.Top+inset;
                foreach(var p in doc.Blocks)
                {
                    var f=p.Layout;
                    if(p.Style.Alignment!=TextAlignment.Left)
                    {
                        f.MaxTextWidth=Math.Max(1,width-2*inset);
                        f.TextAlignment=p.Style.Alignment;
                    }
                    var origin=new Point(rect.Left+inset,y+(p.Height-f.Height)*.5-p.BaselineShift);
                    if(budget!=null)budget.Check();
                    Highlights(dc,p,origin,budget);
                    if(budget!=null)budget.Check();
                    dc.DrawText(f,origin);
                    y+=p.Height;
                }
            }
            return drawing;
        }
        internal static Drawing Fallback(Item node)
        {
            var doc=new Document();
            doc.Append(node.Note.Text,new Style{Size=node.Note.Size,Foreground=ColorBrush(node.Note.Color,DefaultText)});
            return Layout(doc,node.NoteBackground,node.NoteWidth,node.NoteHeight,node.Compact);
        }
        static string Entity(Match match)
        {
            string raw=match.Value;
            string value=WebUtility.HtmlDecode(raw);
            if(raw==value)return raw;
            var xml=new StringBuilder();
            for(int i=0;i<value.Length;i++)
            {
                int cp=char.ConvertToUtf32(value,i);
                if(cp>65535)i++;
                xml.Append("&#").Append(cp.ToString(CultureInfo.InvariantCulture)).Append(';');
            }
            return xml.ToString();
        }
        public static Drawing Render(string html,object foreground,object background,double width,double height=-1,bool compact=false,Action fallback=null,LoadBudget budget=null)
        {
            var style=new Style{Foreground=ColorBrush(foreground,DefaultText)};
            var doc=new Document();
            Match body=Regex.Match(html,@"<body(?:\s[^>]*)?>[\s\S]*?</body>",RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(75));
            try
            {
                string xml=body.Success?body.Value:"<body>"+html+"</body>";
                xml=Regex.Replace(xml,@"&[A-Za-z][A-Za-z0-9]{1,30};",Entity,RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(75));
                xml=Regex.Replace(xml,@"<br\s*>","<br/>",RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(75));
                var settings=new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=100000};
                var document=new XmlDocument{XmlResolver=null,PreserveWhitespace=true};
                using(var reader=XmlReader.Create(new StringReader(xml),settings))document.Load(reader);
                Walk(document.DocumentElement,style,doc,0);
            }
            catch(XmlException)
            {
                if(fallback!=null)fallback();
                doc=new Document();
                doc.Append(PlainNote.Read(html,null,new LoadBudget(System.Threading.CancellationToken.None,new PreviewLimits())).Text,style);
            }
            if(doc.Blocks.Count==0)doc.Append("",style);
            return Layout(doc,background,width,height,compact,budget);
        }
    }
}

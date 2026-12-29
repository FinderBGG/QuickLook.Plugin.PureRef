using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;

namespace QuickLook.Plugin.PureRef
{
    internal static partial class RichNote
    {
        sealed class Band
        {
            internal int Start,End;
            internal SolidColorBrush Fill;
        }
        static void Highlights(DrawingContext dc,Paragraph p,Point origin,LoadBudget budget)
        {
            var bands=new List<Band>();
            foreach(var run in p.Runs)
            {
                var fill=run.Style.Highlight as SolidColorBrush;
                if(fill==null || fill.Color.A==0 || run.Length==0)continue;
                // Preserve each original edge: adjacent runs of the same
                // colour have separate antialiased boundaries in WPF.
                bands.Add(new Band{Start=run.Start,End=run.Start+run.Length,Fill=fill});
            }
            if(bands.Count==0)return;
            var f=p.Layout;
            if(bands.Count<=6 && p.Runs.Count<64)
            {
                foreach(var band in bands)
                {
                    if(budget!=null)budget.Check();
                    dc.DrawGeometry(band.Fill,null,f.BuildHighlightGeometry(origin,band.Start,band.End-band.Start));
                }
                return;
            }
            // Formatting the entire paragraph once per highlighted span is
            // quadratic. Format one line at a time and query its covered runs.
            var source=new HighlightSource(p);
            var options=new LineOptions(f,new PaintStyle(p.Style));
            double width=f.MaxTextWidth>0?f.MaxTextWidth:Math.Max(1,Math.Min(3500000,Math.Ceiling(f.WidthIncludingTrailingWhitespace)+1));
            double top=origin.Y;
            int pos=0,next=0;
            TextLineBreak previous=null;
            using(var formatter=TextFormatter.Create(TextFormattingMode.Ideal))
            try
            {
                while(pos<f.Text.Length && next<bands.Count)
                {
                    if(budget!=null)budget.Check();
                    using(var line=formatter.FormatLine(source,pos,width,options,previous))
                    {
                        if(previous!=null){previous.Dispose();previous=null;}
                        if(line.Length<=0)break;
                        int end=Math.Min(f.Text.Length,pos+line.Length);
                        while(next<bands.Count && bands[next].End<=pos)next++;
                        for(int j=next;j<bands.Count && bands[j].Start<end;j++)
                        {
                            if(budget!=null)budget.Check();
                            var band=bands[j];
                            int start=Math.Max(pos,band.Start);
                            int length=Math.Min(pos+line.Length-line.NewlineLength,band.End)-start;
                            if(length<=0)continue;
                            foreach(var span in line.GetTextBounds(start,length))
                            {
                                var box=span.Rectangle;
                                box.Offset(origin.X,top);
                                dc.DrawRectangle(band.Fill,null,box);
                            }
                        }
                        pos=end;
                        top+=line.Height;
                        previous=line.GetTextLineBreak();
                    }
                }
            }
            finally{if(previous!=null)previous.Dispose();}
        }
        sealed class HighlightSource:TextSource
        {
            readonly Paragraph para;
            readonly string text;
            readonly List<PaintStyle> styles=new List<PaintStyle>();
            readonly PaintStyle initial;
            internal HighlightSource(Paragraph p)
            {
                para=p;text=p.Layout.Text;initial=new PaintStyle(p.Style);
                foreach(var run in p.Runs)styles.Add(new PaintStyle(run.Style));
            }
            public override TextRun GetTextRun(int index)
            {
                if(index>=text.Length)return new TextEndOfParagraph(1);
                int l=0,r=para.Runs.Count;
                while(l<r)
                {
                    int mid=(l+r)/2;
                    var piece=para.Runs[mid];
                    if(piece.Start+piece.Length<=index)l=mid+1;else r=mid;
                }
                if(l==para.Runs.Count)return new TextCharacters(text,index,text.Length-index,initial);
                var run=para.Runs[l];
                return new TextCharacters(text,index,run.Start+run.Length-index,styles[l]);
            }
            public override TextSpan<CultureSpecificCharacterBufferRange> GetPrecedingText(int index)
            {
                int n=Math.Min(index,text.Length);
                return new TextSpan<CultureSpecificCharacterBufferRange>(n,new CultureSpecificCharacterBufferRange(
                    CultureInfo.CurrentCulture,new CharacterBufferRange(text,0,n)));
            }
            public override int GetTextEffectCharacterIndexFromTextSourceCharacterIndex(int index){return index;}
        }
        sealed class PaintStyle:TextRunProperties
        {
            readonly Style style;
            readonly Typeface face;
            internal PaintStyle(Style s)
            {
                style=s;
                face=new Typeface(Family(s),s.Italic?FontStyles.Italic:FontStyles.Normal,
                    s.Bold?FontWeights.Bold:s.Light?FontWeights.Light:FontWeights.Normal,FontStretches.Normal);
            }
            public override Typeface Typeface {get{return face;}}
            public override double FontRenderingEmSize {get{return style.Size;}}
            public override double FontHintingEmSize {get{return style.Size;}}
            public override TextDecorationCollection TextDecorations {get{return null;}}
            public override Brush ForegroundBrush {get{return style.Foreground;}}
            public override Brush BackgroundBrush {get{return null;}}
            public override CultureInfo CultureInfo {get{return CultureInfo.CurrentCulture;}}
            public override TextEffectCollection TextEffects {get{return null;}}
        }
        sealed class LineOptions:TextParagraphProperties
        {
            readonly FormattedText layout;
            readonly TextRunProperties initial;
            internal LineOptions(FormattedText f,TextRunProperties s){layout=f;initial=s;}
            public override FlowDirection FlowDirection {get{return FlowDirection.LeftToRight;}}
            public override TextAlignment TextAlignment {get{return layout.TextAlignment;}}
            public override double LineHeight {get{return layout.LineHeight;}}
            public override bool FirstLineInParagraph {get{return true;}}
            public override TextRunProperties DefaultTextRunProperties {get{return initial;}}
            public override TextWrapping TextWrapping {get{return TextWrapping.Wrap;}}
            public override TextMarkerProperties TextMarkerProperties {get{return null;}}
            public override double Indent {get{return 0;}}
        }
    }
}

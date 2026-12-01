using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DataControl;

namespace DataControlDesktop {
  sealed partial class Trend : FrameworkElement {
    List<Day> days=new List<Day>(),sourceDays; bool hasOrigin;
    int selected;readonly List<Point> points=new List<Point>();
    public Action<int> Pick;
    static SolidColorBrush Brush(string s){var b=(SolidColorBrush)new BrushConverter().ConvertFromString(s);b.Freeze();return b;}
    static readonly Brush Blue=Brush("#428CDA"),Muted=Brush("#697889");
    static readonly DependencyProperty PreviewOpacityProperty=DependencyProperty.Register(
      "PreviewOpacity",typeof(double),typeof(Trend),new FrameworkPropertyMetadata(1.0,FrameworkPropertyMetadataOptions.AffectsRender));
    int hover=-1;string unit,table;
    List<string> activity=new List<string>();
    public Trend(){Focusable=true;Cursor=Cursors.Hand;SnapsToDevicePixels=false;ClipToBounds=true;}
    public bool CountOnly{get;set;}
    public void Set(List<Day> d,int i,string metric,string selectedTable,bool showOrigin){
      if(!Object.ReferenceEquals(d,sourceDays) || unit!=metric || table!=selectedTable || hasOrigin!=showOrigin){
        hover=-1;points.Clear();table=selectedTable;
        sourceDays=d;hasOrigin=showOrigin;days=d;
        if(hasOrigin){
          // The reference exists only in the plotted series. Source history and navigation use d.
          var origin=new Day{Date=d[0].Date.AddDays(-1),Total=d[0].Total,Snapshot=d[0].Snapshot};
          days=new List<Day>(d.Count+1){origin};days.AddRange(d);
        }
        activity=days.Select(day=>CountOnly?(day.Changes!=null && day.Changes.Count>0?day.Changes[0].Detail:""):DescribeChanges(day,selectedTable!=null || metric=="行",selectedTable)).ToList();
      }
      selected=i+(hasOrigin?1:0);unit=metric;InvalidateVisual();
    }
    static string DescribeChanges(Day day,bool database,string selectedTable){
      if(day.Baseline || day.Changes==null || day.Changes.Count==0)return "";
      if(database){
        var change=day.Changes.FirstOrDefault(c=>c.Name==selectedTable);
        if(change==null)return "";
        if(change.Status=="修改")return (change.Detail??"").Contains("表结构变化")?"表结构有修改":"表内容有修改";
        return change.Status+"表";
      }
      var counts=day.Changes.GroupBy(c=>c.Status).ToDictionary(g=>g.Key,g=>g.Count());
      return String.Join("  ·  ",new[]{"新增","修改","删除","疑似移动"}.Where(counts.ContainsKey).Select(s=>s+" "+counts[s].ToString("N0")));
    }
    void Text(DrawingContext dc,string value,double x,double y,Brush b,double size,bool right){
      var text=new FormattedText(value,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),size,b,VisualTreeHelper.GetDpi(this).PixelsPerDip);
      dc.DrawText(text,new Point(right?x-text.Width:x,y));
    }
    Brush SeriesStroke(SolidColorBrush color,double left,double right){
      if(hover<0 || hover>=points.Count || points[hover].X>=right)return color;
      double split=(points[hover].X-left)/(right-left);
      var muted=Color.FromRgb(211,221,227);
      var stroke=new LinearGradientBrush{MappingMode=BrushMappingMode.Absolute,StartPoint=new Point(left,0),EndPoint=new Point(right,0)};
      stroke.GradientStops.Add(new GradientStop(color.Color,split));
      stroke.GradientStops.Add(new GradientStop(muted,split));
      stroke.Freeze();return stroke;
    }
    // A horizontal tangent at turning points keeps the curve within the observed values.
    static double Tangent(IList<Point> run,int i){
      if(i==0 || i==run.Count-1){
        int a=i==0?0:i-1;
        return (run[a+1].Y-run[a].Y)/(run[a+1].X-run[a].X);
      }
      double before=(run[i].Y-run[i-1].Y)/(run[i].X-run[i-1].X);
      double after=(run[i+1].Y-run[i].Y)/(run[i+1].X-run[i].X);
      return before*after<=0?0:2*before*after/(before+after);
    }
    static StreamGeometry Curve(IList<Point> run){
      var shape=new StreamGeometry();
      using(var ctx=shape.Open()){
        ctx.BeginFigure(run[0],false,false);
        for(int i=1;i<run.Count;i++){
          var a=run[i-1];var b=run[i];double dx=(b.X-a.X)/3;
          ctx.BezierTo(new Point(a.X+dx,a.Y+dx*Tangent(run,i-1)),
            new Point(b.X-dx,b.Y-dx*Tangent(run,i)),b,true,true);
        }
      }
      shape.Freeze();return shape;
    }
    protected override void OnRender(DrawingContext dc){
      base.OnRender(dc);points.Clear();dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
      if(series!=null){DrawServiceChart(dc);return;}
      var valid=days.Where(d=>d.Known).ToList();double w=ActualWidth,h=ActualHeight;
      if(w<60||h<30||valid.Count==0){Text(dc,"暂无可比较的记录",12,h/2,Muted,12,false);return;}
      double min=valid.Min(d=>d.Total),max=valid.Max(d=>d.Total);
      double left=17,right=w-17,top=14,bottom=h-26;
      double extent=Math.Max(1,max-min);
      double span=(days.Last().Date-days.First().Date).TotalDays;
      foreach(var day in days){
        var x=span==0?(left+right)/2:left+(day.Date-days.First().Date).TotalDays/span*(right-left);
        double relative=max==min?.5:.08+.84*(day.Total-min)/extent;
        points.Add(new Point(x,bottom-relative*(bottom-top)));
      }
      var line=new Pen(SeriesStroke((SolidColorBrush)Blue,left,right),2){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
      if(hasOrigin){
        var reference=new Pen(SeriesStroke(Brush("#80AED6"),left,right),1.5){DashStyle=new DashStyle(new[]{2d,3d},0),DashCap=PenLineCap.Round};
        dc.DrawLine(reference,points[0],points[1]);
        dc.DrawEllipse(Brushes.White,new Pen(Brush("#80AED6"),1.4),points[0],3.6,3.6);
      }
      for(int first=hasOrigin?1:0;first<points.Count;first++){
        if(!days[first].Known)continue;
        int end=first;while(end+1<points.Count && days[end+1].Known && (days[end+1].Date-days[end].Date).TotalDays==1)end++;
        if(end>first){
          dc.DrawGeometry(null,line,Curve(points.GetRange(first,end-first+1)));
        }else dc.DrawEllipse(Blue,null,points[first],2.2,2.2);
        first=end;
      }
      double spacing=Math.Max(46,(right-left)/5-.5),lastTick=double.NegativeInfinity;
      for(int i=0;i<days.Count;i++){
        double x=points[i].X;
        if(days[i].Known && days[i].Delta==0 && activity[i].Length>0)
          dc.DrawEllipse(Brushes.White,new Pen(Blue,1.5),points[i],3.7,3.7);
        if(i!=days.Count-1 && (x-lastTick<spacing || right-x<spacing))continue;
        bool origin=hasOrigin && i==0;
        Text(dc,days[i].Date.ToString("MM/dd")+(origin?" · 起点":""),x-14,bottom+6,Muted,10.5,false);
        lastTick=x+(origin?28:0);
      }
      if(hover<0 && days[selected].Known){
        dc.DrawEllipse(Brush("#1F0090FD"),null,points[selected],7,7);
        dc.DrawEllipse(Blue,new Pen(Brushes.White,1.4),points[selected],3.8,3.8);
      }
      if(hover>=0 && hover<points.Count){
        dc.PushOpacity((double)GetValue(PreviewOpacityProperty));DrawPreview(dc,top,bottom);dc.Pop();
      }
    }
    void DrawPreview(DrawingContext dc,double top,double bottom){
      var day=days[hover];var point=points[hover];
      if(day.Known){
        dc.DrawEllipse(Brush("#1A5198D8"),null,point,7.5,7.5);
        dc.DrawEllipse(Blue,new Pen(Brushes.White,1.5),point,3.6,3.6);
      }
      string value=day.Known?day.Total.ToString("N0")+" "+unit:"无完整记录";
      if(day.Delta.HasValue && day.Delta.Value!=0)value+=String.Format("   净变化 {0:+#,0;-#,0;0}",day.Delta.Value);
      string detail=hasOrigin && hover==0?"参考起点 · 取自 "+days[1].Date.ToString("MM/dd"):activity[hover];
      if(detail.Length==0)detail=!day.Known?"暂无可比数据":day.Baseline?"第一条记录":day.Delta.HasValue?"无变化":"暂无可比数据";
      var face=new Typeface("Segoe UI, Microsoft YaHei UI");
      var lines=new[]{day.Date.ToString("yyyy.MM.dd"),value,detail}.Select((s,i)=>new FormattedText(s,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,face,i==1?15:11,i==1?Brush("#233E5A"):Muted,VisualTreeHelper.GetDpi(this).PixelsPerDip)).ToArray();
      double width=Math.Min(ActualWidth,Math.Ceiling(lines.Max(t=>t.Width))+24),height=67;
      double x=Math.Max(0,Math.Min(ActualWidth-width,point.X-width/2));
      double anchor=day.Known?point.Y:(top+bottom)/2;
      double y=anchor>=height+10?anchor-height-10:Math.Max(0,Math.Min(ActualHeight-height,anchor+10));
      dc.DrawRoundedRectangle(Brush("#FDFFFFFF"),new Pen(Brush("#DCE4ED"),.8),new Rect(x,y,width,height),6,6);
      for(int i=0;i<3;i++)dc.DrawText(lines[i],new Point(x+12,y+new[]{6,20,45}[i]));
    }
    int Nearest(double x){int best=0;for(int i=1;i<points.Count;i++)if(Math.Abs(points[i].X-x)<Math.Abs(points[best].X-x))best=i;return best;}
    void PreviewAt(double x){
      int next=points.Count>0?Nearest(x):-1;
      if(next==hover)return;
      if(hover<0 && next>=0 && SystemParameters.ClientAreaAnimation){
        BeginAnimation(PreviewOpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(110)){FillBehavior=FillBehavior.Stop});
      }
      hover=next;NotifyServicePreview();InvalidateVisual();
    }
    void SelectAt(double x){
      if(points.Count==0)return;
      Focus();int at=Nearest(x);
      if(hasOrigin && at==0){PreviewAt(x);return;}
      Pick(at-(hasOrigin?1:0));
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e){base.OnMouseLeftButtonDown(e);SelectAt(e.GetPosition(this).X);}
    protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);PreviewAt(e.GetPosition(this).X);}
    protected override void OnMouseLeave(MouseEventArgs e){base.OnMouseLeave(e);hover=-1;NotifyServicePreview();InvalidateVisual();}
    protected override void OnKeyDown(KeyEventArgs e){
      if(days.Count>0 && (e.Key==Key.Left || e.Key==Key.Right)){
        int from=hasOrigin && hover==0?0:selected;
        int next=Math.Max(0,Math.Min(days.Count-1,from+(e.Key==Key.Left?-1:1)));
        if(!hasOrigin || next>0)Pick(next-(hasOrigin?1:0));
        hover=next;NotifyServicePreview();InvalidateVisual();e.Handled=true;
      }
      base.OnKeyDown(e);
    }
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e){
      base.OnLostKeyboardFocus(e);
      if(!IsMouseOver){hover=-1;NotifyServicePreview();InvalidateVisual();}
    }
  }
}

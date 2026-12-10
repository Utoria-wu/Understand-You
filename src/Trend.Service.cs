using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using DataControl;

namespace DataControlDesktop {
  sealed class ServiceSeries {
    public readonly string Key,Label,Unit;
    public readonly SolidColorBrush Ink;
    public readonly int Style;
    public bool Visible=true;
    ServiceSeries(string key,string label,string unit,string color,int style){
      Key=key;Label=label;Unit=unit;Style=style;
      Ink=(SolidColorBrush)new BrushConverter().ConvertFromString(color);Ink.Freeze();
    }
    public long? Read(Day day){
      Item item;bool files=Key==Source.FileMetric;
      if(day.Snapshot==null || !day.Snapshot.Items.TryGetValue(files?"RepoFileCount":Key,out item))return null;
      return files?item.Files:item.Count;
    }
    public static ServiceSeries[] For(string kind){
      if(kind=="solidtime")return new[]{
        new ServiceSeries("calendar_activity","工时记录","条","#5487CE",0),new ServiceSeries("tasks","任务","项","#49A99A",1),
        new ServiceSeries("projects","项目","个","#B28BCE",2),new ServiceSeries("task_history","任务历史","条","#C39857",3)};
      if(kind=="sure")return new[]{
        new ServiceSeries("transactions","交易","笔","#5487CE",0),new ServiceSeries("entries","账目","行","#49A99A",1),
        new ServiceSeries("categories","分类","行","#B28BCE",2),new ServiceSeries("accounts","账户","行","#C39857",3)};
      if(kind=="seafile")return new[]{
        new ServiceSeries(Source.FileMetric,"文件","个","#5487CE",0),new ServiceSeries("Repo","资料库","行","#49A99A",1),
        new ServiceSeries("RepoFileCount","文件统计","行","#B28BCE",2),new ServiceSeries("RepoSize","容量统计","行","#C39857",3)};
      return null;
    }
    public DashStyle Dashes{get{return Style==0?DashStyles.Solid:Style==1?DashStyles.Dash:Style==2?DashStyles.Dot:DashStyles.DashDot;}}
  }
  sealed partial class Trend {
    ServiceSeries[] series;
    public Action<Day,bool> ServicePreview;
    public void SetSeries(ServiceSeries[] value){series=value;InvalidateVisual();}
    void NotifyServicePreview(){
      if(series==null || sourceDays==null || sourceDays.Count==0 || ServicePreview==null)return;
      if(hover>=0 && hover<days.Count)ServicePreview(days[hover],hasOrigin && hover==0);
      else ServicePreview(sourceDays[selectedDay],false);
    }
    void DrawServiceChart(DrawingContext dc){
      double left=43,right=ActualWidth-18,top=14,bottom=ActualHeight-26;
      if(days.Count==0 || right<=left || bottom<=top)return;
      var visible=series.Where(s=>s.Visible).ToList();
      double max=visible.SelectMany(s=>days.Select(s.Read)).Where(n=>n.HasValue).Select(n=>n.Value).DefaultIfEmpty().Max();
      double step=Math.Pow(10,Math.Floor(Math.Log10(Math.Max(1,max))))/2;
      double ceiling=Math.Max(2,Math.Ceiling(max/step)*step);
      Func<long,double> y=value=>bottom-(bottom-top)*value/ceiling;
      double span=(days.Last().Date-days[0].Date).TotalDays;
      foreach(var day in days){
        double fraction=span==0?.5:(day.Date-days[0].Date).TotalDays/span;
        points.Add(new Point(left+fraction*(right-left),bottom));
      }
      var gridPen=new Pen(Brush("#E8EDF0"),.7);
      for(int i=0;i<=2;i++){
        double tick=Math.Round(ceiling*i/2),ty=bottom-(bottom-top)*tick/ceiling;
        dc.DrawLine(gridPen,new Point(left,ty),new Point(right,ty));
        Text(dc,tick.ToString("N0"),left-7,ty-7,Muted,10,true);
      }
      int cursor=hover>=0 && hover<days.Count?hover:selected;
      foreach(var s in visible){
        var ink=SeriesStroke(s.Ink,left,right);
        var line=new Pen(ink,1.9){DashStyle=s.Dashes,DashCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
        var run=new List<Point>();
        Point? cursorPoint=null;
        for(int i=hasOrigin?1:0;i<days.Count;i++){
          long? n=s.Read(days[i]);if(!n.HasValue)continue;
          var p=new Point(points[i].X,y(n.Value));
          run.Add(p);
          if(i==cursor)cursorPoint=p;
        }
        if(run.Count==0)continue;
        if(run.Count>1)dc.DrawGeometry(null,line,Curve(run));
        bool hasReference=hasOrigin && s.Read(days[0]).HasValue;
        if(hasReference){
          var reference=new Pen(ink,1.4){DashStyle=new DashStyle(new[]{4d,4d},s.Style*2)};
          var origin=new Point(points[0].X,run[0].Y);
          dc.DrawLine(reference,origin,run[0]);
          DrawServicePoint(dc,s,origin,true,cursor==0 && hover>=0);
        }else if(run.Count>1 && cursorPoint!=run[0])DrawServicePoint(dc,s,run[0],false,false);
        if(cursorPoint!=run[run.Count-1])DrawServicePoint(dc,s,run[run.Count-1],false,false);
        if(cursorPoint.HasValue)DrawServicePoint(dc,s,cursorPoint.Value,false,hover>=0);
      }
      double lastLabel=double.NegativeInfinity,spacing=Math.Max(50,(right-left)/6);
      for(int i=0;i<days.Count;i++){
        double x=points[i].X;
        if(i!=days.Count-1 && (x-lastLabel<spacing || right-x<spacing))continue;
        bool origin=hasOrigin && i==0;
        Text(dc,days[i].Date.ToString("MM/dd")+(origin?" · 起点":""),x-14,bottom+6,Muted,10.5,false);
        lastLabel=x+(origin?28:0);
      }
    }
    static void DrawServicePoint(DrawingContext dc,ServiceSeries series,Point point,bool origin,bool preview){
      double radius=2.1+(3-series.Style)*.65;
      if(preview)dc.DrawEllipse(null,new Pen(series.Ink,1.1),point,radius+2.8,radius+2.8);
      dc.DrawEllipse(origin?Brushes.White:series.Ink,new Pen(series.Ink,1),point,radius,radius);
    }
  }
}

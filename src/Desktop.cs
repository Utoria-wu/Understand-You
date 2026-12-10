using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DataControl;
using Forms=System.Windows.Forms;

namespace DataControlDesktop {
  public sealed class DisplayRow {
    public string Name{get;set;} public string Path{get;set;} public string Status{get;set;} public string Detail{get;set;} public string Modified{get;set;}
    public bool IsTable{get;set;}
    public bool IsChange{get;set;}
    public string ActionText{get{
      switch(Status){case "新增":return "新加入";case "修改":return "有修改";case "删除":return "已移除";default:return Status;}
    }}
    public string StatusTint{get{
      switch(Status){case "新增":return "#527464";case "修改":return "#756D5C";case "删除":return "#926775";default:return "#667085";}
    }}
    public string Tint{get{return IsTable?"#6A58A3":VisualKey.Tint(Scope.Category(Path));}}
    public string Location{get{return String.IsNullOrEmpty(Detail)?(IsTable?"数据库表":"根目录"):Detail;}}
    public string Paper{get{return "#17"+Tint.Substring(1);}}
    public string Mark{get{
      switch(IsTable?"表格":Scope.Category(Path)){
        case "图片":return "M7,24 L12,17 L16,21 L19,18 L23,24 Z";
        case "表格":return "M8,16 H22 V26 H8 Z M8,21 H22 M14,16 V26";
        case "Markdown":return "M7,24 V18 L10,21 L13,18 V24 M19,17 V24 M16,21 L19,24 L22,21";
        case "音视频":return "M11,16 L21,21 L11,26 Z";
        default:return "M8,17 H21 M8,21 H21 M8,25 H16";
      }
    }}
  }
  static class VisualKey {
    public static string Tint(string type){
      switch(type){
        case "Markdown":return "#5489E2";case "图片":return "#56A99D";case "表格":return "#9B8AD1";case "文档":return "#EEB26D";
        case "Obsidian 视图":return "#A2B6C8";case "音视频":return "#D598A8";default:return "#919B9B";
      }
    }
  }
  public sealed class Desk {
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
    readonly Store store; public readonly Window Window;
    readonly Trend chart=new Trend();readonly DispatcherTimer timer=new DispatcherTimer();
    List<Snapshot> snapshots=new List<Snapshot>();List<Day> days=new List<Day>();
    Source source;int index,range=7;bool loading,busy;
    ServiceSeries[] serviceSeries;
    readonly Dictionary<ServiceSeries,TextBlock> serviceReadings=new Dictionary<ServiceSeries,TextBlock>();
    bool? inventoryOverride;
    enum DetailView { None, Folders, Exclusions }
    DetailView activeDetail;
    int detailTransition;
    string category, selectedFolder;
    Forms.NotifyIcon tray;
    T Get<T>(string name) where T:FrameworkElement{return (T)Window.FindName(name);}
    void Text(string id,string value){Get<TextBlock>(id).Text=value;}
    void Show(string id,bool yes){Get<FrameworkElement>(id).Visibility=yes?Visibility.Visible:Visibility.Collapsed;}
    void Button(string id,Action run){Get<Button>(id).Click+=(s,e)=>run();}
    static Brush Color(string hex){return (Brush)new BrushConverter().ConvertFromString(hex);}
    static DoubleAnimation Ease(double from,double to,int ms){
      return new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(ms)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop};
    }
    bool MotionEnabled(){return SystemParameters.ClientAreaAnimation && Get<Grid>("Shell").ActualWidth>0;}
    public Desk(Store history,bool live):this(history,live,null){}
    public Desk(Store history,bool live,string initialService){
      store=history;
      using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Window.xaml"))Window=(Window)XamlReader.Load(s);
      Window.SourceInitialized+=(sender,args)=>{var handle=new System.Windows.Interop.WindowInteropHelper(Window).Handle;int dark=0;DwmSetWindowAttribute(handle,20,ref dark,4);};
      Get<Grid>("ChartHost").Children.Add(chart);chart.Pick=Pick;
      chart.ServicePreview=UpdateServiceReadings;
      Get<Grid>("Main").SizeChanged+=(s,e)=>{
        var band=Get<Grid>("Main").RowDefinitions[1];
        if(e.HeightChanged && !band.Height.IsAuto)band.Height=OverviewHeight();
      };
      foreach(var id in new[]{"MorePopup","DatabasePicker"}){
        var popup=Get<Popup>(id);
        popup.PopupAnimation=SystemParameters.ClientAreaAnimation?PopupAnimation.Fade:PopupAnimation.None;
      }
      Button("More",()=>{var p=Get<Popup>("MorePopup");p.IsOpen=!p.IsOpen;});
      Button("RingCenter",()=>{if(source.Database)OpenTablePicker();else ToggleCategory(Get<TextBlock>("Unit").Text);});
      Button("FlipScope",()=>SetDetail(activeDetail==DetailView.Folders?DetailView.None:DetailView.Folders));
      Button("ScopeDetails",OpenTablePicker);
      Button("WelcomeFolder",AddFolder);Button("WelcomeDb",()=>ChooseDatabase("WelcomeDb"));
      Button("PickCounter",AddCount);
      Button("PickSqlite",()=>{Get<Popup>("DatabasePicker").IsOpen=false;AddDb();});
      Button("PickSure",()=>AddService("sure"));Button("PickSolidtime",()=>AddService("solidtime"));Button("PickSeafile",()=>AddService("seafile"));
      Button("AddSource",AddFolder);
      Button("AddSqlite",()=>ChooseDatabase("AddSqlite"));
      Button("Week",()=>SetRange(7));Button("Month",()=>SetRange(30));
      Button("Scan",CollectAll);Get<ListBox>("SourceList").SelectionChanged+=(s,e)=>{var item=Get<ListBox>("SourceList").SelectedItem as ListBoxItem;if(!loading&&item!=null){Select((Source)item.Tag);}};
      Get<ComboBox>("Tables").SelectionChanged+=(s,e)=>{if(!loading)UpdateRange(true);};
      Get<TextBox>("Filter").TextChanged+=(s,e)=>{if(!loading && source!=null && days.Count>0){if(activeDetail==DetailView.Exclusions)SetDetail(DetailView.None);ListDay(days[index]);}};
      Button("ClearFilters",()=>{
        selectedFolder=category=null;
        loading=true;Get<TextBox>("Filter").Clear();loading=false;
        Pick(index);
      });
      Get<ListBox>("Rows").AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((sender,e)=>{
        var scroll=e.OriginalSource as ScrollViewer;
        if(scroll!=null && scroll.ViewportWidth>0)Get<Border>("RecordsHeader").Width=scroll.ViewportWidth;
      }));
      Get<ScrollViewer>("LegendScroll").SizeChanged+=(s,e)=>Get<UniformGrid>("Legend").Columns=e.NewSize.Width>=250?2:1;
      Button("Inventory",()=>{inventoryOverride=true;category=selectedFolder=null;Pick(index);});
      Button("Events",()=>{inventoryOverride=false;category=selectedFolder=null;Pick(index);});
      Button("RulesButton",()=>{Get<Popup>("MorePopup").IsOpen=false;EditRules();});
      Button("Excluded",()=>SetDetail(activeDetail==DetailView.Exclusions?DetailView.None:DetailView.Exclusions));
      Window.PreviewKeyDown+=(s,e)=>{if(e.Key!=System.Windows.Input.Key.Escape)return;if(activeDetail!=DetailView.None){var trigger=Get<Button>(activeDetail==DetailView.Exclusions?"Excluded":"FlipScope");SetDetail(DetailView.None);trigger.Focus();e.Handled=true;}else{Get<Popup>("MorePopup").IsOpen=false;}};
      Button("Pause",()=>{Get<Popup>("MorePopup").IsOpen=false;if(source!=null){store.SetPaused(source,!source.Paused);RefreshSources(source.Id);}});
      Button("Tray",()=>{Get<Popup>("MorePopup").IsOpen=false;ToTray();});
      var initial=initialService==null?null:store.Sources().FirstOrDefault(s=>s.Service && s.Kind==initialService);
      RefreshSources(initial==null?null:initial.Id);
      if(live){
        timer.Interval=TimeSpan.FromMinutes(1);timer.Tick+=(s,e)=>Daily();timer.Start();
        Window.Closed+=(s,e)=>{timer.Stop();if(tray!=null)tray.Dispose();};
      }
    }
    void Restore(){Window.Show();Window.WindowState=WindowState.Normal;Window.Activate();if(tray!=null)tray.Visible=false;}
    void ToTray(){
      if(tray==null){
        tray=new Forms.NotifyIcon{Text="Data Control · 本地采集",Icon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location)??System.Drawing.SystemIcons.Application};
        var menu=new Forms.ContextMenuStrip();menu.Items.Add("打开工作区",null,(s,e)=>Restore());menu.Items.Add("退出",null,(s,e)=>Window.Close());
        tray.ContextMenuStrip=menu;tray.DoubleClick+=(s,e)=>Restore();
      }
      tray.Visible=true;Window.Hide();
    }
    void RefreshSources(string id){
      loading=true; var list=Get<ListBox>("SourceList");list.Items.Clear();var sources=store.Sources();
      foreach(var s in sources){
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        string icon=s.Database?"M2,3 C2,0 16,0 16,3 C16,6 2,6 2,3 Z M2,3 V12 C2,15 16,15 16,12 V3 M2,8 C2,11 16,11 16,8":"M1,4 Q1,2 3,2 H7 L9,4 H15 Q17,4 17,6 V13 Q17,15 15,15 H3 Q1,15 1,13 Z";
        row.Children.Add(new System.Windows.Shapes.Path{Data=Geometry.Parse(icon),Stroke=Color("#5683BD"),StrokeThickness=1.4,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,7,0)});
        row.Children.Add(new TextBlock{Text=s.Name+(s.Paused?" · 已暂停":""),MaxWidth=110,TextTrimming=TextTrimming.CharacterEllipsis});
        list.Items.Add(new ListBoxItem{Content=row,Tag=s,ToolTip=s.Path});
      }
      var match=sources.FindIndex(s=>s.Id==id);if(sources.Count>0)list.SelectedIndex=Math.Max(0,match);loading=false;
      Select(sources.Count==0?null:sources[Math.Max(0,match)]);
    }
    void Select(Source s){
      bool changed=source==null||s==null||source.Id!=s.Id;
      if(changed){serviceSeries=s==null?null:ServiceSeries.For(s.Kind);chart.SetSeries(serviceSeries);BuildServiceLegend();}
      if(changed){inventoryOverride=null;category=selectedFolder=null;SetDetail(DetailView.None,false);loading=true;Get<TextBox>("Filter").Clear();loading=false;}
      Get<TextBox>("Filter").IsEnabled=s!=null;
      string oldTable=source!=null&&s!=null&&source.Id==s.Id?Get<ComboBox>("Tables").SelectedItem as string:null;
      source=s;Show("Welcome",s==null);Show("Main",s!=null);
      Show("Scan",s!=null);Text("SourceName",s==null?"数据监控":s.Name);
      Get<TextBlock>("Status").ToolTip=null;
      Text("SourcePath",s==null?"":(s.Database?"数据库 · ":"目录 · ")+s.Name);Get<TextBlock>("SourcePath").ToolTip=s==null?null:s.Path;
      Show("RulesButton",s!=null && !s.Database);Show("Pause",s!=null);
      if(s==null){Text("Status","尚未连接数据源");return;}
      Show("RulesButton",!s.Database);
      Get<Button>("Pause").Content=s.Paused?"恢复自动记录":"暂停自动记录";
      Show("Tables",s.Database && !s.Service && s.Counter==null);Show("Pause",true);
      snapshots=store.History(s,30);
      loading=true;var combo=Get<ComboBox>("Tables");combo.Items.Clear();
      if(s.Database && !s.Service && s.Counter==null && snapshots.Count>0){
        var names=snapshots.SelectMany(t=>t.Items.Keys).Distinct().OrderBy(n=>n,StringComparer.Ordinal).ToList();
        foreach(var name in names)combo.Items.Add(name);
        var available=snapshots.Last().Items.Keys.OrderBy(x=>x,StringComparer.Ordinal).FirstOrDefault();
        combo.SelectedItem=names.Contains(oldTable)?oldTable:s.DefaultMetric??available??names.FirstOrDefault();
      }loading=false;
      Show("Warning",!String.IsNullOrEmpty(s.Error));Text("WarningText",String.IsNullOrEmpty(s.Error)?"":"最近采集失败 · "+s.Error);
      Text("Status",busy?"记录中…":snapshots.Count==0?"尚无记录":"上次记录 "+snapshots.Last().Time.ToString("M/d HH:mm"));
      UpdateRange(false);
    }
    void SetRange(int number){range=number;UpdateRange(true);}
    void UpdateRange(bool keep){
      if(source==null)return;
      DateTime chosen=keep && days.Count>0?days[index].Date:DateTime.MaxValue;
      days=Store.Days(source,snapshots,source.DefaultMetric??Get<ComboBox>("Tables").SelectedItem as string,range);
      int at=days.FindIndex(d=>d.Date==chosen);index=at>=0?at:Math.Max(0,days.Count-1);
      Segment("Week",range==7);Segment("Month",range==30);
      Pick(index);
    }
    GridLength OverviewHeight(){return new GridLength(Math.Max(190,Math.Min(256,Get<Grid>("Main").ActualHeight*.36)));}
    void SetDetail(DetailView next,bool animate=true){
      var host=Get<Grid>("DetailHost");
      if(next!=DetailView.None && (source==null || source.Database || days.Count==0))next=DetailView.None;
      if(next==activeDetail && (animate || host.Visibility==Visibility.Collapsed))return;

      int version=++detailTransition;
      double from=host.Visibility==Visibility.Visible?(host.HasAnimatedProperties?host.Height:host.ActualHeight):0;
      if(Double.IsNaN(from))from=host.ActualHeight;
      activeDetail=next;
      if(source!=null && !source.Database && days.Count>0)UpdateExcludedButton(days[index]);
      bool open=next!=DetailView.None;
      Get<Button>("FlipScope").Content=next==DetailView.Folders?"收起目录  ‹":"目录分布  ›";
      var folder=Get<Border>("FolderDetail");var exclusions=Get<Grid>("SheetLayer");
      var panel=next==DetailView.Folders?(FrameworkElement)folder:exclusions;
      double target=0;
      if(open){
        host.Visibility=Visibility.Visible;
        Show("FolderDetail",next==DetailView.Folders);Show("SheetLayer",next==DetailView.Exclusions);
        if(next==DetailView.Folders){DrawFolders(days[index]);UpdateFilterControls();}
        else{
          exclusions.MaxHeight=Math.Min(216,Math.Max(150,Get<Grid>("Shell").ActualHeight-525));
          DrawExclusions(days[index]);
        }
        panel.Measure(new Size(Math.Max(1,Get<Grid>("Main").ActualWidth),Double.PositiveInfinity));
        target=panel.DesiredSize.Height;
      }
      host.IsEnabled=open;
      host.IsHitTestVisible=open;
      Action finish=()=>{
        if(version!=detailTransition)return;
        host.BeginAnimation(FrameworkElement.HeightProperty,null);
        host.Height=Double.NaN;
        if(!open){host.Visibility=Visibility.Collapsed;folder.Visibility=exclusions.Visibility=Visibility.Collapsed;}
      };
      if(animate && MotionEnabled() && Math.Abs(target-from)>1){
        int duration=open?205:165;
        var resize=Ease(from,target,duration);
        resize.Completed+=(sender,e)=>finish();
        host.Height=target;
        host.BeginAnimation(FrameworkElement.HeightProperty,resize);
      }else finish();
      if(open){
        panel.BeginAnimation(UIElement.OpacityProperty,null);
        if(animate && MotionEnabled())panel.BeginAnimation(UIElement.OpacityProperty,Ease(.55,1,145));

      }
    }

    void Segment(string id,bool active){
      var b=Get<Button>(id);b.Background=active?Color("#F2F5F6"):Brushes.Transparent;
      b.Foreground=Color(active?"#24313F":"#656B72");b.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
    }
    const double RingRadius=62, RingWeight=19;
    static Point OnRing(double angle){return new Point(73+RingRadius*Math.Cos(angle),73+RingRadius*Math.Sin(angle));}
    static Geometry ArcGeometry(double start,double sweep){
      if(sweep>=Math.PI*2-.000001)return new EllipseGeometry(new Point(73,73),RingRadius,RingRadius);
      double gap=Math.Min(.022,sweep*.12);var figure=new PathFigure{StartPoint=OnRing(start+gap),IsFilled=false};
      figure.Segments.Add(new ArcSegment(OnRing(start+sweep-gap),new Size(RingRadius,RingRadius),0,sweep-2*gap>Math.PI,SweepDirection.Clockwise,true));
      return new PathGeometry(new[]{figure});
    }
    Button AddRingAction(Canvas canvas,Geometry geometry,Brush brush,string label,Action action){
      var button=new Button{Style=(Style)Window.FindResource("RingSlice"),Content=geometry,Foreground=brush,ToolTip=label};
      System.Windows.Automation.AutomationProperties.SetName(button,label);
      button.Click+=(s,e)=>action();canvas.Children.Add(button);return button;
    }
    Button hoveredSlice;
    void AttachSlicePreview(Button slice,Button chip,double angle){
      Action refresh=()=>{
        slice.ApplyTemplate();
        var arc=(System.Windows.Shapes.Path)slice.Template.FindName("Arc",slice);
        if(arc==null)return;
        bool active=hoveredSlice==slice || slice.IsKeyboardFocused || (chip!=null && chip.IsKeyboardFocused);
        var offset=arc.RenderTransform as TranslateTransform;
        if(offset==null){offset=new TranslateTransform();arc.RenderTransform=offset;}
        AnimateSlice(arc,System.Windows.Shapes.Shape.StrokeThicknessProperty,active?25:RingWeight);
        AnimateSlice(offset,TranslateTransform.XProperty,active?3.5*Math.Cos(angle):0);
        AnimateSlice(offset,TranslateTransform.YProperty,active?3.5*Math.Sin(angle):0);
        if(chip!=null && Get<Canvas>("Ring").Children.Contains(slice))UpdateFilterControls();
      };
      Action enter=()=>{hoveredSlice=slice;refresh();};
      Action leave=()=>{if(hoveredSlice==slice)hoveredSlice=null;refresh();};
      slice.MouseEnter+=(s,e)=>enter();slice.MouseLeave+=(s,e)=>leave();
      slice.IsKeyboardFocusedChanged+=(s,e)=>refresh();
      if(chip!=null){
        chip.MouseEnter+=(s,e)=>enter();chip.MouseLeave+=(s,e)=>leave();
        chip.IsKeyboardFocusedChanged+=(s,e)=>refresh();
      }
    }
    static void AnimateSlice(System.Windows.Media.Animation.IAnimatable target,DependencyProperty property,double to){
      var item=(DependencyObject)target;
      double from=(double)item.GetValue(property);
      target.BeginAnimation(property,null);
      item.SetValue(property,to);
      if(SystemParameters.ClientAreaAnimation && Math.Abs(from-to)>.01)
        target.BeginAnimation(property,new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(145)){
          EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
    }
    static string TopFolder(string path){
      int split=path.IndexOfAny(new[]{'\\','/'});return split<0?"":path.Substring(0,split);
    }
    static string FolderName(string key){return key.Length==0?"根目录":key;}
    void ToggleCategory(string name){
      category=category==name?null:name;
      ApplyFileFilters();
    }
    void ApplyFileFilters(){
      inventoryOverride=true;
      if(activeDetail==DetailView.Exclusions)SetDetail(DetailView.None);
      UpdateFilterControls();
      ListDay(days[index]);
    }
    void UpdateFilterControls(){
      var slices=Get<Canvas>("Ring").Children.OfType<Button>().ToList();
      var selected=slices.FirstOrDefault(b=>(string)b.Tag==category);
      var preview=slices.Contains(hoveredSlice)?hoveredSlice:null;
      var center=preview??selected??slices.FirstOrDefault();
      foreach(var slice in slices)slice.Opacity=selected==null || slice==selected || slice==preview?1:.55;
      foreach(var chip in Get<UniformGrid>("Legend").Children.OfType<Button>())
        chip.FontWeight=category==(string)chip.CommandParameter?FontWeights.SemiBold:FontWeights.Normal;
      foreach(var row in Get<UniformGrid>("FolderBars").Children.OfType<Button>())
        row.FontWeight=String.Equals(selectedFolder,(string)row.Tag,StringComparison.OrdinalIgnoreCase)?FontWeights.SemiBold:FontWeights.Normal;
      Text("Total",center==null?"—":(string)center.CommandParameter);
      Text("Unit",center==null?"":(string)center.Tag);
      var button=Get<Button>("RingCenter");button.IsEnabled=center!=null;
      string hint=center==null?"没有文件":(category==(string)center.Tag?"取消筛选":"筛选")+(string)center.Tag;
      button.ToolTip=hint;System.Windows.Automation.AutomationProperties.SetName(button,hint);
    }
    void DrawComposition(Day day){
      hoveredSlice=null;var ring=Get<Canvas>("Ring");ring.Children.Clear();
      var legend=Get<UniformGrid>("Legend");legend.Children.Clear();
      var groups=day.Snapshot.Items.Keys.GroupBy(Scope.Category).OrderByDescending(g=>g.Count()).ThenBy(g=>g.Key).ToList();
      if(groups.Count==0)ring.Children.Add(new System.Windows.Shapes.Path{Data=ArcGeometry(0,2*Math.PI),Stroke=Color("#E9EEF4"),StrokeThickness=RingWeight});
      double angle=-Math.PI/2;
      for(int i=0;i<groups.Count;i++){
        var g=groups[i];string name=g.Key;
        var tint=((SolidColorBrush)Color(VisualKey.Tint(name))).Color;
        var brush=new SolidColorBrush(System.Windows.Media.Color.FromRgb((byte)((2*tint.R+255)/3),(byte)((2*tint.G+255)/3),(byte)((2*tint.B+255)/3)));
        double sweep=2*Math.PI*g.Count()/day.Snapshot.Items.Count;
        string count=g.Count().ToString("N0");
        var slice=AddRingAction(ring,ArcGeometry(angle,sweep),brush,name+" · "+count+" 个文件",()=>ToggleCategory(name));
        slice.Tag=name;slice.CommandParameter=(100d*g.Count()/day.Snapshot.Items.Count).ToString("0.#")+"%";angle+=sweep;
        var label=new DockPanel();
        var swatch=new Border{Style=(Style)Window.FindResource("TypeSwatch"),Width=9,Height=4,Background=brush,CornerRadius=new CornerRadius(2),Margin=new Thickness(0,0,8,0)};
        DockPanel.SetDock(swatch,Dock.Left);label.Children.Add(swatch);
        var number=new TextBlock{Text=count,Foreground=Color("#475A70"),FontWeight=FontWeights.SemiBold};
        DockPanel.SetDock(number,Dock.Right);label.Children.Add(number);
        label.Children.Add(new TextBlock{Text=name,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,0,6,0)});
        var btn=new Button{Style=(Style)Window.FindResource("TypeChip"),Content=label,FontSize=12,Background=Brushes.Transparent};
        System.Windows.Automation.AutomationProperties.SetName(btn,name+" "+count);
        btn.CommandParameter=name;btn.Click+=(s,e)=>ToggleCategory(name);legend.Children.Add(btn);AttachSlicePreview(slice,btn,angle-sweep/2);
      }
    }
    void UpdateExcludedButton(Day day){
        var snap=day.Snapshot;
        string count=snap.ExcludedUnknown?(snap.Hidden>0?" ≥ "+snap.Hidden.ToString("N0"):" · 待统计"):" "+snap.Hidden.ToString("N0");
        Get<Button>("Excluded").Content="已排除"+count+(activeDetail==DetailView.Exclusions?"   ‹":"   ›");
    }
    void DrawExclusions(Day day){
      var snap=day.Snapshot;
      string note=snap.ExcludedUnknown?"缺少完整计数":snap.Groups.Count==0?"没有排除项":"";
      Text("ExclusionInfo",note);Show("ExclusionInfo",note.Length>0);
      Show("ExclusionRows",snap.Groups.Count>0);
      Get<ListBox>("ExclusionRows").ItemsSource=snap.Groups;
    }
    void EditRules(){
      if(source==null||source.Database||busy)return;
      var dlg=new Window{Owner=Window,Title="监控范围 · "+source.Name,Width=480,Height=525,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Brushes.White,Foreground=Color("#20232B"),ResizeMode=ResizeMode.CanResizeWithGrip};
      dlg.Resources.MergedDictionaries.Add(Window.Resources);
      var panel=new DockPanel{Margin=new Thickness(20)};dlg.Content=panel;
      var desc=new TextBlock{Text="排除的目录和文件\n每行一个名称，适用于任意层级。支持 * 和 ?。清空后包含所有可采集项。",Foreground=Color("#485463"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,12)};DockPanel.SetDock(desc,Dock.Top);panel.Children.Add(desc);
      var bar=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,12,0,0)};DockPanel.SetDock(bar,Dock.Bottom);panel.Children.Add(bar);
      var editor=new TextBox{Text=String.Join(Environment.NewLine,Scope.Lines(source.Rules)),AcceptsReturn=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(10),Background=Brushes.White,Foreground=Color("#243040"),BorderBrush=Color("#CBD0D8"),FontFamily=new FontFamily("Consolas, Microsoft YaHei UI")};panel.Children.Add(editor);
      var defaults=new Button{Content="恢复默认规则",Margin=new Thickness(0,0,8,0)};defaults.Click+=(s,e)=>editor.Text=Scope.DefaultRules.Replace("\n",Environment.NewLine);bar.Children.Add(defaults);
      var save=new Button{Content="应用",MinWidth=72};save.Click+=(s,e)=>{try{store.SetRules(source,editor.Text);dlg.DialogResult=true;}catch(Exception ex){MessageBox.Show(dlg,ex.Message,"范围设置");}};bar.Children.Add(save);
      if(dlg.ShowDialog()==true){category=selectedFolder=null;RefreshSources(source.Id);}
    }
    void DrawFolders(Day day){
      var host=Get<UniformGrid>("FolderBars");host.Children.Clear();
      var groups=day.Snapshot.Items.Keys.GroupBy(TopFolder,StringComparer.OrdinalIgnoreCase)
        .OrderByDescending(g=>g.Count()).ThenBy(g=>g.Key).ToList();
      foreach(var group in groups){
        string key=group.Key,name=FolderName(key);
        double fraction=(double)group.Count()/day.Snapshot.Items.Count;
        var row=new Grid{Margin=new Thickness(0,2,0,2)};
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.4,GridUnitType.Star)});
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(58)});
        row.Children.Add(new TextBlock{Text=name,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,0,7,0)});
        var track=new Grid{Height=6,VerticalAlignment=VerticalAlignment.Center};
        track.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(fraction,GridUnitType.Star)});
        track.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1-fraction,GridUnitType.Star)});
        var baseBar=new Border{CornerRadius=new CornerRadius(3),Background=Color("#E9EFF5")};Grid.SetColumnSpan(baseBar,2);track.Children.Add(baseBar);
        track.Children.Add(new Border{Style=(Style)Window.FindResource("FolderShareFill")});Grid.SetColumn(track,1);row.Children.Add(track);
        var number=new TextBlock{Text=group.Count().ToString("N0"),HorizontalAlignment=HorizontalAlignment.Right};Grid.SetColumn(number,2);row.Children.Add(number);
        var button=new Button{Content=row,Tag=key,MinHeight=30,Padding=new Thickness(7,2,7,2),HorizontalContentAlignment=HorizontalAlignment.Stretch,Margin=new Thickness(0,1,18,1)};
        System.Windows.Automation.AutomationProperties.SetName(button,name+" · "+number.Text+" 个文件");
        button.Click+=(s,e)=>{selectedFolder=String.Equals(selectedFolder,key,StringComparison.OrdinalIgnoreCase)?null:key;ApplyFileFilters();};host.Children.Add(button);
      }
      if(groups.Count==0)host.Children.Add(new TextBlock{Text="所选范围内没有文件。"});
    }
    void OpenTablePicker(){
      var tables=Get<ComboBox>("Tables");if(tables.Items.Count>0){tables.Focus();tables.IsDropDownOpen=true;}
    }
    void DrawTableShare(Day day){
      hoveredSlice=null;var ring=Get<Canvas>("Ring");ring.Children.Clear();
      var outline=ArcGeometry(0,2*Math.PI);
      bool hasTables=Get<ComboBox>("Tables").Items.Count>0;
      if(hasTables)AddRingAction(ring,outline,Color("#E9EDF1"),"选择数据表",OpenTablePicker);
      else ring.Children.Add(new System.Windows.Shapes.Path{Data=outline,Stroke=Color("#E9EDF1"),StrokeThickness=RingWeight});
      var center=Get<Button>("RingCenter");center.IsEnabled=hasTables;center.ToolTip="选择数据表";System.Windows.Automation.AutomationProperties.SetName(center,"选择数据表");
      Get<UniformGrid>("Legend").Children.Clear();double all=day.Snapshot.Items.Values.Sum(x=>(double)x.Count);
      if(day.Known && day.Total>0){
        double sweep=2*Math.PI*day.Total/all;
        var slice=AddRingAction(ring,ArcGeometry(-Math.PI/2,sweep),Color("#94B9EB"),"选择数据表",OpenTablePicker);
        AttachSlicePreview(slice,null,(sweep-Math.PI)/2);
      }
      string table=Get<ComboBox>("Tables").SelectedItem as string??"尚无用户表";
      Text("CompositionCaption",table);Get<TextBlock>("CompositionCaption").ToolTip=table;
      Text("Total",!day.Known || all==0?"—":(100d*day.Total/all).ToString("0.#")+"%");
      Text("Unit","行数占比");
      string note=!day.Known?"此日期没有这张表的记录。":all==0?"当日各表均为空。":String.Format("数据库共 {0:N0} 行",all);
      Text("CompositionDetail",note);System.Windows.Automation.AutomationProperties.SetName(Get<Button>("ScopeDetails"),"选择数据表 · "+note);
      Get<Button>("ScopeDetails").IsEnabled=hasTables;
    }
    void Pick(int selected){
      index=Math.Max(0,Math.Min(days.Count-1,selected));
      var day=days.Count==0?null:days[index];
      if(day==null || source.Database)SetDetail(DetailView.None,false);
      Show("CountScope",source.Counter!=null);
      if(source.Counter!=null){
        Text("CountTable",source.Counter.Table);
        string filters=String.Join("  ·  ",source.Counter.Filters.Select(f=>f.Column+" = "+f.Value));
        Text("CountFilters",filters.Length==0?"全部记录":filters);
      }
      Show("Composition",day!=null && !source.Service && source.Counter==null);Show("ServiceTables",day!=null && source.Service);
      Show("FlipScope",!source.Database && day!=null);

      Text("ScopeTitle",source.Counter!=null?"计数范围":source.Service?"监控表":source.Database?"表行数占比":"文件构成");
      bool showOrigin=days.Count>0 && days[0].Known && days[0].Date==snapshots[0].Time.Date &&
        (days[days.Count-1].Date-days[0].Date).Days<range-1;
      bool hasTrend=showOrigin || days.Count>1 || (day!=null && day.Known && day.Changes.Count>0);

      bool compact=!hasTrend && !source.Database && day!=null;
      var overview=Get<Grid>("Overview");var band=Get<Grid>("Main").RowDefinitions[1];
      overview.ColumnDefinitions[0].Width=compact?new GridLength(175):new GridLength(source.Service?2.4:days.Count==1?.88:1.35,GridUnitType.Star);
      band.Height=compact?GridLength.Auto:OverviewHeight();
      band.MinHeight=compact?150:190;
      Get<StackPanel>("MetricLayout").Orientation=compact?Orientation.Vertical:Orientation.Horizontal;
      var metric=Get<TextBlock>("MetricValue");metric.FontSize=compact?33:20;
      metric.Margin=compact?new Thickness(0,2,0,0):new Thickness(9,0,0,0);
      string selectedTable=source.DefaultMetric??Get<ComboBox>("Tables").SelectedItem as string;
      bool serviceFiles=source.Kind=="seafile" && (selectedTable??source.DefaultMetric)==Source.FileMetric;
      bool transactions=source.Kind=="sure" && (selectedTable??source.DefaultMetric)=="transactions";
      Text("TrendTitle",source.Counter!=null?source.Counter.Metric:source.Service?"数量趋势":source.Database?"表行数":"文件数");
      Show("MetricValue",!source.Service);
      Get<DockPanel>("TrendContent").VerticalAlignment=hasTrend?VerticalAlignment.Stretch:VerticalAlignment.Center;
      var totals=days.Where(d=>d.Known).Select(d=>d.Total).ToList();
      Get<TextBlock>("TrendTitle").ToolTip=!source.Service && hasTrend && totals.Count>0?
        String.Format("均值 {0:#,0.#}  ·  峰值 {1:N0}",totals.Average(),totals.Max()):null;
      Show("ChartHost",hasTrend);Show("TrendHint",!hasTrend);
      Text("TrendHint",day==null?"待记录":day.Time.ToString("yyyy.MM.dd  HH:mm"));
      Show("RangeGroup",snapshots.Select(s=>s.Time.Date).Distinct().Skip(1).Any());
      chart.CountOnly=source.Counter!=null;
      chart.Set(days,index,source.Counter!=null?source.Counter.Unit:transactions?"笔":source.Database && !serviceFiles?"行":"个文件",serviceFiles?"RepoFileCount":selectedTable,showOrigin);
      Show("Excluded",day!=null && !source.Database);
      if(day!=null && !source.Database)UpdateExcludedButton(day);
      if(activeDetail==DetailView.Exclusions)DrawExclusions(day);
      Text("MetricValue",day==null||!day.Known?"—":day.Total.ToString("N0")+(source.Counter!=null?" "+source.Counter.Unit:""));
      Text("Delta","范围已扩大，请重新记录");
      Show("Delta",day!=null && day.Snapshot.Partial);
      Show("SourcePath",(source.Database && !source.Service && source.Counter==null) || day==null);
      Show("SqliteScope",source.Database && !source.Service && source.Counter==null);
      Text("LocationColumn",source.Database?"变更明细":"位置 / 明细");
      Show("ListGroup",!source.Database);Show("Inventory",!source.Database);Show("Events",!source.Database);
      Show("EmptyFiles",false);Show("ResultsTable",true);
      if(day==null){Text("NameColumn",source.Database?"表名称":"文件名称");Text("RightColumn","");Get<ListBox>("Rows").ItemsSource=null;Show("Summary",false);Show("ResultsTable",false);return;}
      if(source.Service)UpdateServiceReadings(day,false);
      else if(!source.Database)DrawComposition(day);else if(source.Counter==null)DrawTableShare(day);
      if(activeDetail==DetailView.Folders)DrawFolders(day);
      if(!source.Database)UpdateFilterControls();
      ListDay(day);
    }
    void ListDay(Day day){
      bool inventory=!source.Database && (inventoryOverride??(day.Changes.Count==0));
      Text("NameColumn",source.Database?"表名称":"文件名称");Text("RightColumn",inventory?"类型":"变化");
      ((ColumnDefinition)Window.FindName("ModifiedWidth")).Width=new GridLength(inventory?118:0);
      Show("ModifiedColumn",inventory);
      Text("LocationColumn",source.Database?"变更明细":inventory?"位置":"位置 / 明细");
      Segment("Inventory",inventory);Segment("Events",!inventory);
      string filter=Get<TextBox>("Filter").Text.Trim();
      IEnumerable<DisplayRow> data;
      if(inventory){
        data=day.Snapshot.Items.Where(k=>(category==null||Scope.Category(k.Key)==category) &&
            (selectedFolder==null||String.Equals(TopFolder(k.Key),selectedFolder,StringComparison.OrdinalIgnoreCase)))
          .OrderByDescending(k=>k.Value.ModifiedUtc).ThenBy(k=>k.Key,StringComparer.OrdinalIgnoreCase)
          .Select(k=>new DisplayRow{Name=Path.GetFileName(k.Key),Path=k.Key,Status=Scope.Category(k.Key),
            Modified=k.Value.ModifiedUtc==0?"":new DateTime(k.Value.ModifiedUtc,DateTimeKind.Utc).ToLocalTime().ToString("yyyy/MM/dd HH:mm"),
            Detail=String.Join("  ·  ",new[]{Path.GetDirectoryName(k.Key),k.Value.Sheets==null?null:"工作表 · "+String.Join("、",k.Value.Sheets.Keys)}.Where(v=>!String.IsNullOrEmpty(v)))});
      }else data=day.Changes.Select(c=>new DisplayRow{Name=source.Database?c.Name:Path.GetFileName(c.Name),Path=c.Name,Status=c.Status,IsChange=true,IsTable=source.Database,
          Detail=String.Join("  ·  ",new[]{source.Database?"":Path.GetDirectoryName(c.Name),c.Detail}.Where(v=>!String.IsNullOrEmpty(v)))});
      var matches=data.Where(r=>filter.Length==0||(r.Path+" "+r.Detail+" "+r.Status).IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0).ToList();
      string summary=filter.Length>0?"找到 "+matches.Count.ToString("N0")+" 项":
        inventory?String.Join(" · ",new[]{selectedFolder==null?null:FolderName(selectedFolder),category,selectedFolder!=null||category!=null?matches.Count.ToString("N0")+" 个文件":null}.Where(s=>s!=null)):
        day.Snapshot.Partial?"记录范围不完整":day.Baseline?"":matches.Count==0?"暂无变化":"";
      bool emptyFilter=matches.Count==0 && (filter.Length>0 || selectedFolder!=null || category!=null);
      Show("EmptyFiles",emptyFilter);Show("ResultsTable",!emptyFilter && (inventory || matches.Count>0));
      if(emptyFilter){
        string location=selectedFolder==null?"":"「"+FolderName(selectedFolder)+"」里";
        string message=filter.Length>0?"没有找到与「"+filter+"」匹配的记录":
          location+"没有"+(category==null?"文件":" "+category+" 文件");
        Text("EmptyMessage",message);
      }
      Text("Summary",summary);Show("Summary",summary.Length>0 && !emptyFilter);
      Get<ListBox>("Rows").ItemsSource=matches;
    }
    void BuildServiceLegend(){
      var panel=Get<StackPanel>("ServiceTables");panel.Children.Clear();serviceReadings.Clear();
      if(serviceSeries==null)return;
      foreach(var series in serviceSeries){
        var row=new DockPanel();
        var mark=new System.Windows.Shapes.Line{X1=1,Y1=5,X2=18,Y2=5,Height=10,Width=20,Stroke=series.Ink,StrokeThickness=2.3,StrokeDashCap=PenLineCap.Round,StrokeDashArray=series.Dashes.Dashes,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)};
        DockPanel.SetDock(mark,Dock.Left);row.Children.Add(mark);
        var count=new TextBlock{Foreground=Color("#4A5B6E"),FontWeight=FontWeights.Medium};
        DockPanel.SetDock(count,Dock.Right);row.Children.Add(count);
        var label=new TextBlock{Text=series.Label,TextTrimming=TextTrimming.CharacterEllipsis};
        if(series.Key!=Source.FileMetric)label.Inlines.Add(new System.Windows.Documents.Run("  "+series.Key){Foreground=Color("#788590"),FontSize=10});
        row.Children.Add(label);
        var button=new Button{Content=row,Padding=new Thickness(4,4,3,4),Background=Brushes.Transparent,HorizontalContentAlignment=HorizontalAlignment.Stretch,ToolTip=series.Key+" · 显示或隐藏曲线"};
        System.Windows.Automation.AutomationProperties.SetName(button,series.Label+" "+series.Key);
        button.Click+=(s,e)=>{
          if(series.Visible && serviceSeries.Count(item=>item.Visible)==1)return;
          series.Visible=!series.Visible;row.Opacity=series.Visible?1:.44;chart.InvalidateVisual();
        };
        panel.Children.Add(button);serviceReadings.Add(series,count);
      }
    }
    void UpdateServiceReadings(Day day,bool origin){
      Text("ScopeTitle",day.Date.ToString("M 月 d 日")+(origin?" · 参考起点":""));
      foreach(var pair in serviceReadings){
        long? n=pair.Key.Read(day);
        pair.Value.Text=n.HasValue?n.Value.ToString("N0")+" "+pair.Key.Unit:"—";
      }
    }
    void ChooseDatabase(string anchor){
      var menu=Get<Popup>("DatabasePicker");menu.PlacementTarget=Get<Button>(anchor);menu.IsOpen=true;
    }
    void AddService(string kind){Get<Popup>("DatabasePicker").IsOpen=false;Add(null,kind);}
    void AddCount(){
      Get<Popup>("DatabasePicker").IsOpen=false;
      var dialog=new Microsoft.Win32.OpenFileDialog{Title="选择资料库的 SQLite 文件",Filter="SQLite 资料库|*.db;*.sqlite;*.sqlite3;*.db3|所有文件|*.*"};
      if(dialog.ShowDialog(Window)!=true)return;
      try{
        var setup=new CountSetup(Window,store,dialog.FileName);
        if(setup.Show()){RefreshSources(setup.Result.Id);Collect(setup.Result);}
      }catch(Exception error){MessageBox.Show(Window,error.Message,"无法接入资料库",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
    void AddFolder(){using(var dialog=new Forms.FolderBrowserDialog{Description="选择要跟踪的目录",ShowNewFolderButton=false})if(dialog.ShowDialog()==Forms.DialogResult.OK)Add(dialog.SelectedPath,"files");}
    void AddDb(){var dialog=new Microsoft.Win32.OpenFileDialog{Title="选择 SQLite 数据库",Filter="SQLite 数据库|*.db;*.sqlite;*.sqlite3;*.db3|所有文件|*.*"};if(dialog.ShowDialog(Window)==true)Add(dialog.FileName,"db");}
    void Add(string path,string kind){
      try{var s=store.Add(path,kind);RefreshSources(s.Id);Collect(s);}catch(Exception e){MessageBox.Show(Window,e.Message,"无法连接数据源",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
    void CollectAll(){
      if(busy)return;
      try{Collect(store.Sources(),true);}
      catch(Exception error){Text("Status","无法读取数据源");Get<TextBlock>("Status").ToolTip=error.Message;}
    }
    void Collect(Source s){Collect(new[]{s});}
    async void Collect(IList<Source> targets,bool all=false){
      if(busy || targets.Count==0)return;
      busy=true;
      var controls=new[]{"Scan","AddSource","AddSqlite","WelcomeFolder","WelcomeDb"};
      var failures=new List<string>();
      Get<TextBlock>("Status").ToolTip=null;
      foreach(string id in controls)Get<Button>(id).IsEnabled=false;
      try{
        for(int i=0;i<targets.Count;i++){
          var target=targets[i];
          Text("Status",all?String.Format("正在采集 {0}/{1}",i+1,targets.Count):"正在读取  "+target.Name);
          try{await Task.Run(()=>store.Scan(target));}
          catch(Exception error){failures.Add(target.Name+" · "+error.Message);}
        }
      }finally{
        busy=false;
        foreach(string id in controls)Get<Button>(id).IsEnabled=true;
        RefreshSources(source==null?targets[0].Id:source.Id);
      }
      if(failures.Count>0){
        Text("Status",all?String.Format("采集成功 {0} 项 · 失败 {1} 项",targets.Count-failures.Count,failures.Count):"采集失败");
        Get<TextBlock>("Status").ToolTip=String.Join(Environment.NewLine,failures);
      }else if(all)Text("Status",String.Format("已采集 {0} 个数据源",targets.Count));
    }
    void Daily(){
      if(busy)return;var due=store.Sources().FirstOrDefault(s=>!s.Paused && (String.IsNullOrEmpty(s.Attempt)||!s.Attempt.StartsWith(DateTime.Today.ToString("yyyy-MM-dd"))));
      if(due!=null)Collect(due);
    }
    public void Render(string path){
      Window.Width=1340;Window.Height=790;
      // Layout and render the real WPF view without opening a visible window.
      var root=(FrameworkElement)Window.Content;root.Measure(new Size(1340,790));root.Arrange(new Rect(0,0,1340,790));root.UpdateLayout();
      var bmp=new RenderTargetBitmap(1340,790,96,96,PixelFormats.Pbgra32);bmp.Render(root);
      var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));using(var file=File.Create(path))encoder.Save(file);
    }
  }
  static class Program {
    internal static string DataDirectory(){
      var path=System.Configuration.ConfigurationManager.AppSettings["DataDirectory"];
      return String.IsNullOrWhiteSpace(path)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DataControlDesktop")
        : Path.GetFullPath(path);
    }
    [STAThread] static int Main(string[] args){
      try{
        string root=DataDirectory();
        bool preview=args.Length==3&&args[0]=="--preview";
        if(preview)root=Path.GetFullPath(args[1]);
        var store=new Store(root);
        if(args.Length==1&&args[0]=="--collect"){int result=0;foreach(var source in store.Sources().Where(s=>!s.Paused)){try{store.Scan(source);}catch(Exception err){Console.Error.WriteLine(err.Message);result=1;}}return result;}
        var app=new Application();var desk=new Desk(store,!preview,args.Length==2 && args[0]=="--source"?args[1]:null);
        if(preview){desk.Render(args[2]);return 0;}
        app.Run(desk.Window);return 0;
      }catch(Exception error){if(args.Length==0)MessageBox.Show(error.Message,"Data Control",MessageBoxButton.OK,MessageBoxImage.Error);else Console.Error.WriteLine(error);return 1;}
    }
  }
}

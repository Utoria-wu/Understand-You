using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using DataControl;

namespace DataControlDesktop {
  internal sealed class CountSetup {
    readonly Window window;
    readonly Store store;
    readonly string path;
    public Source Result{get;private set;}
    T Get<T>(string id) where T:FrameworkElement{return (T)window.FindName(id);}
    public CountSetup(Window owner,Store store,string path){
      this.store=store;this.path=path;
      using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("CountSetup.xaml"))window=(Window)XamlReader.Load(stream);
      window.Owner=owner;window.Resources.MergedDictionaries.Add(owner.Resources);
      var tables=CountSpec.Tables(path);
      if(tables.Count==0)throw new IOException("这个数据库没有可计数的数据表。");
      var defaults=CountSpec.Suggest(path,tables);
      var combo=Get<ComboBox>("Table");combo.ItemsSource=tables;combo.SelectedItem=defaults.Table;
      Get<TextBlock>("LibraryPath").Text=path;Get<TextBlock>("LibraryPath").ToolTip=path;
      Get<TextBox>("SourceName").Text=defaults.Name;Get<TextBox>("Metric").Text=defaults.Metric;Get<TextBox>("Unit").Text=defaults.Unit;
      Get<TextBox>("Conditions").Text=String.Join(Environment.NewLine,defaults.Filters.Select(f=>f.Column+"="+f.Value));
      combo.SelectionChanged+=(s,e)=>{
        Get<TextBox>("Conditions").Clear();Get<TextBox>("Metric").Text=Convert.ToString(combo.SelectedItem);Get<TextBox>("Unit").Text="条";
      };
      foreach(string id in new[]{"SourceName","Metric","Unit","Conditions"})Get<TextBox>(id).TextChanged+=(s,e)=>Get<TextBlock>("Feedback").Text="";
      Get<Button>("Preview").Click+=async(s,e)=>await Apply(false);
      Get<Button>("Save").Click+=async(s,e)=>await Apply(true);
    }
    public bool Show(){return window.ShowDialog()==true;}
    async Task Apply(bool save){
      var feedback=Get<TextBlock>("Feedback");
      try{
        var filters=new List<CountFilter>();
        foreach(var line in Get<TextBox>("Conditions").Text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)){
          if(String.IsNullOrWhiteSpace(line))continue;
          int at=line.IndexOf('=');
          if(at<1)throw new ArgumentException("请按 列名=值 填写条件。");
          filters.Add(new CountFilter{Column=line.Substring(0,at).Trim(),Value=line.Substring(at+1).Trim()});
        }
        var spec=new CountSpec{Name=Get<TextBox>("SourceName").Text.Trim(),Metric=Get<TextBox>("Metric").Text.Trim(),
          Unit=Get<TextBox>("Unit").Text.Trim(),Table=(string)Get<ComboBox>("Table").SelectedItem,Filters=filters.ToArray()};
        window.IsEnabled=false;feedback.Text="正在读取…";
        if(save){
          Result=await Task.Run(()=>store.AddCount(path,spec));if(window.IsVisible)window.DialogResult=true;
        }else{
          long value=await Task.Run(()=>spec.Read(path));feedback.Text=spec.Metric+"  "+value.ToString("N0")+" "+spec.Unit;
        }
      }catch(Exception error){feedback.Text=error.Message;}
      finally{window.IsEnabled=true;}
    }
  }
}

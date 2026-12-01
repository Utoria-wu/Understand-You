using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace DataControl {
  public sealed class Scope {
    public const string DefaultRules=".git\n.obsidian\n.trash\nnode_modules\n.venv\n__pycache__\n.pytest_cache\n.vs\n.DS_Store\nThumbs.db\ndesktop.ini\n*.pyc\n$RECYCLE.BIN\nSystem Volume Information";
    readonly HashSet<string> names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly List<Regex> patterns=new List<Regex>();
    public static string[] Lines(string text){return (text??"").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Select(s=>s.Trim()).Where(s=>s.Length>0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();}
    public Scope(string text){
      foreach(var s in Lines(text)){
        if(s.Contains("/")||s.Contains("\\")||s.Contains(":"))throw new ArgumentException("每行请填写一个目录名、文件名或 *.扩展名。");
        if(s.IndexOfAny(new[]{'*','?'})<0)names.Add(s);else patterns.Add(new Regex("^"+Regex.Escape(s).Replace("\\*",".*").Replace("\\?",".")+"$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100)));
      }
    }
    public bool Skip(string component){return names.Contains(component)||patterns.Any(p=>p.IsMatch(component));}
    public string FirstExcluded(string path){
      var parts=path.Split('\\','/');
      for(int i=0;i<parts.Length;i++)if(Skip(parts[i]))return String.Join("\\",parts,0,i+1);
      return null;
    }
    public bool SkipPath(string path){return FirstExcluded(path)!=null;}
    public static string Category(string path){
      string ext=Path.GetExtension(path).ToLowerInvariant();
      switch(ext){
        case ".md":case ".markdown":return "Markdown";
        case ".png":case ".jpg":case ".jpeg":case ".webp":case ".gif":case ".svg":case ".heic":case ".avif":case ".bmp":return "图片";
        case ".xlsx":case ".xlsm":case ".xls":case ".csv":case ".ods":return "表格";
        case ".pdf":case ".doc":case ".docx":case ".txt":case ".ppt":case ".pptx":case ".rtf":case ".epub":return "文档";
        case ".canvas":case ".base":return "Obsidian 视图";
        case ".mp4":case ".m4a":case ".mp3":case ".mov":case ".wav":case ".mkv":return "音视频";
        default:return "其他";
      }
    }
  }
}

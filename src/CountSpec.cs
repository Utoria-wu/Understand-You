using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace DataControl {
  public sealed class CountFilter {
    public string Column{get;set;}
    public string Value{get;set;}
  }
  public sealed class CountSpec {
    public string Name{get;set;}
    public string Metric{get;set;}
    public string Unit{get;set;}
    public string Table{get;set;}
    public CountFilter[] Filters{get;set;}
    static string Quote(string id){return "\""+id.Replace("\"","\"\"")+"\"";}
    static List<string> UserTables(Db db){
      return db.Rows("SELECT name FROM sqlite_master WHERE type='table' AND substr(name,1,7)<>'sqlite_' ORDER BY name").Select(r=>r[0]).ToList();
    }
    public static List<string> Tables(string path){using(var db=new Db(path,true))return UserTables(db);}
    public static CountSpec Suggest(string path,List<string> tables){
      var file=Path.GetFileName(path);
      var spec=new CountSpec{Table=tables.FirstOrDefault(),Name=Path.GetFileNameWithoutExtension(file),Metric="记录",Unit="条",Filters=new CountFilter[0]};
      if(String.Equals(file,"metadata.db",StringComparison.OrdinalIgnoreCase) && tables.Contains("books") && tables.Contains("books_authors_link")){
        spec.Name="Calibre";spec.Metric="藏书";spec.Unit="本";spec.Table="books";
      }else if(tables.Contains("Images") && tables.Contains("Albums") && tables.Contains("AlbumRoots")){
        spec.Name="digiKam";spec.Metric="照片";spec.Unit="张";spec.Table="Images";
        spec.Filters=new[]{new CountFilter{Column="category",Value="1"},new CountFilter{Column="status",Value="1"}};
      }
      return spec;
    }
    internal string KindKey(){
      var identity=new JavaScriptSerializer().Serialize(new {Table=Table,Filters=Filters.OrderBy(f=>f.Column,StringComparer.Ordinal).ToArray()});
      using(var hash=SHA256.Create())return "count:"+BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(identity))).Replace("-","");
    }
    public long Read(string path){
      if(String.IsNullOrWhiteSpace(Name) || String.IsNullOrWhiteSpace(Metric) || String.IsNullOrWhiteSpace(Unit))
        throw new ArgumentException("请填写资料库名称、指标和单位。");
      using(var db=new Db(path,true)){
        db.Run("BEGIN",null);
        if(!UserTables(db).Contains(Table))throw new IOException("找不到所选数据表："+Table);
        var columns=new HashSet<string>(db.Rows("PRAGMA table_info("+Quote(Table)+")").Select(r=>r[1]),StringComparer.OrdinalIgnoreCase);
        var conditions=new List<string>();var values=new List<string>();
        foreach(var f in Filters){
          if(!columns.Remove(f.Column))throw new ArgumentException("条件列不存在或重复："+f.Column);
          conditions.Add(Quote(f.Column)+" = ?");values.Add(f.Value);
        }
        string query="SELECT COUNT(*) FROM "+Quote(Table);
        if(conditions.Count>0)query+=" WHERE "+String.Join(" AND ",conditions);
        long n=long.Parse(db.Rows(query,values.ToArray()).Single()[0],CultureInfo.InvariantCulture);
        db.Run("COMMIT",null);return n;
      }
    }
  }
}

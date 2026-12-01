using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace DataControl {
  internal sealed class Db : IDisposable {
    const string Lib="winsqlite3.dll";
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_open_v2(byte[] path,out IntPtr db,int flags,IntPtr vfs);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_close(IntPtr db);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern IntPtr sqlite3_errmsg16(IntPtr db);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_busy_timeout(IntPtr db,int ms);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_prepare_v2(IntPtr db,byte[] sql,int bytes,out IntPtr stmt,IntPtr tail);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode)] static extern int sqlite3_bind_text16(IntPtr stmt,int index,string value,int bytes,IntPtr destroy);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] internal static extern int sqlite3_column_count(IntPtr stmt);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] internal static extern int sqlite3_column_type(IntPtr stmt,int col);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] internal static extern long sqlite3_column_int64(IntPtr stmt,int col);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] internal static extern double sqlite3_column_double(IntPtr stmt,int col);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern IntPtr sqlite3_column_text16(IntPtr stmt,int col);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] internal static extern IntPtr sqlite3_column_blob(IntPtr stmt,int col);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] internal static extern int sqlite3_column_bytes(IntPtr stmt,int col);
    IntPtr handle;
    static byte[] Utf8(string s){return Encoding.UTF8.GetBytes(s+"\0");}
    void Check(int code){if(code!=0)throw new IOException(Marshal.PtrToStringUni(sqlite3_errmsg16(handle)));}
    internal Db(string file,bool readOnly){
      int rc=sqlite3_open_v2(Utf8(file),out handle,readOnly?1:6,IntPtr.Zero);
      if(rc!=0){string message=handle==IntPtr.Zero?"无法打开数据库":Marshal.PtrToStringUni(sqlite3_errmsg16(handle));Dispose();throw new IOException(message);}
      sqlite3_busy_timeout(handle,3000);
    }
    internal void Run(string sql,Action<IntPtr> read,params string[] args){
      IntPtr stmt;Check(sqlite3_prepare_v2(handle,Utf8(sql),-1,out stmt,IntPtr.Zero));
      try{
        for(int i=0;i<args.Length;i++)Check(sqlite3_bind_text16(stmt,i+1,args[i],-1,new IntPtr(-1)));
        int rc;while((rc=sqlite3_step(stmt))==100){if(read!=null)read(stmt);}if(rc!=101)Check(rc);
      }finally{sqlite3_finalize(stmt);}
    }
    internal List<string[]> Rows(string sql,params string[] args){
      var result=new List<string[]>();Run(sql,s=>{var row=new string[sqlite3_column_count(s)];
        for(int i=0;i<row.Length;i++)row[i]=Marshal.PtrToStringUni(sqlite3_column_text16(s,i))??"";result.Add(row);},args);
      return result;
    }
    public void Dispose(){if(handle!=IntPtr.Zero){sqlite3_close(handle);handle=IntPtr.Zero;}}
  }

  public sealed class Source {
    public string Id,Path,Kind,Error,Attempt,Rules;public bool Paused;
    public CountSpec Counter;
    public const string FileMetric="资料库文件总数";
    public bool Service {get{return Kind=="sure" || Kind=="seafile" || Kind=="solidtime";}}
    public string DefaultMetric {get{return Counter!=null?Counter.Table:Kind=="solidtime"?"calendar_activity":Kind=="sure"?"transactions":Kind=="seafile"?FileMetric:null;}}
    public string Name {get{return Counter!=null?Counter.Name:Kind=="solidtime"?"Solidtime":Kind=="sure"?"Sure":Kind=="seafile"?"Seafile":System.IO.Path.GetFileName(Path.TrimEnd('\\'))==""?Path:System.IO.Path.GetFileName(Path.TrimEnd('\\'));}}
    public bool Database {get{return Counter!=null || Kind=="db" || Service;}}
    internal long? Metric(Dictionary<string,Item> items,string table){
      bool files=Kind=="seafile" && table==FileMetric;
      Item item;if(table==null || !items.TryGetValue(files?"RepoFileCount":table,out item))return null;
      return files?item.Files:item.Count;
    }
  }
  public sealed class Item {public string Hash,Schema;public long Count,ModifiedUtc;public long? Files;public Dictionary<string,string> Sheets;}
  public sealed class ExcludedEntry {public string Path;public bool Directory,Partial;public long Count;}
  public sealed class ExcludedGroup {
    public string Path{get;set;} public long Count{get;set;} public bool Partial{get;set;} public double Share{get;set;}
    public string Number{get{return Partial && Count==0?"未完整统计":(Partial?"至少 ":"")+Count.ToString("N0")+" 个文件";}}
  }
  public sealed class Snapshot {
    public DateTime Time;public Dictionary<string,Item> Items;public bool Partial,ExcludedUnknown;public long Hidden;
    public List<ExcludedGroup> Groups=new List<ExcludedGroup>();
  }
  public sealed class Change {public string Name,Status,Detail;}
  public sealed class Day {public DateTime Date,Time;public long Total;public long? Delta;public bool Known=true,Baseline;public List<Change> Changes;public Snapshot Snapshot;}
  public sealed class Store {
    public readonly string DirectoryPath;
    readonly string database;
    static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=int.MaxValue};}
    public Store(string directory){
      DirectoryPath=Path.GetFullPath(directory);Directory.CreateDirectory(DirectoryPath);database=Path.Combine(DirectoryPath,"history.db");
      using(var db=new Db(database,false)){
        db.Run("CREATE TABLE IF NOT EXISTS source(id TEXT PRIMARY KEY,path TEXT NOT NULL COLLATE NOCASE,kind TEXT NOT NULL,error TEXT DEFAULT '',attempt TEXT DEFAULT '',UNIQUE(path,kind))",null);
        if(!db.Rows("PRAGMA table_info(source)").Any(r=>r[1]=="paused"))db.Run("ALTER TABLE source ADD COLUMN paused INTEGER NOT NULL DEFAULT 0",null);
        db.Run("CREATE TABLE IF NOT EXISTS shot(id INTEGER PRIMARY KEY,source TEXT NOT NULL,stamp TEXT NOT NULL,payload TEXT NOT NULL)",null);
        db.Run("CREATE TABLE IF NOT EXISTS scope_config(source TEXT PRIMARY KEY,rules TEXT NOT NULL)",null);
        db.Run("CREATE TABLE IF NOT EXISTS shot_scope(shot INTEGER PRIMARY KEY,rules TEXT NOT NULL)",null);
        db.Run("CREATE TABLE IF NOT EXISTS shot_exclusions(shot INTEGER PRIMARY KEY,counts TEXT NOT NULL)",null);
        db.Run("CREATE TABLE IF NOT EXISTS count_config(source TEXT PRIMARY KEY, definition TEXT NOT NULL)",null);
        db.Run("CREATE INDEX IF NOT EXISTS shot_lookup ON shot(source,stamp)",null);
      }
    }
    public List<Source> Sources(){using(var db=new Db(database,true))return db.Rows("SELECT id,path,kind,error,attempt,paused,coalesce(rules,?),definition FROM source LEFT JOIN scope_config ON scope_config.source=source.id LEFT JOIN count_config ON count_config.source=source.id ORDER BY source.rowid",Scope.DefaultRules).Select(r=>new Source{Id=r[0],Path=r[1],Kind=r[2],Error=r[3],Attempt=r[4],Paused=r[5]=="1",Rules=r[6],Counter=r[7].Length==0?null:Json().Deserialize<CountSpec>(r[7])}).ToList();}
    public void SetRules(Source source,string rules){
      new Scope(rules);
      using(var db=new Db(database,false))db.Run("INSERT OR REPLACE INTO scope_config(source,rules) VALUES(?,?)",null,source.Id,rules);
    }
    public void SetPaused(Source source,bool paused){using(var db=new Db(database,false))db.Run("UPDATE source SET paused=? WHERE id=?",null,paused?"1":"0",source.Id);}
    public Source Add(string path,string kind){
      if(kind=="solidtime"){path="hermes_personal";}
      else if(kind=="sure" || kind=="seafile"){path=ServiceCollector.Container(kind);}
      else{
        path=Path.GetFullPath(path);if(kind!="files" && kind!="db")throw new ArgumentException("未知数据源类型");
        if(kind=="files"?!Directory.Exists(path):!File.Exists(path))throw new IOException("数据源不存在");
        if(Collector.Inside(path,DirectoryPath))throw new IOException("请选择快照存储目录以外的数据源");
      }
      using(var db=new Db(database,false))db.Run("INSERT OR IGNORE INTO source(id,path,kind) VALUES(?,?,?)",null,Guid.NewGuid().ToString("N"),path,kind);
      return Sources().First(s=>s.Kind==kind && String.Equals(s.Path,path,StringComparison.OrdinalIgnoreCase));
    }
    public Source AddCount(string path,CountSpec spec){
      path=Path.GetFullPath(path);
      if(Collector.Inside(path,DirectoryPath))throw new IOException("请选择历史库以外的资料库。");
      spec.Read(path);
      string kind=spec.KindKey(),id;
      using(var db=new Db(database,false)){
        db.Run("BEGIN IMMEDIATE",null);
        db.Run("INSERT OR IGNORE INTO source(id,path,kind) VALUES(?,?,?)",null,Guid.NewGuid().ToString("N"),path,kind);
        id=db.Rows("SELECT id FROM source WHERE kind=? AND path=?",kind,path).Single()[0];
        db.Run("INSERT OR REPLACE INTO count_config(source,definition) VALUES(?,?)",null,id,Json().Serialize(spec));
        db.Run("COMMIT",null);
      }
      return Sources().Single(s=>s.Id==id);
    }

    public void Scan(Source source){Capture(source,DateTime.Now);}
    internal void Capture(Source source,DateTime time){
      using(var gate=new System.Threading.Mutex(false,"Local\\DataControl.Scan."+source.Id)){
        bool locked;
        try{locked=gate.WaitOne(0);}catch(System.Threading.AbandonedMutexException){locked=true;}
        if(!locked)throw new IOException("此数据源正在由另一项采集任务读取");
        try{WriteSnapshot(source,time);}finally{gate.ReleaseMutex();}
      }
    }
    void WriteSnapshot(Source source,DateTime time){
      string stamp=time.ToString("yyyy-MM-dd HH:mm:ss.fffffff",CultureInfo.InvariantCulture);
      using(var db=new Db(database,false)){
        try{
          var excluded=new List<ExcludedEntry>();
          var items=Collector.Read(source,DirectoryPath,excluded);
          string json=Json().Serialize(items);
          db.Run("BEGIN IMMEDIATE",null);
          db.Run("INSERT INTO shot(source,stamp,payload) VALUES(?,?,?)",null,source.Id,stamp,json);
          if(!source.Database){
            string id=db.Rows("SELECT last_insert_rowid()")[0][0];
            db.Run("INSERT INTO shot_scope(shot,rules) VALUES(?,?)",null,id,source.Rules??Scope.DefaultRules);
            db.Run("INSERT INTO shot_exclusions(shot,counts) VALUES(?,?)",null,id,Json().Serialize(excluded));
          }
          db.Run("UPDATE source SET error='',attempt=? WHERE id=?",null,stamp,source.Id);
          db.Run("COMMIT",null);
        }catch(Exception error){
          try{db.Run("ROLLBACK",null);}catch(IOException){}
          db.Run("UPDATE source SET error=?,attempt=? WHERE id=?",null,error.Message,stamp,source.Id);throw;
        }
      }
    }
    public List<Snapshot> History(Source source,int limit){
      using(var db=new Db(database,true)){
        // The first capture in each scope can establish a baseline after scope expansion.
        var rows=db.Rows(@"WITH dates AS (SELECT DISTINCT substr(stamp,1,10) AS day FROM shot WHERE source=? ORDER BY day DESC LIMIT ?),
          entries AS (SELECT id,substr(stamp,1,10) AS day,coalesce(sc.rules,'') AS rules FROM shot LEFT JOIN shot_scope sc ON sc.shot=shot.id WHERE source=? AND substr(stamp,1,10) IN (SELECT day FROM dates)),
          picked AS (SELECT max(id) FROM entries GROUP BY day UNION SELECT min(id) FROM entries GROUP BY day,rules)
          SELECT stamp,payload,coalesce(sc.rules,''),coalesce(ex.counts,'') FROM shot LEFT JOIN shot_scope sc ON sc.shot=shot.id LEFT JOIN shot_exclusions ex ON ex.shot=shot.id WHERE id IN (SELECT * FROM picked) ORDER BY stamp,id",source.Id,(limit+1).ToString(),source.Id);
        var scope=new Scope(source.Rules);var active=Scope.Lines(source.Rules);
        return rows.Select(r=>{
          var items=Json().Deserialize<Dictionary<string,Item>>(r[1]);
          var snap=new Snapshot{Time=DateTime.Parse(r[0],CultureInfo.InvariantCulture),Items=items};
          if(!source.Database){
            var counts=new Dictionary<string,ExcludedGroup>(StringComparer.OrdinalIgnoreCase);
            var stored=r[3].Length==0?new List<ExcludedEntry>():Json().Deserialize<List<ExcludedEntry>>(r[3]);
            snap.ExcludedUnknown=active.Length>0 && r[3].Length==0 && Scope.Lines(r[2]).Length>0;
            foreach(var entry in stored){
              string match=scope.FirstExcluded(entry.Path);
              if(match==null){if(entry.Directory && active.Length>0 && (entry.Partial||entry.Count>0))snap.ExcludedUnknown=true;continue;}
              GroupExcluded(counts,match,entry.Directory||match!=entry.Path,entry.Count,entry.Partial);
            }
            foreach(var key in items.Keys.ToList()){
              string match=scope.FirstExcluded(key);if(match==null)continue;
              GroupExcluded(counts,match,match!=key,1,false);items.Remove(key);
            }
            snap.Groups=counts.Values.OrderByDescending(g=>g.Count).ThenBy(g=>g.Path,StringComparer.OrdinalIgnoreCase).ToList();
            snap.Hidden=snap.Groups.Sum(g=>g.Count);snap.ExcludedUnknown|=snap.Groups.Any(g=>g.Partial);
            foreach(var g in snap.Groups)g.Share=snap.Hidden==0?0:g.Count*100d/snap.Hidden;
            snap.Partial=Scope.Lines(r[2]).Except(active,StringComparer.OrdinalIgnoreCase).Any();
          }
          return snap;
        }).ToList();
      }
    }
    static void GroupExcluded(Dictionary<string,ExcludedGroup> groups,string match,bool directory,long count,bool partial){
      string path=directory?match:Path.GetDirectoryName(match);
      if(String.IsNullOrEmpty(path))path="（根目录）";
      ExcludedGroup group;
      if(!groups.TryGetValue(path,out group)){group=new ExcludedGroup{Path=path};groups.Add(path,group);}
      group.Count+=count;group.Partial|=partial;
    }
    public static List<Day> Days(Source source,List<Snapshot> history,string table,int limit){
      var result=new List<Day>();Snapshot prev=null;
      foreach(var group in history.GroupBy(s=>s.Time.Date)){
        var last=group.Last();var before=prev;
        if(before==null||before.Partial)before=group.FirstOrDefault(s=>!s.Partial)??last;
        bool reset=Object.ReferenceEquals(before,last) || last.Partial;
        var day=new Day{Date=group.Key,Time=last.Time,Snapshot=last,Baseline=reset,Changes=reset?new List<Change>():Collector.Compare(source,before.Items,last.Items)};
        if(source.Database){var value=source.Metric(last.Items,table);day.Known=value.HasValue;if(day.Known)day.Total=value.Value;}
        else {day.Total=last.Items.Count;day.Known=!last.Partial;}
        if(!reset && day.Known){
          if(!source.Database)day.Delta=day.Total-before.Items.Count;
          else day.Delta=day.Total-source.Metric(before.Items,table);
        }
        result.Add(day);prev=last;
      }
      if(result.Count==0)return result;
      DateTime cutoff=result.Last().Date.AddDays(1-limit);
      return result.Where(d=>d.Date>=cutoff).ToList();
    }
  }
}

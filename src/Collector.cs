using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace DataControl {
  internal static class Collector {
    internal static bool Inside(string path,string root){
      string p=Path.GetFullPath(path).TrimEnd('\\'), r=Path.GetFullPath(root).TrimEnd('\\');
      return p.Equals(r,StringComparison.OrdinalIgnoreCase)||p.StartsWith(r+"\\",StringComparison.OrdinalIgnoreCase);
    }
    static string Hex(byte[] bytes){return Convert.ToBase64String(bytes);}
    static string Digest(Stream stream){using(var h=SHA256.Create())return Hex(h.ComputeHash(stream));}
    static string DigestText(string value){using(var stream=new MemoryStream(Encoding.UTF8.GetBytes(value)))return Digest(stream);}
    // Count names only. The first matching directory owns its whole subtree.
    static ExcludedEntry CountDirectory(string folder,string key,string storage){
      var result=new ExcludedEntry{Path=key,Directory=true};
      var pending=new Stack<string>();pending.Push(folder);
      while(pending.Count>0){
        try{
          foreach(var entry in Directory.EnumerateFileSystemEntries(pending.Pop())){
            try{
              var attr=File.GetAttributes(entry);
              if((attr&FileAttributes.ReparsePoint)!=0)continue;
              if((attr&FileAttributes.Directory)!=0){if(!Inside(entry,storage))pending.Push(entry);}
              else if(!Path.GetFileName(entry).StartsWith("~$",StringComparison.Ordinal))result.Count++;
            }catch(UnauthorizedAccessException){result.Partial=true;}catch(IOException){result.Partial=true;}
          }
        }catch(UnauthorizedAccessException){result.Partial=true;}catch(IOException){result.Partial=true;}
      }
      return result;
    }
    internal static Dictionary<string,Item> Read(Source source,string storage,List<ExcludedEntry> excluded){
      if(source.Counter!=null){
        long count=source.Counter.Read(source.Path);
        return new Dictionary<string,Item>{{source.Counter.Table,new Item{Count=count,Hash=count.ToString(System.Globalization.CultureInfo.InvariantCulture)}}};
      }
      if(source.Service)return ServiceCollector.Read(source);
      if(source.Database)return Tables(source.Path);
      var list=new Dictionary<string,Item>(StringComparer.Ordinal);
      var scope=new Scope(source.Rules??Scope.DefaultRules);
      var dirs=new Stack<string>();dirs.Push(source.Path);
      int prefix=source.Path.TrimEnd('\\').Length+1;
      while(dirs.Count>0){
        string dir=dirs.Pop();
        foreach(string child in Directory.EnumerateDirectories(dir)){
          if(Inside(child,storage)||(File.GetAttributes(child)&FileAttributes.ReparsePoint)!=0)continue;
          if(scope.Skip(Path.GetFileName(child)))excluded.Add(CountDirectory(child,child.Substring(prefix),storage));else dirs.Push(child);
        }
        foreach(string path in Directory.EnumerateFiles(dir)){
          if(Path.GetFileName(path).StartsWith("~$")||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)continue;
          if(scope.Skip(Path.GetFileName(path))){excluded.Add(new ExcludedEntry{Path=path.Substring(prefix),Count=1});continue;}
          // Concurrent writers must finish before a snapshot can be published.
          using(var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
            var item=new Item{Hash=Digest(fs),Count=1,ModifiedUtc=File.GetLastWriteTimeUtc(path).Ticks};
            if(new[]{".xlsx",".xlsm"}.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase)){fs.Position=0;item.Sheets=Workbook(fs);}
            list.Add(path.Substring(source.Path.TrimEnd('\\').Length+1),item);
          }
        }
      }
      return list;
    }
    static XDocument Xml(ZipArchive zip,string name){
      var entry=zip.GetEntry(name);if(entry==null)throw new InvalidDataException("工作簿缺少 "+name);
      using(var stream=entry.Open())using(var reader=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null}))return XDocument.Load(reader);
    }
    static string Target(string name){return Uri.UnescapeDataString(new Uri(new Uri("https://parts.local/xl/workbook.xml"),name).AbsolutePath.TrimStart('/'));}
    static Dictionary<string,string> Workbook(Stream fs){
      var result=new Dictionary<string,string>();
      using(var zip=new ZipArchive(fs,ZipArchiveMode.Read,true)){
        var book=Xml(zip,"xl/workbook.xml");XNamespace x=book.Root.Name.Namespace;
        var rels=Xml(zip,"xl/_rels/workbook.xml.rels").Root.Elements().Where(e=>(string)e.Attribute("TargetMode")!="External").ToDictionary(e=>(string)e.Attribute("Id"));
        string[] strings=new string[0];
        var shared=rels.Values.FirstOrDefault(r=>((string)r.Attribute("Type")).EndsWith("/sharedStrings"));
        if(shared!=null)strings=Xml(zip,Target((string)shared.Attribute("Target"))).Root.Elements(x+"si").Select(e=>String.Concat(e.Descendants(x+"t").Where(t=>!t.Ancestors(x+"rPh").Any()).Select(t=>t.Value))).ToArray();
        foreach(var sheet in book.Descendants(x+"sheet")){
          var link=rels[sheet.Attributes().First(a=>a.Name.LocalName=="id").Value];
          if(!((string)link.Attribute("Type")).EndsWith("/worksheet"))continue;
          var doc=Xml(zip,Target((string)link.Attribute("Target")));var cells=new StringBuilder();
          foreach(var cell in doc.Descendants(x+"c")){
            string type=(string)cell.Attribute("t")??"n", val=(string)cell.Element(x+"v"),formula=(string)cell.Element(x+"f");
            if(type=="s" && val!=null){val=strings[Int32.Parse(val)];type="text";}
            if(type=="inlineStr"){val=String.Concat(cell.Descendants(x+"t").Select(t=>t.Value));type="text";}
            if(formula==null && val==null)continue;
            foreach(var part in new[]{(string)cell.Attribute("r"),type,formula,val}){if(part==null)cells.Append("-:");else cells.Append(part.Length).Append(':').Append(part);}
          }
          result.Add((string)sheet.Attribute("name"),DigestText(cells.ToString()));
        }
      }return result;
    }
    static Dictionary<string,Item> Tables(string path){
      var result=new Dictionary<string,Item>();
      using(var db=new Db(path,true))using(var sha=SHA256.Create()){
        db.Run("BEGIN",null);
        foreach(var r in db.Rows("SELECT name,sql FROM sqlite_master WHERE type='table' AND substr(name,1,7)<>'sqlite_' ORDER BY name")){
          var hashes=new List<string>();string sql="SELECT * FROM \""+r[0].Replace("\"","\"\"")+"\"";
          db.Run(sql,s=>{
            using(var buffer=new MemoryStream())using(var writer=new BinaryWriter(buffer)){
              for(int col=0;col<Db.sqlite3_column_count(s);col++){
                int type=Db.sqlite3_column_type(s,col);writer.Write((byte)type);
                if(type==1)writer.Write(Db.sqlite3_column_int64(s,col));else if(type==2)writer.Write(Db.sqlite3_column_double(s,col));
                else if(type==3||type==4){IntPtr ptr=Db.sqlite3_column_blob(s,col);int length=Db.sqlite3_column_bytes(s,col);var bytes=new byte[length];if(length>0)Marshal.Copy(ptr,bytes,0,length);writer.Write(length);writer.Write(bytes);}
              }
              writer.Flush();buffer.Position=0;hashes.Add(Hex(sha.ComputeHash(buffer)));
            }
          });
          hashes.Sort(StringComparer.Ordinal);
          result.Add(r[0],new Item{Hash=DigestText(String.Concat(hashes)),Count=hashes.Count,Schema=DigestText(r[1])});
        }db.Run("COMMIT",null);
      }return result;
    }
    internal static List<Change> Compare(Source source,Dictionary<string,Item> old,Dictionary<string,Item> current){
      var changes=new List<Change>();
      foreach(string key in old.Keys.Union(current.Keys).OrderBy(n=>n,StringComparer.Ordinal)){
        Item a,b;bool existed=old.TryGetValue(key,out a),exists=current.TryGetValue(key,out b);
        if(!existed||!exists){changes.Add(new Change{Name=key,Status=exists?"新增":"删除",Detail=source.Database?(exists?b:a).Count.ToString("N0")+" 行":""});continue;}
        if(a.Hash==b.Hash && a.Schema==b.Schema)continue;
        string detail="";
        if(source.Counter!=null){
          long change=b.Count-a.Count;
          detail=(change>0?"增加 ":"减少 ")+Math.Abs(change).ToString("N0")+" "+source.Counter.Unit;
        }else if(source.Database){long delta=b.Count-a.Count;detail=delta==0?"行数持平":(delta>0?"净增 ":"净减 ")+Math.Abs(delta).ToString("N0")+" 行";if(a.Schema!=b.Schema)detail+=" · 表结构变化";}
        else if(b.Sheets!=null && a.Sheets!=null){
          detail=String.Join("、",a.Sheets.Keys.Union(b.Sheets.Keys).Where(k=>!a.Sheets.ContainsKey(k)||!b.Sheets.ContainsKey(k)||a.Sheets[k]!=b.Sheets[k]).Select(k=>k+(!a.Sheets.ContainsKey(k)?"（新增）":!b.Sheets.ContainsKey(k)?"（删除）":"")));
          if(detail.Length>0)detail="工作表 · "+detail;
        }
        changes.Add(new Change{Name=key,Status="修改",Detail=detail});
      }
      if(!source.Database){
        var removed=changes.Where(c=>c.Status=="删除").GroupBy(c=>old[c.Name].Hash).ToDictionary(g=>g.Key,g=>g.ToList());
        foreach(var group in changes.Where(c=>c.Status=="新增").GroupBy(c=>current[c.Name].Hash).ToList()){
          List<Change> matching;if(group.Count()!=1||!removed.TryGetValue(group.Key,out matching)||matching.Count!=1)continue;
          var entry=group.Single();changes.Remove(matching[0]);entry.Status="疑似移动";entry.Detail="原路径 · "+matching[0].Name;
        }
      }return changes;
    }
  }
}

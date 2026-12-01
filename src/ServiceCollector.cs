using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace DataControl {
  internal static class ServiceCollector {
    internal static string Container(string kind){
      if(kind=="sure")return "sure-local-test-db-1";
      if(kind=="seafile")return "seafile";
      throw new ArgumentException("未知服务");
    }
    sealed class TableResult {
      public string Name{get;set;} public long? Count{get;set;} public long? Files{get;set;}
      public string Hash{get;set;} public string Schema{get;set;}
    }
    static ProcessStartInfo DockerStart(string container,bool sure){
      string docker=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Docker","Docker","resources","bin","docker.exe");
      if(!File.Exists(docker))throw new IOException("找不到 Docker Desktop 客户端。");
      return new ProcessStartInfo(docker,"--host npipe:////./pipe/docker_engine exec -i "+container+(sure?" sh -s":" python3 -")){
        UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true
      };
    }
    internal static Dictionary<string,Item> Read(Source source){
      bool solidtime=source.Kind=="solidtime",sure=source.Kind=="sure";
      string endpoint=solidtime?"hermes_personal":Container(source.Kind);
      if(source.Path!=endpoint)throw new InvalidDataException("服务配置不匹配");
      var start=solidtime?Solidtime.Start():DockerStart(endpoint,sure);
      string output;
      using(var process=Process.Start(start)){
        var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
        using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream(solidtime?"solidtime.sql":sure?"sure.sh":"seafile.py")){
          using(var reader=new StreamReader(input,Encoding.UTF8)){
            var bytes=Encoding.UTF8.GetBytes(reader.ReadToEnd().Replace("\r\n","\n")+"\n");
            try{process.StandardInput.BaseStream.Write(bytes,0,bytes.Length);}catch(IOException){}
          }
        }
        process.StandardInput.Close();
        if(!process.WaitForExit(60000)){
          try{process.Kill();}catch(InvalidOperationException){}
          throw new IOException("采集超时，请检查数据库连接。");
        }
        if(process.ExitCode!=0){
          string reason=stderr.Result;
          if(solidtime && (reason.Contains("10061") || reason.IndexOf("refused",StringComparison.OrdinalIgnoreCase)>=0))
            throw new IOException("Solidtime 本机连接未开启，请恢复 SSH 隧道后再记录。");
          if(solidtime)throw new IOException("无法读取 Solidtime 个人视图，请检查本机连接、只读授权和数据库状态。");
          if(reason.IndexOf("permission denied",StringComparison.OrdinalIgnoreCase)>=0 || reason.IndexOf("access is denied",StringComparison.OrdinalIgnoreCase)>=0)
            throw new IOException("当前 Windows 用户没有访问 Docker 或数据库的权限。");
          throw new IOException("无法读取 "+source.Name+"。请检查 Docker Desktop、容器 "+endpoint+" 和数据库连接。");
        }
        output=stdout.Result;
      }
      string[] required=solidtime?new[]{"calendar_activity","tasks","projects","task_history"}:sure?new[]{"transactions","entries","accounts","categories"}:new[]{"Repo","RepoSize","RepoFileCount"};
      var tables=new Dictionary<string,Item>(StringComparer.Ordinal);var json=new JavaScriptSerializer();
      using(var reader=new StringReader(output)){
        string line;while((line=reader.ReadLine())!=null){
          if(String.IsNullOrWhiteSpace(line))continue;
          var record=json.Deserialize<TableResult>(line);
          if(record==null || !required.Contains(record.Name) || !record.Count.HasValue || record.Count<0 ||
             !Regex.IsMatch(record.Hash??"", "^[a-f0-9]{64}$") || !Regex.IsMatch(record.Schema??"", "^(?:[a-f0-9]{32}|[a-f0-9]{64})$") ||
             (record.Name=="RepoFileCount" && (!record.Files.HasValue || record.Files<0)))
            throw new InvalidDataException("数据库返回的统计不完整。");
          tables.Add(record.Name,new Item{Count=record.Count.Value,Hash=record.Hash,Schema=record.Schema,Files=record.Files});
        }
      }
      if(tables.Count!=required.Length)throw new InvalidDataException("采集缺少业务表。");
      return tables;
    }
  }
}

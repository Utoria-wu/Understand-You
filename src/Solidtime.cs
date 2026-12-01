using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace DataControl {
  internal static class Solidtime {
    const string Key="SOLIDTIME_READONLY_DSN";
    static string ConnectionSetting(){
      string value=Environment.GetEnvironmentVariable(Key);
      if(!String.IsNullOrWhiteSpace(value))return value.Trim();
      string home=Environment.GetEnvironmentVariable("HERMES_HOME");
      string file=Path.Combine(String.IsNullOrWhiteSpace(home)?@"D:\Hermes":home,".env");
      if(File.Exists(file)){
        foreach(var line in File.ReadLines(file)){
          string setting=line.Trim();
          if(!setting.StartsWith(Key+"=",StringComparison.Ordinal))continue;
          value=setting.Substring(Key.Length+1).Trim();
          if(value.Length>=2 && (value[0]=='"' || value[0]=='\'') && value[value.Length-1]==value[0])
            value=value.Substring(1,value.Length-2);
          return value;
        }
      }
      throw new IOException("找不到 Solidtime 个人只读连接。请检查 Hermes 配置。");
    }
    static string Client(){
      string explicitPath=Environment.GetEnvironmentVariable("DATACONTROL_PSQL");
      if(!String.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath))return explicitPath;
      string installed=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"PostgreSQL");
      if(Directory.Exists(installed)){
        var client=Directory.GetDirectories(installed).Select(p=>Path.Combine(p,"bin","psql.exe")).FirstOrDefault(File.Exists);
        if(client!=null)return client;
      }
      const string local=@"F:\prj\SaaS\2026_Data_SaaS\.local\postgresql\pgsql\bin\psql.exe";
      if(File.Exists(local))return local;
      throw new IOException("找不到 PostgreSQL 客户端。可用 DATACONTROL_PSQL 指定 psql.exe。");
    }
    internal static ProcessStartInfo Start(){
      Uri address;
      if(!Uri.TryCreate(ConnectionSetting(),UriKind.Absolute,out address) || address.Scheme!="postgresql" ||
          address.Host!="127.0.0.1" || address.AbsolutePath!="/solidtime")throw new IOException("Solidtime 连接应指向本机的 solidtime 数据库。");
      var login=address.UserInfo.Split(new[]{':'},2);
      if(login.Length!=2 || Uri.UnescapeDataString(login[0])!="solidtime_hermes_ro" || login[1].Length==0)
        throw new IOException("请使用已有的 Solidtime 个人只读账号。");
      var start=new ProcessStartInfo(Client(),"-XAtqw -v ON_ERROR_STOP=1"){
        UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true
      };
      var env=start.EnvironmentVariables;
      env.Remove(Key);
      env["PGHOST"]=address.Host;
      env["PGHOSTADDR"]=address.Host;
      env["PGPORT"]=(address.Port>0?address.Port:5432).ToString();
      env["PGDATABASE"]="solidtime";
      env["PGUSER"]="solidtime_hermes_ro";
      env["PGPASSWORD"]=Uri.UnescapeDataString(login[1]);
      env["PGCONNECT_TIMEOUT"]="5";
      env["PGCLIENTENCODING"]="UTF8";
      env["PGAPPNAME"]="Data Control";
      return start;
    }
  }
}

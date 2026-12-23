using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Threading;
using Inventory;

internal static class AutomaticBackupTests {
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 [return:MarshalAs(UnmanagedType.Bool)]
 static extern bool CreateHardLink(string link,string existing,IntPtr ignored);
 static void Need(bool ok,string error){if(!ok)throw new Exception(error);}
 static string Hash(string path){using(var sha=SHA256.Create())using(var stream=File.OpenRead(path))return Convert.ToBase64String(sha.ComputeHash(stream));}
 static void Main(string[] args){
  if(args.Length==1){
   var child=Startup.Open(new[]{"--data-dir",args[0]});
   using(var lease=child.AcquireFileLock()){
    Console.WriteLine(lease==null?"held":"acquired");
   }
   return;
  }
  var root=Path.Combine(Path.GetTempPath(),"PartsDesk 自动备份测试-"+Guid.NewGuid().ToString("N"));
  var appDir=Path.Combine(root,"解压后的便携版");
  Directory.CreateDirectory(appDir);
  File.WriteAllText(Path.Combine(appDir,"PartsDesk.portable"),"PartsDesk.Portable.1\n");
  Need(Startup.DefaultHome(appDir)==Path.Combine(appDir,"Data"),"Portable startup must choose local Data");
  var home=Path.Combine(root,"正式合成库");
  Directory.CreateDirectory(home);
  File.WriteAllText(Path.Combine(home,".partsdesk-workbench-profile.pending-"+Guid.NewGuid().ToString("N")),"partial");
  var start=Startup.Open(new[]{"--data-dir",home});
  using(var lease=start.AcquireFileLock()){
   Need(lease!=null,"Initial lock not held");
   var p=new ProcessStartInfo{FileName=typeof(AutomaticBackupTests).Assembly.Location,Arguments="\""+home+"\"",
     UseShellExecute=false,RedirectStandardOutput=true,CreateNoWindow=true};
   using(var c=Process.Start(p)){
    Need(c.WaitForExit(7000),"Second process lock attempt stalled");
    Need(c.ExitCode==0&&c.StandardOutput.ReadToEnd().Trim()=="held","Second process incorrectly acquired lock");
   }
  }
  using(var reenter=start.AcquireFileLock())Need(reenter!=null,"Lease did not release");
  DateTime day=new DateTime(2025,1,1);
  string db=start.Database, folder=AutoBackup.Folder(db);long id;
  using(var store=new InventoryStore(db)) {
   Need(AutoBackup.Run(db,day)==AutomaticBackupState.Empty,"Empty should not make a daily copy");
   id=store.Add(new Part{Name="仅合成库存",QtyMode="exact",QtyExact=7,Box="A",Slot="01"});
   Need(AutoBackup.Run(db,day)==AutomaticBackupState.Saved,"First nonempty snapshot must save");
   string first=Directory.GetFiles(folder,"partsdesk-auto-????-??-??-*.db").Single();
   string original=Hash(first);
   store.Receive(id,store.ListParts(true).Single().Revision,5);
   Need(AutoBackup.Run(db,day)==AutomaticBackupState.UpToDate&&Hash(first)==original,"Same date rewrote snapshot");
   Need(AutoBackup.Run(db,day.AddDays(1))==AutomaticBackupState.Saved,"Next date must save new data");
   string second=Directory.GetFiles(folder,"partsdesk-auto-2025-01-02-*.db").Single();
   using(var disk=new InventoryStore(second))
    Need(disk.ListParts(true).Single().QtyExact==12&&disk.Query("SELECT * FROM oplog").Count==2,"Snapshot missed committed stock or ledger");
   string manual=Path.Combine(folder,"partsdesk-auto-2000-01-01.db");store.Backup(manual);
   for(int i=2;i<33;i++)Need(AutoBackup.Run(db,day.AddDays(i))==AutomaticBackupState.Saved,"Expected daily copy "+i);
   var former=Directory.GetFiles(folder,"partsdesk-auto-????-??-??-*.db").OrderBy(x=>x,StringComparer.Ordinal).ToArray();
   Need(former.Length==30&&File.Exists(manual)&&!File.Exists(first),"Retention must preserve manual and keep 30");
  }
  string alias=Path.Combine(home,"aliased-synthetic.db");
  Need(CreateHardLink(alias,db,IntPtr.Zero),"Cannot create an isolated hard link fixture");
  bool refusedAlias=false;
  try{InventoryStore.ConfirmSingleDatabaseLink(db);}catch(IOException){refusedAlias=true;}
  finally{File.Delete(alias);}
  Need(refusedAlias,"Could not reject a hard-linked database");
  InventoryStore.ConfirmSingleDatabaseLink(db);
  var before=Directory.GetFiles(folder,"partsdesk-auto-????-??-??-*.db").OrderBy(x=>x,StringComparer.Ordinal).ToArray();
  string savedDb=db+".test-held";
  File.Move(db,savedDb);
  try{
   bool failed=false;try{AutoBackup.Run(db,day.AddDays(33));}catch(InvalidOperationException){failed=true;}
   Need(failed,"Missing source should not succeed");
   Need(Directory.GetFiles(folder,"partsdesk-auto-????-??-??-*.db").OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual(before),
      "Snapshot failure changed prior copies");
  }finally{File.Move(savedDb,db);}
  bool rejected=false;try{AutoBackup.Run(Path.Combine(home,"demo.db"),day);}catch(ArgumentException){rejected=true;}
  Need(rejected,"Demo backup isolation");
  foreach(string kind in new[]{"cabinet","project","box","combined"}){
   var boxStart=Startup.Open(new[]{"--data-dir",Path.Combine(root,"empty-stock-"+kind)});
   long? cabinet=null,project=null;
   using(var s=new InventoryStore(boxStart.Database)){
    if(kind=="cabinet"||kind=="combined")cabinet=s.AddCabinet("只有柜盒的库",3,4);
    if(kind=="project"||kind=="combined")project=s.AddBoxProject("维修项目","不能遗漏");
    if(kind=="box"||kind=="combined")s.AddStorageBox(new StorageBox{Code="ONLY-BOX",Name="无库存盒",Source="采购",CabinetId=cabinet,ProjectId=project,Row=cabinet.HasValue?2:0,Column=cabinet.HasValue?2:0,Span=2});
    Need(s.ListParts(true).Count==0&&s.Query("SELECT * FROM oplog").Count==0,"Box-only fixture unexpectedly contains stock");
    Need(AutoBackup.Run(boxStart.Database,day)==AutomaticBackupState.Saved,"Box-only state skipped daily backup: "+kind);
   }
   string snapshot=Directory.GetFiles(AutoBackup.Folder(boxStart.Database),"partsdesk-auto-????-??-??-*.db").Single();
   string restored=Path.Combine(Path.GetDirectoryName(boxStart.Database),"restored.db"),previous=Path.Combine(Path.GetDirectoryName(boxStart.Database),"previous.db");
   using(var s=new InventoryStore(restored)){}
   InventoryStore.RestoreBackup(snapshot,restored,previous);
   using(var s=new InventoryStore(restored)){
    Need(s.ListParts(true).Count==0&&s.ListCabinets().Count==(cabinet.HasValue?1:0)&&s.ListBoxProjects().Count==(project.HasValue?1:0),"Automatic backup lost cabinet/project-only state: "+kind);
    Need(s.ListStorageBoxes().Count==((kind=="box"||kind=="combined")?1:0),"Automatic backup lost boxes: "+kind);
    if(kind=="combined"){var b=s.ListStorageBoxes().Single();Need(b.CabinetId==cabinet&&b.ProjectId==project&&b.Row==2&&b.Column==2&&b.Span==2,"Automatic backup lost box placement/association");}
   }
  }
  Console.WriteLine("PASS: portable path, real cross-process lock, SQLite stock+ledger snapshot, same-day immutable, next-day freshness, 30 copies, failure preserves old, demo isolation");
  Console.WriteLine("PASS: cabinet-only, project-only, box-only and combined empty-stock automatic snapshots and full-state restore");
 }
}

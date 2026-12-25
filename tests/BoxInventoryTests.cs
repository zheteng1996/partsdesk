using System;
using System.IO;
using System.Linq;
using System.Threading;
using Inventory;

class BoxInventoryTests {
 static void Assert(bool ok,string test){if(!ok)throw new Exception(test);}
 static void Reject(Action action,string test){try{action();}catch(ArgumentException){return;}catch(InvalidOperationException){return;}catch(InvalidDataException){return;}throw new Exception("Expected rejection: "+test);}
 static StorageBox Box(string code,long? cabinet,int row,int column,int span){return new StorageBox{Code=code,Name="收纳盒",Source="打印",Size="70 x 70 mm",Note="备注",CabinetId=cabinet,Row=row,Column=column,Span=span};}
 static void Legacy(string path,int version){
  using(var s=new InventoryStore(path)){
   long id=s.Add(new Part{Name="普通物品",Box=" legacy-a ",Slot="旧格",QtyExact=7,Note="原始备注"});
   s.Execute("INSERT INTO alias(part_id,field,pattern) VALUES(?,?,?)",id,"name","旧别名");
   LegacyAl26Fixture.RemoveTables(s);
   s.Execute("DROP TABLE controller_task");s.Execute("DROP TABLE controller_cabinet");s.Execute("DROP TABLE storage_box");s.Execute("DROP TABLE cabinet");s.Execute("DROP TABLE box_project");
   if(version==0){s.Execute("DROP INDEX idx_part_catalog");s.Execute("ALTER TABLE part DROP COLUMN catalog_id");s.Execute("ALTER TABLE part DROP COLUMN archived");s.Execute("ALTER TABLE part DROP COLUMN revision");}
   s.Execute("PRAGMA user_version="+version);
  }
 }
 static void Main(){try{Run();}catch(Exception e){Console.Error.WriteLine(e.GetType().Name+": "+e.Message);Console.Error.WriteLine(e.StackTrace);Environment.ExitCode=1;}}
 static void Run(){
  string root=Path.Combine(Path.GetTempPath(),"partsdesk-box-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
  try {
   string path=Path.Combine(root,"boxes.db"),backup=Path.Combine(root,"backup.db"),dest=Path.Combine(root,"dest.db"),rollback=Path.Combine(root,"rollback.db");
   long cabinet,project,first,part,second;
   using(var s=new InventoryStore(path)){
    Assert((long)s.Query("PRAGMA user_version")[0]["user_version"]==InventoryStore.CurrentSchemaVersion,"new schema version");
    Reject(()=>s.AddCabinet("bad",17,1),"cabinet over 16 rows");Reject(()=>s.AddCabinet("bad",0,1),"zero rows");
    cabinet=s.AddCabinet("轻型柜",2,4);project=s.AddBoxProject("台灯维修","电路及外壳");
    var a=Box(" a-01 ",cabinet,1,1,2);a.ProjectId=project;first=s.AddStorageBox(a);
    Assert(a.Code=="A-01"&&a.Id==first&&a.Revision==0,"create return values");
    var b=Box("B-02",cabinet,1,3,1);second=s.AddStorageBox(b);
    Reject(()=>s.AddStorageBox(Box("collision",cabinet,1,2,2)),"overlap both widths");
    Reject(()=>s.AddStorageBox(Box("reverse",cabinet,1,2,1)),"single intersects second half");
    Reject(()=>s.AddStorageBox(Box("edge",cabinet,2,4,2)),"double outside cabinet");
    Reject(()=>s.AddStorageBox(Box("badrow",cabinet,3,1,1)),"row outside cabinet");
    Reject(()=>s.AddStorageBox(Box("unknown",999,1,1,1)),"missing cabinet");
    var missingProject=Box("project",null,0,0,1);missingProject.ProjectId=999;
    Reject(()=>s.AddStorageBox(missingProject),"missing project");
    Reject(()=>s.AddStorageBox(Box("a-01",null,0,0,1)),"normalized duplicate code");
    Reject(()=>s.AddStorageBox(Box("不支持",null,0,0,1)),"ASCII code");
    Reject(()=>s.AddStorageBox(Box("",null,0,0,1)),"empty code");
    Reject(()=>s.AddStorageBox(Box("unplaced",null,1,0,1)),"unplaced row");
    Reject(()=>s.AddStorageBox(Box("wide",null,0,0,3)),"width three");
    var invalid=Box("source",null,0,0,1);invalid.Source="赠送";Reject(()=>s.AddStorageBox(invalid),"source enum");
    invalid=Box("length",null,0,0,1);invalid.Note=new string('x',501);Reject(()=>s.AddStorageBox(invalid),"note length");
    Assert(s.ListStorageBoxes().Count==2,"failed creations leaked boxes");
    using(var left=new InventoryStore(path))using(var right=new InventoryStore(path))using(var start=new ManualResetEvent(false)){
     int saved=0,blocked=0;Exception unexpected=null;
     ThreadStart compete=delegate{start.WaitOne();try{var connection=Thread.CurrentThread.Name=="left"?left:right;connection.AddStorageBox(Box("CONCURRENT-"+Thread.CurrentThread.Name,cabinet,1,4,1));Interlocked.Increment(ref saved);}catch(InvalidOperationException){Interlocked.Increment(ref blocked);}catch(Exception e){unexpected=e;}};
     var t1=new Thread(compete){Name="left"};var t2=new Thread(compete){Name="right"};t1.Start();t2.Start();start.Set();
     Assert(t1.Join(10000)&&t2.Join(10000),"concurrent placement timed out");
     Assert(saved==1&&blocked==1&&unexpected==null,"concurrent slot claimed more than once");
     var winner=s.ListStorageBoxes().Single(x=>x.Code.StartsWith("CONCURRENT-"));s.DeleteStorageBox(winner.Id,winner.Revision);
    }
    var failed=s.GetStorageBox(first);failed.Name="不应保存";failed.Column=2;
    Reject(()=>s.UpdateStorageBox(failed),"move collision rolls back all fields");
    Assert(s.GetStorageBox(first).Name=="收纳盒"&&s.GetStorageBox(first).Column==1&&s.GetStorageBox(first).Revision==0,"failed update atomicity");
    var renamed=s.GetStorageBox(first);renamed.Code="RENAMED";Reject(()=>s.UpdateStorageBox(renamed),"immutable box code");
    part=s.Add(new Part{Name="小螺丝",Box=" \ta-01\t ",Slot="内袋",QtyExact=12,Note="不要改动"});
    var original=s.GetPart(part);int history=s.Query("SELECT * FROM oplog").Count;
    using(var other=new InventoryStore(path)){
     var stale=other.GetStorageBox(first);var moved=s.GetStorageBox(first);moved.Row=2;moved.Column=2;s.UpdateStorageBox(moved);
     Assert(moved.Revision==1,"update returns revision");
     stale.Name="过期修改";Reject(()=>other.UpdateStorageBox(stale),"stale revision across connections");
     Reject(()=>other.DeleteStorageBox(first,0),"stale delete");
     Reject(()=>other.AddStorageBox(Box("race",cabinet,2,3,1)),"second connection sees occupied cell");
    }
    var after=s.GetPart(part);
    Assert(after.Box==original.Box&&after.Slot==original.Slot&&after.Note==original.Note&&after.QtyExact==original.QtyExact&&after.Revision==original.Revision&&after.UpdatedAt==original.UpdatedAt&&s.Query("SELECT * FROM oplog").Count==history,"box move mutated stock or movement history");
    Reject(()=>s.DeleteStorageBox(first,1),"delete with live stock");s.Archive(part);
    Reject(()=>s.DeleteStorageBox(first,1),"delete with archived stock, trim and case insensitive");
    var unplaced=s.GetStorageBox(second);unplaced.CabinetId=null;unplaced.Row=0;unplaced.Column=0;unplaced.Span=2;s.UpdateStorageBox(unplaced);
    Assert(s.GetStorageBox(second).Span==2,"unplaced keeps double span");
    long adoptedPart=s.Add(new Part{Name="旧物件",Box=" OLD-BOX ",QtyMode="presence"});
    var adopted=Box("old-box",null,0,0,1);s.AddStorageBox(adopted);
    Assert(s.GetPart(adoptedPart).Box==" OLD-BOX ","adoption rewrote old inventory");
    Reject(()=>s.DeleteStorageBox(adopted.Id,0),"adopted code protects existing stock");
    long disposable=s.AddStorageBox(Box("temporary",null,0,0,1));s.DeleteStorageBox(disposable,0);Reject(()=>s.GetStorageBox(disposable),"empty box delete");
    var maxRevision=Box("REV-LIMIT",null,0,0,1);s.AddStorageBox(maxRevision);s.Execute("UPDATE storage_box SET revision=? WHERE id=?",long.MaxValue,maxRevision.Id);maxRevision=s.GetStorageBox(maxRevision.Id);maxRevision.Name="不能溢出";
    Reject(()=>s.UpdateStorageBox(maxRevision),"box revision overflow");Assert(s.GetStorageBox(maxRevision.Id).Revision==long.MaxValue&&s.GetStorageBox(maxRevision.Id).Name=="收纳盒","revision overflow mutated box");s.DeleteStorageBox(maxRevision.Id,long.MaxValue);
    s.Backup(backup);
   }
   using(var s=new InventoryStore(path)){
    Assert(s.ListCabinets().Single().Rows==2&&s.ListBoxProjects().Single().Note=="电路及外壳","cabinet/project persistence");
    var a=s.GetStorageBox(first);Assert(a.CabinetId==cabinet&&a.ProjectId==project&&a.Row==2&&a.Column==2&&a.Span==2&&a.Revision==1,"box persistence");
    Assert(s.GetPart(part).Archived,"archived stock persistence");
   }
   InventoryStore.InspectBackup(backup);
   using(var s=new InventoryStore(dest)){s.AddCabinet("将被回退保存",1,1);}
   InventoryStore.RestoreBackup(backup,dest,rollback);
   using(var s=new InventoryStore(dest)){Assert(s.ListStorageBoxes().Count==3&&s.GetStorageBox(first).ProjectId==project&&s.GetPart(part).QtyExact==12,"restore full box state");}
   using(var s=new InventoryStore(rollback)){Assert(s.ListCabinets().Single().Name=="将被回退保存"&&s.ListStorageBoxes().Count==0,"restore retained prior cabinet state");}
   foreach(int version in new[]{0,1}){
    string legacy=Path.Combine(root,"v"+version+".db"), restored=Path.Combine(root,"restored-v"+version+".db"), previous=Path.Combine(root,"previous-v"+version+".db");Legacy(legacy,version);
    byte[] before=File.ReadAllBytes(legacy);InventoryStore.InspectBackup(legacy);
    using(var s=new InventoryStore(restored)){}
    InventoryStore.RestoreBackup(legacy,restored,previous);
    Assert(File.ReadAllBytes(legacy).SequenceEqual(before),"old restore source changed");
    using(var s=new InventoryStore(restored)){Assert(s.ListParts().Single().Box==" legacy-a "&&s.ListStorageBoxes().Count==0,"old restore migrated");}
    using(var s=new InventoryStore(legacy)){
     Assert((long)s.Query("PRAGMA user_version")[0]["user_version"]==InventoryStore.CurrentSchemaVersion,"old schema upgrade");
     var p=s.ListParts().Single();Assert(p.QtyExact==7&&p.Box==" legacy-a "&&p.Slot=="旧格"&&p.Note=="原始备注"&&p.CatalogId==p.Id&&s.Query("SELECT * FROM alias").Count==1,"migration preserves old stock");
     s.AddStorageBox(Box("LEGACY-A",null,0,0,1));
    }
    var snapshots=Directory.GetFiles(root,"v"+version+".db.before-box-v2-*.db");Assert(snapshots.Length==1,"missing migration snapshot");
    InventoryStore.InspectBackup(snapshots[0]);byte[] snapshot=File.ReadAllBytes(snapshots[0]);
    Assert(snapshot.Skip(60).Take(4).SequenceEqual(before.Skip(60).Take(4)),"snapshot already migrated schema version");
    string verifySnapshot=Path.Combine(root,"verify-snapshot-v"+version+".db");File.Copy(snapshots[0],verifySnapshot);
    using(var s=new InventoryStore(verifySnapshot)){var p=s.ListParts().Single();Assert(p.Box==" legacy-a "&&p.QtyExact==7&&p.Note=="原始备注"&&s.Query("SELECT * FROM alias").Count==1&&s.Query("SELECT * FROM oplog").Count==1&&s.ListStorageBoxes().Count==0,"snapshot lost original state");}
    using(var s=new InventoryStore(legacy)){Assert(s.ListStorageBoxes().Count==1,"reopen after legacy adoption");}
    Assert(Directory.GetFiles(root,"v"+version+".db.before-box-v2-*.db").Length==1&&File.ReadAllBytes(snapshots[0]).SequenceEqual(snapshot),"reopening created or overwrote migration snapshot");
   }
   string future=Path.Combine(root,"future.db");using(var s=new InventoryStore(future)){s.Add(new Part{Name="future",QtyExact=1});s.Execute("PRAGMA user_version=5");}
   var futureBytes=File.ReadAllBytes(future);Reject(()=>{using(var s=new InventoryStore(future)){}},"future open");
   Assert(File.ReadAllBytes(future).SequenceEqual(futureBytes)&&Directory.GetFiles(root,"future.db.before-box-v2-*.db").Length==0,"future schema mutated or snapshotted");
   string bad=Path.Combine(root,"bad.db");File.Copy(backup,bad);
   using(var s=new InventoryStore(bad)){s.Execute("UPDATE storage_box SET cabinet_id=?,row=2,column=2,span=1 WHERE id=?",cabinet,second);}
   Reject(()=>InventoryStore.InspectBackup(bad),"backup overlap validation");
   Reject(()=>InventoryStore.RestoreBackup(bad,dest,Path.Combine(root,"bad-rollback.db")),"invalid new state restore");
   using(var s=new InventoryStore(dest)){Assert(s.GetStorageBox(second).CabinetId==null,"failed restore changed destination");}
   string incomplete=Path.Combine(root,"incomplete.db");File.Copy(backup,incomplete);
   using(var s=new InventoryStore(incomplete)){s.Execute("DROP TABLE storage_box");}
   Reject(()=>InventoryStore.InspectBackup(incomplete),"v2 missing box table");
   string[] corruptions={"UPDATE cabinet SET rows=17","UPDATE storage_box SET revision=-1","UPDATE storage_box SET revision=0.5","UPDATE storage_box SET code='lowercase' WHERE id="+first,"UPDATE storage_box SET source='未知' WHERE id="+first,"UPDATE storage_box SET note=replace(hex(zeroblob(251)),'0','x') WHERE id="+first,"UPDATE storage_box SET project_id=999 WHERE id="+first,"UPDATE storage_box SET column=4 WHERE id="+first};
   for(int i=0;i<corruptions.Length;i++){
    string invalidBackup=Path.Combine(root,"invalid-rule-"+i+".db");File.Copy(backup,invalidBackup);
    using(var s=new InventoryStore(invalidBackup)){s.Execute("PRAGMA ignore_check_constraints=ON");s.Execute("PRAGMA foreign_keys=OFF");s.Execute(corruptions[i]);}
    Reject(()=>InventoryStore.InspectBackup(invalidBackup),"v2 data rule "+i);
   }
   Console.WriteLine("PASS box cabinets/projects, double-span collisions/bounds, atomic moves, stale revisions, stock identity preservation, archived-stock deletion guard, reopen, validated restore, v0/v1 snapshot migrations and future version refusal.");
  } finally {Directory.Delete(root,true);}
 }
}

using System;
using System.IO;
using System.Linq;
using System.Threading;
using Inventory;

class ControllerTaskTests {
 static void Assert(bool ok,string what){if(!ok)throw new Exception(what);}
 static void Reject(Action a,string what){try{a();}catch(ArgumentException){return;}catch(InvalidOperationException){return;}catch(InvalidDataException){return;}throw new Exception("Expected rejection: "+what);}
 static void Main(){try{Run();}catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;}}
 static void Run(){
  string root=Path.Combine(Path.GetTempPath(),"partsdesk-controller-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
  try{
   string live=Path.Combine(root,"live.db"),backup=Path.Combine(root,"backup.db"),dest=Path.Combine(root,"dest.db"),rollback=Path.Combine(root,"rollback.db");
   long boxId,partId,cabinet;string id;
   using(var s=new InventoryStore(live)){
    cabinet=s.AddControllerCabinet("机械柜","C03-A144");
    Assert(s.ListCabinets().Single().Rows==16&&s.ControllerCabinetPrefix(cabinet)=="C03-A144","atomic cabinet binding");
    int n=s.ListCabinets().Count;Reject(()=>s.AddControllerCabinet("duplicate","C03-A144"),"duplicate prefix");Assert(s.ListCabinets().Count==n,"failed atomic creation rolled back");
    var box=new StorageBox{Code="B-001",Name="样盒",Source="打印",Span=1,CabinetId=cabinet,Row=11,Column=7};boxId=s.AddStorageBox(box);
    partId=s.Add(new Part{Name="零件",Box=box.Code,QtyMode="exact",QtyExact=8});
    var task=s.StartControllerTask(boxId,partId);id=task.Id;
    Assert(task.Location=="C03-A144-R06-C07"&&task.State=="fetching","bottom-up physical mapping");
    Reject(()=>s.StartControllerTask(boxId,partId),"only one active task per cabinet");
    box=s.GetStorageBox(boxId);box.Row=10;Reject(()=>s.UpdateStorageBox(box),"active box cannot move");
    s.ControllerFault(id,"模拟断线");Assert(s.GetControllerTask(id).PreviousState=="fetching","phase retained on fault");
    Reject(()=>s.StartControllerTask(boxId,partId),"fault retains lock");Reject(()=>s.ControllerArrived(id),"fault cannot advance");
    s.ResumeControllerTask(id);s.ControllerArrived(id);s.ControllerArrived(id);
    Reject(()=>s.RequestControllerReturn(id,true,true),"must confirm quantity");
    Exception failureA=null,failureB=null;
    var a=new Thread(()=>{try{using(var other=new InventoryStore(live))other.ConfirmControllerQuantity(id,3);}catch(Exception ex){failureA=ex;}});
    var b=new Thread(()=>{try{using(var other=new InventoryStore(live))other.ConfirmControllerQuantity(id,3);}catch(Exception ex){failureB=ex;}});
    a.Start();b.Start();a.Join();b.Join();if(failureA!=null)throw failureA;if(failureB!=null)throw failureB;
    s.ConfirmControllerQuantity(id,3);
    Assert(s.GetPart(partId).QtyExact==5&&s.Query("SELECT id FROM oplog WHERE batch_id=? AND action='issue'",id).Count==1,"repeated confirm charged once");
    Reject(()=>s.ConfirmControllerQuantity(id,2),"different retry amount");
    Reject(()=>s.RequestControllerReturn(id,true,false),"door must be locked");
    s.RequestControllerReturn(id,true,true);s.ControllerFault(id,"模拟归位失败");
    Assert(s.GetControllerTask(id).Quantity==3&&s.GetPart(partId).QtyExact==5&&s.GetControllerTask(id).PreviousState=="returning","fault preserves posted movement and phase");
    s.Backup(backup);
   }
   using(var s=new InventoryStore(live)){
    Assert(s.GetControllerTask(id).State=="faulted"&&s.GetPart(partId).QtyExact==5,"restart preserves unfinished fault");
    s.ResumeControllerTask(id);s.RequestControllerReturn(id,true,true);s.ControllerReturned(id);s.ControllerReturned(id);s.ConfirmControllerQuantity(id,3);
    Assert(s.GetControllerTask(id).State=="completed"&&s.GetPart(partId).QtyExact==5,"completed retries remain idempotent");
    var box=s.GetStorageBox(boxId);box.Row=10;s.UpdateStorageBox(box);
   }
   using(var s=new InventoryStore(dest)){}InventoryStore.RestoreBackup(backup,dest,rollback);
   using(var s=new InventoryStore(dest)){Assert(s.GetControllerTask(id).State=="faulted"&&s.GetControllerTask(id).Location=="C03-A144-R06-C07"&&s.GetPart(partId).QtyExact==5,"v3 restore retains task and stock");}
   // Upgrade a v3 cabinet with an outstanding, already-posted pick before creating an AL26B cabinet.
   string previous=Path.Combine(root,"controller-v3.db");
   File.Copy(backup,previous);
   using(var s=new InventoryStore(previous)){
    LegacyAl26Fixture.RemoveTables(s);
    s.Execute("PRAGMA user_version=3");
   }
   using(var s=new InventoryStore(previous)){
    var pending=s.GetControllerTask(id);
    Assert(pending.State=="faulted"&&pending.Quantity==3&&s.GetPart(partId).QtyExact==5,"v3 migration retains fault, reservation and debit");
    var dual=s.AddAl26Cabinet("新增双盘柜","LAB-01");
    Assert(s.Al26CabinetPrefix(dual)=="LAB-01","upgraded database can add AL26B");
    Reject(()=>s.BindControllerCabinet(cabinet,"LAB-01"),"controller ID shared across cabinet types");
   }
   Assert(Directory.GetFiles(root,"controller-v3.db.before-al26-v4-*.db").Length==1,"v3 migration snapshot");
   string invalid=Path.Combine(root,"invalid.db");File.Copy(backup,invalid);
   using(var s=new InventoryStore(invalid))s.Execute("UPDATE controller_task SET quantity=2 WHERE id=?",id);
   Reject(()=>InventoryStore.InspectBackup(invalid),"task quantity and issue ledger disagree");
   string old=Path.Combine(root,"old-v2.db"),oldBackup=Path.Combine(root,"old-backup.db"),oldRestored=Path.Combine(root,"old-restored.db"),oldRollback=Path.Combine(root,"old-rollback.db");
   long oldCabinet,oldBox,oldPart;
   using(var s=new InventoryStore(old)){
    oldCabinet=s.AddCabinet("旧柜",6,4);oldBox=s.AddStorageBox(new StorageBox{Code="OLD",Name="旧盒",Source="采购",Span=1,CabinetId=oldCabinet,Row=2,Column=2});oldPart=s.Add(new Part{Name="旧物品",Box="OLD",QtyExact=4});
    LegacyAl26Fixture.RemoveTables(s);
    s.Execute("DROP TABLE controller_task");s.Execute("DROP TABLE controller_cabinet");s.Execute("PRAGMA foreign_keys=OFF");
    s.Execute("CREATE TABLE cabinet_v2(id INTEGER PRIMARY KEY AUTOINCREMENT,name TEXT NOT NULL CHECK(length(trim(name)) BETWEEN 1 AND 80),rows INTEGER NOT NULL CHECK(rows BETWEEN 1 AND 12),columns INTEGER NOT NULL CHECK(columns BETWEEN 1 AND 12))");
    s.Execute("INSERT INTO cabinet_v2 SELECT * FROM cabinet");s.Execute("DROP TABLE cabinet");s.Execute("ALTER TABLE cabinet_v2 RENAME TO cabinet");s.Execute("PRAGMA user_version=2");s.Backup(oldBackup);
   }
   InventoryStore.InspectBackup(oldBackup);using(var s=new InventoryStore(oldRestored)){}InventoryStore.RestoreBackup(oldBackup,oldRestored,oldRollback);
   using(var s=new InventoryStore(oldRestored))Assert(s.GetStorageBox(oldBox).CabinetId==oldCabinet&&s.GetPart(oldPart).QtyExact==4,"v2 backup restores and upgrades");
   using(var s=new InventoryStore(old))Assert(s.GetStorageBox(oldBox).CabinetId==oldCabinet&&s.GetPart(oldPart).QtyExact==4&&(long)s.Query("PRAGMA user_version")[0]["user_version"]==InventoryStore.CurrentSchemaVersion,"v2 in-place upgrade preserves foreign keys");
   Assert(Directory.GetFiles(root,"old-v2.db.before-controller-v3-*.db").Length==1,"v2 migration backup created once");
   Console.WriteLine("PASS: 16x9 cabinet mapping, atomic binding, one active job, lock/fault/restart, exact-once debit, door gate, retry, v2 migration and v3 restore.");
  } finally {Directory.Delete(root,true);}
 }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Inventory {
public sealed class ControllerTask {
 public string Id,BoxCode,Location,State,PreviousState,Error,CreatedAt,UpdatedAt;
 public long BoxId,CabinetId,PartId;
 public long? Quantity;
}
public sealed partial class InventoryStore {
 void ControllerSchema(){
  long version=(long)Query("PRAGMA user_version")[0]["user_version"];
  if(version<3){
   // Keep the original name so existing storage_box foreign keys retain their target.
   Execute("CREATE TABLE cabinet_v3(id INTEGER PRIMARY KEY AUTOINCREMENT,name TEXT NOT NULL CHECK(length(trim(name)) BETWEEN 1 AND 80),rows INTEGER NOT NULL CHECK(rows BETWEEN 1 AND 16),columns INTEGER NOT NULL CHECK(columns BETWEEN 1 AND 12))");
   Execute("INSERT INTO cabinet_v3(id,name,rows,columns) SELECT id,name,rows,columns FROM cabinet");
   Execute("DROP TABLE cabinet");
   Execute("ALTER TABLE cabinet_v3 RENAME TO cabinet");
   Execute("CREATE TABLE controller_cabinet(cabinet_id INTEGER PRIMARY KEY REFERENCES cabinet(id),prefix TEXT NOT NULL UNIQUE)");
   Execute("CREATE TABLE controller_task(id TEXT PRIMARY KEY,box_id INTEGER NOT NULL,cabinet_id INTEGER NOT NULL,box_code TEXT NOT NULL,location TEXT NOT NULL,part_id INTEGER NOT NULL,state TEXT NOT NULL,previous_state TEXT NOT NULL DEFAULT '',error TEXT NOT NULL DEFAULT '',quantity INTEGER,created_at TEXT NOT NULL,updated_at TEXT NOT NULL)");
   Execute("CREATE UNIQUE INDEX idx_controller_active_box ON controller_task(box_id) WHERE state<>'completed'");
   Execute("CREATE UNIQUE INDEX idx_controller_active_cabinet ON controller_task(cabinet_id) WHERE state<>'completed'");
   Execute("PRAGMA user_version=3");
  }
  ValidateControllerSchema(this);
 }
 static string ControllerPrefix(string prefix){
  prefix=(prefix??"").Trim().ToUpperInvariant();
  if(!Regex.IsMatch(prefix,@"\A[A-Z0-9]+(?:-[A-Z0-9]+)*\z")||prefix.Length>32)throw new ArgumentException("柜控代号须为 1–32 位字母、数字及连接号。");
  return prefix;
 }
 void BindCabinetInTransaction(long cabinetId,string prefix){
  var cabinet=ListCabinets().SingleOrDefault(c=>c.Id==cabinetId);
  if(cabinet==null||cabinet.Rows!=16||cabinet.Columns!=9)throw new InvalidOperationException("受控柜必须是 16 层 × 9 列。");
  if(Query("SELECT id FROM controller_task WHERE cabinet_id=? AND state<>'completed' LIMIT 1",cabinetId).Count!=0)throw new InvalidOperationException("柜子有未结束任务，不能更改绑定。");
  var existing=Query("SELECT cabinet_id FROM controller_cabinet WHERE prefix=? AND cabinet_id<>?",prefix,cabinetId);
  if(existing.Count!=0||Query("SELECT cabinet_id FROM al26_cabinet WHERE prefix=?",prefix).Count!=0)throw new InvalidOperationException("柜控代号已绑定其他柜子。");
  Execute("INSERT OR REPLACE INTO controller_cabinet(cabinet_id,prefix) VALUES(?,?)",cabinetId,prefix);
 }
 public long AddControllerCabinet(string name,string prefix){
  name=BoxText((name??"").Trim(),80,"柜名",true);prefix=ControllerPrefix(prefix);long id=0;
  Transaction(delegate{Execute("INSERT INTO cabinet(name,rows,columns) VALUES(?,16,9)",name);id=N(Query("SELECT last_insert_rowid() AS id")[0],"id").Value;BindCabinetInTransaction(id,prefix);});return id;
 }
 public void BindControllerCabinet(long cabinetId,string prefix){prefix=ControllerPrefix(prefix);Transaction(delegate{BindCabinetInTransaction(cabinetId,prefix);});}
 public string ControllerCabinetPrefix(long cabinetId){var rows=Query("SELECT prefix FROM controller_cabinet WHERE cabinet_id=?",cabinetId);return rows.Count==0?null:S(rows[0],"prefix");}
 bool BoxHasActiveControllerTask(long boxId){return Query("SELECT id FROM controller_task WHERE box_id=? AND state<>'completed' LIMIT 1",boxId).Count!=0;}
 static ControllerTask DecodeControllerTask(Dictionary<string,object> r){return new ControllerTask{Id=S(r,"id"),BoxId=N(r,"box_id").Value,CabinetId=N(r,"cabinet_id").Value,BoxCode=S(r,"box_code"),Location=S(r,"location"),PartId=N(r,"part_id").Value,State=S(r,"state"),PreviousState=S(r,"previous_state"),Error=S(r,"error"),Quantity=N(r,"quantity"),CreatedAt=S(r,"created_at"),UpdatedAt=S(r,"updated_at")};}
 public List<ControllerTask> ListControllerTasks(){return Query("SELECT * FROM controller_task ORDER BY created_at DESC,id DESC").Select(DecodeControllerTask).ToList();}
 public ControllerTask GetControllerTask(string id){var rows=Query("SELECT * FROM controller_task WHERE id=?",id??"");if(rows.Count!=1)throw new InvalidOperationException("任务不存在。");return DecodeControllerTask(rows[0]);}
 public ControllerTask StartControllerTask(long boxId,long partId){
  string id=Guid.NewGuid().ToString("N");
  Transaction(delegate{
   var box=GetStorageBox(boxId);if(!box.CabinetId.HasValue||box.Span!=1)throw new InvalidOperationException("自动取盒仅支持已放入受控柜的单宽盒。");
   var cabinet=ListCabinets().Single(c=>c.Id==box.CabinetId.Value);var prefix=ControllerCabinetPrefix(cabinet.Id);
   if(prefix==null||cabinet.Rows!=16||cabinet.Columns!=9)throw new InvalidOperationException("盒子所在柜未绑定 16×9 柜控。");
   if(Query("SELECT id FROM controller_task WHERE cabinet_id=? AND state<>'completed'",cabinet.Id).Count!=0)throw new InvalidOperationException("此柜有未结束任务，请先处理。");
   var part=GetPart(partId);if(part.Archived||part.QtyMode!="exact"||!part.QtyExact.HasValue||part.QtyExact.Value<0||!SameSite(part.Box,box.Code))throw new InvalidOperationException("请选择盒内有精确数量的有效库存。");
   string location=prefix+"-R"+(17-box.Row).ToString("00",CultureInfo.InvariantCulture)+"-C"+box.Column.ToString("00",CultureInfo.InvariantCulture);
   string now=Now();Execute("INSERT INTO controller_task(id,box_id,cabinet_id,box_code,location,part_id,state,previous_state,error,quantity,created_at,updated_at) VALUES(?,?,?,?,?,?,'fetching','','',NULL,?,?)",id,box.Id,cabinet.Id,box.Code,location,part.Id,now,now);
  });return GetControllerTask(id);
 }
 public void ControllerArrived(string id){Transaction(delegate{var t=GetControllerTask(id);if(t.State=="at_port"||t.State=="returning"||t.State=="completed")return;if(t.State!="fetching")throw new InvalidOperationException("任务当前不能标记到达。");Execute("UPDATE controller_task SET state='at_port',updated_at=? WHERE id=?",Now(),id);});}
 public void ConfirmControllerQuantity(string id,long qty){
  if(qty<0||qty>Int32.MaxValue)throw new ArgumentOutOfRangeException("qty","实际数量须为非负整数。");
  Transaction(delegate{
   var task=GetControllerTask(id);
   if(task.Quantity.HasValue){if(task.Quantity.Value!=qty)throw new InvalidOperationException("该任务已确认其他数量，不能重复记账。");return;}
   if(task.State!="at_port")throw new InvalidOperationException("盒子到达取物口后才能确认数量。");
   var part=GetPart(task.PartId);if(part.Archived||part.QtyMode!="exact"||!part.QtyExact.HasValue||!SameSite(part.Box,task.BoxCode))throw new InvalidOperationException("库存已变更，请先核对。");
   if(qty>part.QtyExact.Value)throw new InvalidOperationException("实际数量超过库存。");
   if(qty>0)ApplyMovement(part,-qty,id,"issue");else LogMovement(id,"issue",part.Id,0,LocationSnapshot(part.Box,part.Slot));
   Match(Execute("UPDATE controller_task SET quantity=?,updated_at=? WHERE id=? AND quantity IS NULL AND state='at_port'",qty,Now(),id));
  });
 }
 public void RequestControllerReturn(string id,bool doorClosed,bool doorLocked){
  if(!doorClosed||!doorLocked)throw new InvalidOperationException("等待柜控确认门关闭并锁好。");
  Transaction(delegate{var t=GetControllerTask(id);if(t.State=="returning"||t.State=="completed")return;if(t.State!="at_port"||!t.Quantity.HasValue)throw new InvalidOperationException("请先在取物口确认实际数量。");Execute("UPDATE controller_task SET state='returning',updated_at=? WHERE id=?",Now(),id);});
 }
 public void ControllerReturned(string id){Transaction(delegate{var t=GetControllerTask(id);if(t.State=="completed")return;if(t.State!="returning")throw new InvalidOperationException("尚未进入归还阶段。");Execute("UPDATE controller_task SET state='completed',updated_at=? WHERE id=?",Now(),id);});}
 public void ControllerFault(string id,string error){
  error=BoxText((error??"").Trim(),500,"异常说明",true);
  Transaction(delegate{var t=GetControllerTask(id);if(t.State=="completed")throw new InvalidOperationException("任务已结束。");if(t.State=="faulted")return;Execute("UPDATE controller_task SET previous_state=state,state='faulted',error=?,updated_at=? WHERE id=?",error,Now(),id);});
 }
 public void ResumeControllerTask(string id){Transaction(delegate{var t=GetControllerTask(id);if(t.State!="faulted")throw new InvalidOperationException("任务不在异常状态。");Execute("UPDATE controller_task SET state=previous_state,previous_state='',error='',updated_at=? WHERE id=?",Now(),id);});}
 static void ValidateControllerSchema(InventoryStore store){
  foreach(var item in new[]{"controller_cabinet:cabinet_id prefix","controller_task:id box_id cabinet_id box_code location part_id state previous_state error quantity created_at updated_at"}){
   var pair=item.Split(':');var cols=store.Query("PRAGMA table_info("+pair[0]+")").Select(r=>S(r,"name")).ToList();if(pair[1].Split(' ').Any(n=>!cols.Contains(n)))throw new InvalidDataException("柜控数据表不完整："+pair[0]);
  }
  try{
   foreach(string query in new[]{"SELECT cabinet_id FROM controller_cabinet WHERE typeof(prefix)<>'text' OR typeof(cabinet_id)<>'integer'", "SELECT id FROM controller_task WHERE typeof(id)<>'text' OR typeof(box_id)<>'integer' OR typeof(cabinet_id)<>'integer' OR typeof(box_code)<>'text' OR typeof(location)<>'text' OR typeof(part_id)<>'integer' OR typeof(state)<>'text' OR typeof(previous_state)<>'text' OR typeof(error)<>'text' OR typeof(created_at)<>'text' OR typeof(updated_at)<>'text' OR (quantity IS NOT NULL AND typeof(quantity)<>'integer')"})if(store.Query(query).Count!=0)throw new InvalidDataException("柜控字段类型无效。");
   if(store.Query("SELECT prefix FROM controller_cabinet GROUP BY prefix HAVING count(*)>1").Count!=0)throw new InvalidDataException("柜控代号重复。");
   foreach(var r in store.Query("SELECT * FROM controller_cabinet")){
    long id=N(r,"cabinet_id").Value;string prefix=S(r,"prefix");var cabinet=store.ListCabinets().SingleOrDefault(c=>c.Id==id);
    if(cabinet==null||cabinet.Rows!=16||cabinet.Columns!=9||prefix!=ControllerPrefix(prefix)||!(r["prefix"] is string))throw new InvalidDataException("柜控绑定无效。");
   }
   var tasks=store.ListControllerTasks();
   if(tasks.Where(t=>t.State!="completed").GroupBy(t=>t.BoxId).Any(g=>g.Count()>1)||tasks.Where(t=>t.State!="completed").GroupBy(t=>t.CabinetId).Any(g=>g.Count()>1))throw new InvalidDataException("柜控活动任务冲突。");
   foreach(var t in tasks){
    Guid token;if(!Guid.TryParseExact(t.Id,"N",out token)||t.BoxId<=0||t.CabinetId<=0||t.PartId<=0||t.BoxCode!=BoxCode(t.BoxCode)||String.IsNullOrWhiteSpace(t.CreatedAt)||String.IsNullOrWhiteSpace(t.UpdatedAt))throw new InvalidDataException("柜控任务字段无效。");
    if(!new[]{"fetching","at_port","returning","completed","faulted"}.Contains(t.State))throw new InvalidDataException("柜控任务状态无效。");
    string stage=t.State=="faulted"?t.PreviousState:t.State;
    if(t.State=="faulted"?(!new[]{"fetching","at_port","returning"}.Contains(stage)||String.IsNullOrWhiteSpace(t.Error)):(!String.IsNullOrEmpty(t.PreviousState)||!String.IsNullOrEmpty(t.Error)))throw new InvalidDataException("柜控异常状态无效。");
    if(t.Error.Length>500||t.Quantity<0||t.Quantity>Int32.MaxValue||(stage=="fetching"&&t.Quantity.HasValue)||((stage=="returning"||stage=="completed")&&!t.Quantity.HasValue))throw new InvalidDataException("柜控数量状态无效。");
    if(!Regex.IsMatch(t.Location,@"\A[A-Z0-9]+(?:-[A-Z0-9]+)*-R(?:0[1-9]|1[0-6])-C0[1-9]\z"))throw new InvalidDataException("柜控货位无效。");
    var entries=store.Query("SELECT part_id,delta,undone FROM oplog WHERE batch_id=? AND action='issue'",t.Id);
    if(!t.Quantity.HasValue ? entries.Count!=0 : entries.Count!=1||N(entries[0],"part_id")!=t.PartId||N(entries[0],"delta")!=-t.Quantity.Value||N(entries[0],"undone")!=0)throw new InvalidDataException("柜控任务与库存流水不一致。");
    if(t.State!="completed"){
     var box=store.GetStorageBox(t.BoxId);string prefix=store.ControllerCabinetPrefix(t.CabinetId);
     store.GetPart(t.PartId);
     if(prefix==null||box.CabinetId!=t.CabinetId||box.Span!=1||box.Code!=t.BoxCode||t.Location!=prefix+"-R"+(17-box.Row).ToString("00",CultureInfo.InvariantCulture)+"-C"+box.Column.ToString("00",CultureInfo.InvariantCulture))throw new InvalidDataException("活动任务原货位失效。");
    }
   }
  }catch(ArgumentException e){throw new InvalidDataException("柜控数据无效："+e.Message,e);}catch(InvalidOperationException e){throw new InvalidDataException("柜控数据无效："+e.Message,e);}catch(OverflowException e){throw new InvalidDataException("柜控数据溢出。",e);}
 }
}
}

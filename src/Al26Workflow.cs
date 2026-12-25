using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Inventory {
public sealed class Al26Selection { public long BoxId,PartId,Requested; }
public sealed class Al26Order { public string Id,State,Error; public long CabinetId; }
public sealed class Al26Batch { public string OrderId,Tray,State; public int Index; }
public sealed class Al26Item { public string OrderId,BoxCode,Home,TraySlot,State; public int BatchIndex; public long BoxId; }
public sealed class Al26Line { public string OrderId,BoxCode; public int BatchIndex; public long BoxId,PartId,Requested; public long? Quantity; }
public sealed class Al26Command { public string Id,OrderId,Kind,BoxCode,Home,TraySlot,State; public int BatchIndex; public long BoxId; }
public sealed partial class InventoryStore {
 void Al26Schema(){
  long version=(long)Query("PRAGMA user_version")[0]["user_version"];
  if(version<4){
   Execute("CREATE TABLE al26_cabinet(cabinet_id INTEGER PRIMARY KEY REFERENCES cabinet(id),prefix TEXT NOT NULL UNIQUE)");
   Execute("CREATE TABLE al26_order(id TEXT PRIMARY KEY,cabinet_id INTEGER NOT NULL,state TEXT NOT NULL,error TEXT NOT NULL,created_at TEXT NOT NULL)");
   Execute("CREATE UNIQUE INDEX al26_one_active ON al26_order(cabinet_id) WHERE state NOT IN ('completed','cancelled')");
   Execute("CREATE TABLE al26_batch(order_id TEXT NOT NULL REFERENCES al26_order(id),batch_index INTEGER NOT NULL,tray TEXT NOT NULL,state TEXT NOT NULL,PRIMARY KEY(order_id,batch_index))");
   Execute("CREATE TABLE al26_item(order_id TEXT NOT NULL REFERENCES al26_order(id),box_id INTEGER NOT NULL,box_code TEXT NOT NULL,home TEXT NOT NULL,tray_slot TEXT NOT NULL,batch_index INTEGER NOT NULL,ordinal INTEGER NOT NULL,state TEXT NOT NULL,PRIMARY KEY(order_id,box_id))");
   Execute("CREATE TABLE al26_line(order_id TEXT NOT NULL REFERENCES al26_order(id),box_id INTEGER NOT NULL,part_id INTEGER NOT NULL,requested INTEGER NOT NULL,quantity INTEGER,PRIMARY KEY(order_id,part_id))");
   Execute("CREATE TABLE al26_command(id TEXT PRIMARY KEY,order_id TEXT NOT NULL REFERENCES al26_order(id),box_id INTEGER NOT NULL,kind TEXT NOT NULL,state TEXT NOT NULL,created_at TEXT NOT NULL)");
   Execute("CREATE UNIQUE INDEX al26_one_gripper ON al26_command(order_id) WHERE state<>'done'");
   Execute("PRAGMA user_version=4");
  }
  ValidateAl26Schema(this);
 }
 public long AddAl26Cabinet(string name,string prefix){
  name=BoxText((name??"").Trim(),80,"柜名",true);prefix=ControllerPrefix(prefix);long id=0;
  Transaction(delegate{
   if(Query("SELECT cabinet_id FROM al26_cabinet WHERE prefix=?",prefix).Count!=0||Query("SELECT cabinet_id FROM controller_cabinet WHERE prefix=?",prefix).Count!=0)throw new InvalidOperationException("柜控代号已被使用。");
   Execute("INSERT INTO cabinet(name,rows,columns) VALUES(?,11,9)",name);id=N(Query("SELECT last_insert_rowid() AS id")[0],"id").Value;
   Execute("INSERT INTO al26_cabinet(cabinet_id,prefix) VALUES(?,?)",id,prefix);
  });return id;
 }
 public string Al26CabinetPrefix(long cabinetId){var rows=Query("SELECT prefix FROM al26_cabinet WHERE cabinet_id=?",cabinetId);return rows.Count==0?null:S(rows[0],"prefix");}
 bool BoxHasActiveAl26Order(long boxId){return Query("SELECT i.box_id FROM al26_item i JOIN al26_order o ON o.id=i.order_id WHERE i.box_id=? AND i.state<>'returned' AND o.state NOT IN ('completed','cancelled') LIMIT 1",boxId).Count!=0;}
 static Al26Order Al26DecodeOrder(Dictionary<string,object> r){return new Al26Order{Id=S(r,"id"),CabinetId=N(r,"cabinet_id").Value,State=S(r,"state"),Error=S(r,"error")};}
 public List<Al26Order> ListAl26Orders(){return Query("SELECT * FROM al26_order ORDER BY created_at DESC,id DESC").Select(Al26DecodeOrder).ToList();}
 public Al26Order GetAl26Order(string id){var r=Query("SELECT * FROM al26_order WHERE id=?",id??"");if(r.Count!=1)throw new InvalidOperationException("领料单不存在。");return Al26DecodeOrder(r[0]);}
 public List<Al26Batch> ListAl26Batches(string id){return Query("SELECT * FROM al26_batch WHERE order_id=? ORDER BY batch_index",id??"").Select(r=>new Al26Batch{OrderId=S(r,"order_id"),Index=checked((int)N(r,"batch_index").Value),Tray=S(r,"tray"),State=S(r,"state")}).ToList();}
 public List<Al26Item> ListAl26Items(string id){return Query("SELECT * FROM al26_item WHERE order_id=? ORDER BY ordinal",id??"").Select(r=>new Al26Item{OrderId=S(r,"order_id"),BoxId=N(r,"box_id").Value,BoxCode=S(r,"box_code"),Home=S(r,"home"),TraySlot=S(r,"tray_slot"),BatchIndex=checked((int)N(r,"batch_index").Value),State=S(r,"state")}).ToList();}
 public List<Al26Line> ListAl26Lines(string id){return Query("SELECT l.*,i.box_code,i.batch_index FROM al26_line l JOIN al26_item i ON i.order_id=l.order_id AND i.box_id=l.box_id WHERE l.order_id=? ORDER BY i.ordinal,l.part_id",id??"").Select(r=>new Al26Line{OrderId=S(r,"order_id"),BoxId=N(r,"box_id").Value,PartId=N(r,"part_id").Value,BoxCode=S(r,"box_code"),BatchIndex=checked((int)N(r,"batch_index").Value),Requested=N(r,"requested").Value,Quantity=N(r,"quantity")}).ToList();}
 public List<Al26Command> ListAl26Commands(string id){return Query("SELECT c.*,i.box_code,i.home,i.tray_slot,i.batch_index FROM al26_command c JOIN al26_item i ON i.order_id=c.order_id AND i.box_id=c.box_id WHERE c.order_id=? ORDER BY c.created_at,c.rowid",id??"").Select(r=>new Al26Command{Id=S(r,"id"),OrderId=S(r,"order_id"),BoxId=N(r,"box_id").Value,Kind=S(r,"kind"),State=S(r,"state"),BoxCode=S(r,"box_code"),Home=S(r,"home"),TraySlot=S(r,"tray_slot"),BatchIndex=checked((int)N(r,"batch_index").Value)}).ToList();}
 Al26Batch Al26GetBatch(string id,int index){var b=ListAl26Batches(id).SingleOrDefault(x=>x.Index==index);if(b==null)throw new InvalidOperationException("批次不存在。");return b;}
 void Al26RequireActive(string id){if(GetAl26Order(id).State!="active")throw new InvalidOperationException("领料单未处于可操作状态；异常需先对账。");}
 public Al26Order StartAl26Order(long cabinetId,IEnumerable<Al26Selection> selection){
  if(selection==null)throw new ArgumentNullException("selection");var rows=selection.ToList();
  if(rows.Count==0||rows.Any(x=>x==null||x.Requested<1||x.Requested>Int32.MaxValue)||rows.Select(x=>x.PartId).Distinct().Count()!=rows.Count)throw new ArgumentException("请选择不重复的库存行，并填写正整数应取量。");
  var boxes=rows.Select(x=>x.BoxId).Distinct().ToList();if(boxes.Count<1||boxes.Count>99)throw new ArgumentException("每单须选择 1–99 个不同盒子。");
  string id=Guid.NewGuid().ToString("N");
  Transaction(delegate{
   string prefix=Al26CabinetPrefix(cabinetId);var c=ListCabinets().SingleOrDefault(x=>x.Id==cabinetId);
   if(prefix==null||c==null||c.Rows!=11||c.Columns!=9)throw new InvalidOperationException("请选择绑定的 11×9 AL26B 柜子。");
   if(Query("SELECT id FROM al26_order WHERE cabinet_id=? AND state NOT IN ('completed','cancelled')",cabinetId).Count>0)throw new InvalidOperationException("此柜已有未完成领料单。");
   Execute("INSERT INTO al26_order VALUES(?,?,'active','',?)",id,cabinetId,Now());
   int n=(boxes.Count+7)/8;for(int i=0;i<n;i++)Execute("INSERT INTO al26_batch VALUES(?,?,?,'waiting')",id,i,i%2==0?"A":"B");
   for(int i=0;i<boxes.Count;i++){
    var box=GetStorageBox(boxes[i]);if(box.CabinetId!=cabinetId||box.Span!=1||BoxHasActiveControllerTask(box.Id)||BoxHasActiveAl26Order(box.Id))throw new InvalidOperationException("所选盒不在受控柜内、不是单宽或已被预约。");
    string home=prefix+"-R"+(12-box.Row).ToString("00",CultureInfo.InvariantCulture)+"-C"+box.Column.ToString("00",CultureInfo.InvariantCulture);
    string tray=(i/8%2==0?"A":"B")+"-"+(i%8+1).ToString("00",CultureInfo.InvariantCulture);
    Execute("INSERT INTO al26_item VALUES(?,?,?,?,?,?,?,'home')",id,box.Id,box.Code,home,tray,i/8,i);
    foreach(var line in rows.Where(x=>x.BoxId==box.Id)){
     var part=GetPart(line.PartId);if(part.Archived||part.QtyMode!="exact"||!part.QtyExact.HasValue||part.QtyExact.Value<line.Requested||!SameSite(part.Box,box.Code))throw new InvalidOperationException("所选库存不可用、数量不足或不在该盒内。");
     Execute("INSERT INTO al26_line VALUES(?,?,?,?,NULL)",id,box.Id,part.Id,line.Requested);
    }
   }
  });return GetAl26Order(id);
 }
 public Al26Command NextAl26Command(string id){
  string commandId=null;
  Transaction(delegate{
   Al26RequireActive(id);var commands=ListAl26Commands(id);var pending=commands.SingleOrDefault(x=>x.State!="done");if(pending!=null){commandId=pending.Id;return;}
   var batches=ListAl26Batches(id);var items=ListAl26Items(id);Al26Item choice=null;string kind=null;
   // If the user finished early, first finish loading the other tray so it can
   // be presented. Once ready, return the older tray before reusing it.
   var urgent=batches.FirstOrDefault(x=>(x.State=="waiting"||x.State=="filling") &&
    batches.Any(p=>p.Index==x.Index-1&&p.State=="returning") &&
    !batches.Any(p=>p.Index<x.Index&&p.Tray==x.Tray&&p.State!="done"));
   if(urgent!=null){
    choice=items.FirstOrDefault(x=>x.BatchIndex==urgent.Index&&x.State=="home");
    if(choice!=null){
     kind="fetch";
     if(urgent.State=="waiting")Execute("UPDATE al26_batch SET state='filling' WHERE order_id=? AND batch_index=?",id,urgent.Index);
    }
   }
   if(choice==null)foreach(var batch in batches.Where(x=>x.State=="returning")){
    choice=items.FirstOrDefault(x=>x.BatchIndex==batch.Index&&x.State=="tray");if(choice!=null){kind="return";break;}
   }
   if(choice==null)foreach(var batch in batches.Where(x=>x.State=="waiting"||x.State=="filling")){
    bool trayFree=!batches.Any(x=>x.Index<batch.Index&&x.Tray==batch.Tray&&x.State!="done");
    var prev=batches.FirstOrDefault(x=>x.Index==batch.Index-1);
    bool priorPresented=prev==null||new[]{"open","close_requested","retracting","returning","done"}.Contains(prev.State);
    if(!trayFree||!priorPresented)continue;
    choice=items.FirstOrDefault(x=>x.BatchIndex==batch.Index&&x.State=="home");if(choice!=null){kind="fetch";if(batch.State=="waiting")Execute("UPDATE al26_batch SET state='filling' WHERE order_id=? AND batch_index=?",id,batch.Index);break;}
   }
   if(choice==null)return;
   commandId=Guid.NewGuid().ToString("N");Execute("INSERT INTO al26_command VALUES(?,?,?,?,'queued',?)",commandId,id,choice.BoxId,kind,Now());
   Execute("UPDATE al26_item SET state=? WHERE order_id=? AND box_id=?",kind=="fetch"?"queued_fetch":"queued_return",id,choice.BoxId);
  });
  return commandId==null?null:ListAl26Commands(id).Single(c=>c.Id==commandId);
 }
 Al26Command Al26GetCommand(string id,string commandId){var c=ListAl26Commands(id).SingleOrDefault(x=>x.Id==commandId);if(c==null)throw new InvalidOperationException("动作命令与领料单不匹配。");return c;}
 public void Al26CommandPicked(string id,string commandId){
  Transaction(delegate{
   var command=Al26GetCommand(id,commandId);
   if(command.State=="held"||command.State=="done")return;
   Al26RequireActive(id);
   if(command.State!="queued")throw new InvalidOperationException("命令状态无效。");
   Execute("UPDATE al26_command SET state='held' WHERE id=?",commandId);
   Execute("UPDATE al26_item SET state=? WHERE order_id=? AND box_id=?",
    command.Kind=="fetch"?"gripper_fetch":"gripper_return",id,command.BoxId);
  });
 }
 public void Al26CommandDone(string id,string commandId){
  Transaction(delegate{
   var command=Al26GetCommand(id,commandId);
   if(command.State=="done")return;
   Al26RequireActive(id);
   if(command.State!="held")throw new InvalidOperationException("尚未确认抓手接盒，不能确认交付。");
   Execute("UPDATE al26_command SET state='done' WHERE id=?",commandId);
   Execute("UPDATE al26_item SET state=? WHERE order_id=? AND box_id=?",
    command.Kind=="fetch"?"tray":"returned",id,command.BoxId);
   var batch=Al26GetBatch(id,command.BatchIndex);
   var items=ListAl26Items(id).Where(i=>i.BatchIndex==command.BatchIndex).ToList();
   if(command.Kind=="fetch"&&batch.State=="filling"&&items.All(i=>i.State=="tray"))
    Execute("UPDATE al26_batch SET state='ready' WHERE order_id=? AND batch_index=?",id,command.BatchIndex);
   if(command.Kind=="return"&&batch.State=="returning"&&items.All(i=>i.State=="returned")){
    Execute("UPDATE al26_batch SET state='done' WHERE order_id=? AND batch_index=?",id,command.BatchIndex);
    if(ListAl26Batches(id).All(b=>b.State=="done"))
     Execute("UPDATE al26_order SET state='completed' WHERE id=?",id);
   }
  });
 }
 public void Al26OpenTray(string id,int index){Transaction(delegate{
  var batch=Al26GetBatch(id,index);if(new[]{"open","close_requested","retracting","returning","done"}.Contains(batch.State))return;Al26RequireActive(id);if(batch.State!="ready")throw new InvalidOperationException("此盘尚未备好。");
  var batches=ListAl26Batches(id);if(batches.Any(x=>x.Index!=index&&new[]{"open","close_requested","retracting"}.Contains(x.State)))throw new InvalidOperationException("另一个人工窗口尚未回座闭锁。");
  if(batches.Any(x=>x.Index<index&&x.State!="returning"&&x.State!="done"))throw new InvalidOperationException("请按批次换窗。");
  Execute("UPDATE al26_batch SET state='open' WHERE order_id=? AND batch_index=?",id,index);
 });}
 public void Al26ConfirmBatch(string id,int index,IDictionary<long,long> quantities){
  if(quantities==null)throw new ArgumentNullException("quantities");
  Transaction(delegate{
   var batch=Al26GetBatch(id,index);var lines=ListAl26Lines(id).Where(x=>x.BatchIndex==index).ToList();
   if(quantities.Count!=lines.Count||lines.Any(x=>!quantities.ContainsKey(x.PartId)||quantities[x.PartId]<0||quantities[x.PartId]>x.Requested))throw new ArgumentException("请逐项填写 0 到应取量之间的实际数量。");
   if(lines.All(x=>x.Quantity.HasValue)){if(lines.Any(x=>x.Quantity.Value!=quantities[x.PartId]))throw new InvalidOperationException("此批已经确认其他数量。");return;}
   Al26RequireActive(id);if(batch.State!="open"||lines.Any(x=>x.Quantity.HasValue))throw new InvalidOperationException("仅可在当前开放的盘上一次确认完整批次。");
   foreach(var line in lines){var p=GetPart(line.PartId);long q=quantities[line.PartId];if(p.Archived||p.QtyMode!="exact"||!p.QtyExact.HasValue||p.QtyExact.Value<q||!SameSite(p.Box,line.BoxCode))throw new InvalidOperationException("库存变化或数量不足，请核对后重新确认。");}
   foreach(var line in lines){var p=GetPart(line.PartId);long q=quantities[line.PartId];string batchId=id+":"+line.PartId.ToString(CultureInfo.InvariantCulture);
    if(q>0)ApplyMovement(p,-q,batchId,"issue");else LogMovement(batchId,"issue",p.Id,0,LocationSnapshot(p.Box,p.Slot));
    Match(Execute("UPDATE al26_line SET quantity=? WHERE order_id=? AND part_id=? AND quantity IS NULL",q,id,line.PartId));
   }
  });
 }
 public void Al26RequestClose(string id,int index){
  Transaction(delegate{
   var batch=Al26GetBatch(id,index);
   if(new[]{"close_requested","retracting","returning","done"}.Contains(batch.State))return;
   Al26RequireActive(id);
   if(batch.State!="open"||ListAl26Lines(id).Where(x=>x.BatchIndex==index).Any(x=>!x.Quantity.HasValue))
    throw new InvalidOperationException("先确认当前批次全部实际数量。");
   Execute("UPDATE al26_batch SET state='close_requested' WHERE order_id=? AND batch_index=?",id,index);
  });
 }
 public void Al26ConfirmCloseSafety(string id,int index,bool handFree,bool barrierLocked){
  if(!handFree||!barrierLocked)throw new InvalidOperationException("等待无人手和后隔挡有效信号。");
  Transaction(delegate{
   var batch=Al26GetBatch(id,index);
   if(new[]{"retracting","returning","done"}.Contains(batch.State))return;
   Al26RequireActive(id);
   if(batch.State!="close_requested")throw new InvalidOperationException("尚未请求收盘。");
   Execute("UPDATE al26_batch SET state='retracting' WHERE order_id=? AND batch_index=?",id,index);
  });
 }
 public void Al26ConfirmLocked(string id,int index,bool atSeat,bool doorClosed,bool doorLocked){
  if(!atSeat||!doorClosed||!doorLocked)throw new InvalidOperationException("等待盘回座、关门并闭锁。");
  Transaction(delegate{
   var batch=Al26GetBatch(id,index);
   if(batch.State=="returning"||batch.State=="done")return;
   Al26RequireActive(id);
   if(batch.State!="retracting")throw new InvalidOperationException("尚未确认安全收盘。");
   Execute("UPDATE al26_batch SET state='returning' WHERE order_id=? AND batch_index=?",id,index);
  });
 }
 public void CancelUnsentAl26Order(string id){Transaction(delegate{var o=GetAl26Order(id);if(o.State=="cancelled")return;if(o.State!="active"||ListAl26Commands(id).Count!=0||ListAl26Lines(id).Any(x=>x.Quantity.HasValue)||ListAl26Items(id).Any(x=>x.State!="home"))throw new InvalidOperationException("仅可取消尚未下发、未取用且无异常的订单。");Execute("UPDATE al26_order SET state='cancelled' WHERE id=?",id);});}
 public void Al26Fault(string id,string error){error=BoxText((error??"").Trim(),500,"异常说明",true);Transaction(delegate{var o=GetAl26Order(id);if(o.State=="faulted")return;if(o.State!="active")throw new InvalidOperationException("任务已经结束。");Execute("UPDATE al26_order SET state='faulted',error=? WHERE id=?",error,id);});}
 public void Al26ResumeSimulation(string id){Transaction(delegate{var o=GetAl26Order(id);if(o.State!="faulted")throw new InvalidOperationException("任务没有异常。");Execute("UPDATE al26_order SET state='active',error='' WHERE id=?",id);});}
 static void ValidateAl26Schema(InventoryStore store){
  foreach(var spec in new[]{"al26_cabinet:cabinet_id prefix","al26_order:id cabinet_id state error created_at","al26_batch:order_id batch_index tray state","al26_item:order_id box_id box_code home tray_slot batch_index ordinal state","al26_line:order_id box_id part_id requested quantity","al26_command:id order_id box_id kind state created_at"}){var p=spec.Split(':');var names=store.Query("PRAGMA table_info("+p[0]+")").Select(r=>S(r,"name")).ToList();if(p[1].Split(' ').Any(n=>!names.Contains(n)))throw new InvalidDataException("AL26 数据表不完整："+p[0]);}
  try{
   foreach(var r in store.Query("SELECT * FROM al26_cabinet")){long id=N(r,"cabinet_id").Value;string prefix=S(r,"prefix");var cab=store.ListCabinets().SingleOrDefault(c=>c.Id==id);if(cab==null||cab.Rows!=11||cab.Columns!=9||prefix!=ControllerPrefix(prefix))throw new InvalidDataException("AL26 柜绑定无效。");}
   var orders=store.ListAl26Orders();if(orders.Where(o=>o.State!="completed"&&o.State!="cancelled").GroupBy(o=>o.CabinetId).Any(g=>g.Count()>1))throw new InvalidDataException("柜有多个活动订单。");
   foreach(string table in new[]{"al26_batch","al26_item","al26_line","al26_command"})
    if(store.Query("SELECT 1 FROM "+table+" t LEFT JOIN al26_order o ON o.id=t.order_id WHERE o.id IS NULL LIMIT 1").Count!=0)
     throw new InvalidDataException("AL26 数据存在孤立订单引用。");
   foreach(string table in new[]{"al26_line","al26_command"})
    if(store.Query("SELECT 1 FROM "+table+" t LEFT JOIN al26_item i ON i.order_id=t.order_id AND i.box_id=t.box_id WHERE i.box_id IS NULL LIMIT 1").Count!=0)
     throw new InvalidDataException("AL26 数据存在孤立盒引用。");
   foreach(var o in orders){
    Guid guid;if(!Guid.TryParseExact(o.Id,"N",out guid)||!new[]{"active","faulted","completed","cancelled"}.Contains(o.State)||(o.State=="faulted"?String.IsNullOrWhiteSpace(o.Error):!String.IsNullOrEmpty(o.Error))||o.Error.Length>500)throw new InvalidDataException("AL26 订单无效。");
    var batches=store.ListAl26Batches(o.Id);var items=store.ListAl26Items(o.Id);var lines=store.ListAl26Lines(o.Id);var commands=store.ListAl26Commands(o.Id);
    if(items.Count<1||items.Count>99||batches.Count!=(items.Count+7)/8||batches.Select(b=>b.Index).Distinct().Count()!=batches.Count||lines.Count<items.Count||commands.Count(c=>c.State!="done")>1||items.Select(x=>x.BoxId).Distinct().Count()!=items.Count||lines.Select(x=>x.PartId).Distinct().Count()!=lines.Count)throw new InvalidDataException("AL26 单据结构无效。");
    var ordinals=store.Query("SELECT ordinal FROM al26_item WHERE order_id=? ORDER BY ordinal",o.Id);
    for(int ordinal=0;ordinal<ordinals.Count;ordinal++)
     if(N(ordinals[ordinal],"ordinal")!=ordinal)throw new InvalidDataException("AL26 盒顺序无效。");
    foreach(var b in batches){
     if(b.Index<0||b.Index>=batches.Count||b.Tray!=(b.Index%2==0?"A":"B")||!new[]{"waiting","filling","ready","open","close_requested","retracting","returning","done"}.Contains(b.State))
      throw new InvalidDataException("AL26 批次状态无效。");
     var contents=items.Where(item=>item.BatchIndex==b.Index).ToList();
     var entries=lines.Where(line=>line.BatchIndex==b.Index).ToList();
     if(contents.Count<1||contents.Count>8||entries.Count==0)throw new InvalidDataException("AL26 批次内容无效。");
     bool beforeOpen=new[]{"waiting","filling","ready"}.Contains(b.State);
     bool afterOpen=new[]{"close_requested","retracting","returning","done"}.Contains(b.State);
     if((beforeOpen&&entries.Any(line=>line.Quantity.HasValue))||(afterOpen&&entries.Any(line=>!line.Quantity.HasValue))||
        (b.State=="open"&&entries.Any(line=>line.Quantity.HasValue)&&entries.Any(line=>!line.Quantity.HasValue)))
      throw new InvalidDataException("AL26 批次与实取确认不一致。");
     string[] allowed=b.State=="waiting"?new[]{"home"}:
      b.State=="filling"?new[]{"home","queued_fetch","gripper_fetch","tray"}:
      b.State=="returning"?new[]{"tray","queued_return","gripper_return","returned"}:
      b.State=="done"?new[]{"returned"}:new[]{"tray"};
     if(contents.Any(item=>!allowed.Contains(item.State)))throw new InvalidDataException("AL26 批次与盒位置不一致。");
     if(b.State!="waiting"){
      var previous=batches.FirstOrDefault(x=>x.Index==b.Index-1);
      if(previous!=null&&new[]{"waiting","filling","ready"}.Contains(previous.State))throw new InvalidDataException("AL26 批次推进顺序无效。");
      if(batches.Any(x=>x.Index<b.Index&&x.Tray==b.Tray&&x.State!="done"))throw new InvalidDataException("AL26 周转盘重复占用。");
     }
    }
    if(batches.Count(b=>new[]{"open","close_requested","retracting"}.Contains(b.State))>1)throw new InvalidDataException("人工窗口冲突。");
    for(int i=0;i<items.Count;i++){
     var item=items[i];if(item.BoxId<=0||item.BoxCode!=BoxCode(item.BoxCode)||item.BatchIndex!=i/8||item.TraySlot!=(i/8%2==0?"A":"B")+"-"+(i%8+1).ToString("00",CultureInfo.InvariantCulture)||!new[]{"home","queued_fetch","gripper_fetch","tray","queued_return","gripper_return","returned"}.Contains(item.State)||!lines.Any(l=>l.BoxId==item.BoxId))throw new InvalidDataException("AL26 盒状态无效。");
     if(o.State!="completed"&&o.State!="cancelled"&&item.State!="returned"){
      var box=store.GetStorageBox(item.BoxId);string prefix=store.Al26CabinetPrefix(o.CabinetId);if(prefix==null||box.CabinetId!=o.CabinetId||box.Span!=1||box.Code!=item.BoxCode||item.Home!=prefix+"-R"+(12-box.Row).ToString("00",CultureInfo.InvariantCulture)+"-C"+box.Column.ToString("00",CultureInfo.InvariantCulture))throw new InvalidDataException("AL26 预约储位失效。");
     }
     var actions=commands.Where(command=>command.BoxId==item.BoxId).ToList();
     var fetched=actions.Where(command=>command.Kind=="fetch").ToList();
     var returned=actions.Where(command=>command.Kind=="return").ToList();
     bool valid=item.State=="home"?actions.Count==0:
      item.State=="queued_fetch"?fetched.Count==1&&fetched[0].State=="queued"&&returned.Count==0:
      item.State=="gripper_fetch"?fetched.Count==1&&fetched[0].State=="held"&&returned.Count==0:
      item.State=="tray"?fetched.Count==1&&fetched[0].State=="done"&&returned.Count==0:
      item.State=="queued_return"?fetched.Count==1&&fetched[0].State=="done"&&returned.Count==1&&returned[0].State=="queued":
      item.State=="gripper_return"?fetched.Count==1&&fetched[0].State=="done"&&returned.Count==1&&returned[0].State=="held":
      fetched.Count==1&&fetched[0].State=="done"&&returned.Count==1&&returned[0].State=="done";
     if(!valid)throw new InvalidDataException("AL26 盒位置与动作交接不一致。");
    }
    foreach(var line in lines){if(line.Requested<1||line.Requested>Int32.MaxValue||line.Quantity<0||line.Quantity>line.Requested)throw new InvalidDataException("AL26 数量无效。");
     if(o.State!="completed"&&o.State!="cancelled")store.GetPart(line.PartId);
     var entries=store.Query("SELECT part_id,delta,undone FROM oplog WHERE batch_id=? AND action='issue'",o.Id+":"+line.PartId.ToString(CultureInfo.InvariantCulture));
     if(!line.Quantity.HasValue?entries.Count!=0:entries.Count!=1||N(entries[0],"part_id")!=line.PartId||N(entries[0],"delta")!=-line.Quantity.Value||N(entries[0],"undone")!=0)throw new InvalidDataException("AL26 领料单与库存流水不一致。");
    }
    foreach(var c in commands){Guid command;if(!Guid.TryParseExact(c.Id,"N",out command)||!new[]{"fetch","return"}.Contains(c.Kind)||!new[]{"queued","held","done"}.Contains(c.State))throw new InvalidDataException("AL26 动作无效。");}
    if((o.State=="completed")!=batches.All(b=>b.State=="done"))throw new InvalidDataException("AL26 完成状态无效。");
    if(o.State=="cancelled"&&(commands.Count!=0||items.Any(x=>x.State!="home")||lines.Any(x=>x.Quantity.HasValue)||batches.Any(b=>b.State!="waiting")))throw new InvalidDataException("AL26 已取消订单存在操作记录。");
   }
  }catch(ArgumentException e){throw new InvalidDataException("AL26 数据无效："+e.Message,e);}catch(InvalidOperationException e){throw new InvalidDataException("AL26 数据无效："+e.Message,e);}catch(OverflowException e){throw new InvalidDataException("AL26 数据溢出。",e);}
 }
}
}

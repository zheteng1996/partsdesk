using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Inventory;

class Al26WorkflowTests {
 sealed class Fixture {
  public long Cabinet;
  public readonly List<Al26Selection> Selections=new List<Al26Selection>();
  public readonly Dictionary<long,long> Actual=new Dictionary<long,long>();
  public readonly Dictionary<long,string> Places=new Dictionary<long,string>();
 }
 static void Need(bool ok,string message){if(!ok)throw new Exception(message);}
 static void Reject(Action action,string message){
  try{action();}catch(ArgumentException){return;}catch(InvalidOperationException){return;}catch(InvalidDataException){return;}
  throw new Exception("Expected rejection: "+message);
 }
 static string Place(StorageBox b){return b.CabinetId+"/"+b.Row+"/"+b.Column+"/"+b.Span+"/"+b.Code;}
 static Fixture Seed(InventoryStore store){
  var f=new Fixture();f.Cabinet=store.AddAl26Cabinet("AL26B 双盘验收柜","AL26B");
  for(int i=0;i<20;i++){
   var box=new StorageBox{Code="AL26B-"+(i+1).ToString("000"),Name="验收盒 "+(i+1),Source="打印",CabinetId=f.Cabinet,Row=i/9+1,Column=i%9+1,Span=1};
   long boxId=store.AddStorageBox(box);f.Places.Add(boxId,Place(store.GetStorageBox(boxId)));
   for(int line=0;line<2;line++){
    long part=store.Add(new Part{Name="物品 "+(i+1)+" / "+(line+1),Box=box.Code,Slot="内袋 "+(line+1),QtyExact=100});
    f.Selections.Add(new Al26Selection{BoxId=boxId,PartId=part,Requested=3});
    int mode=(i*2+line)%3;f.Actual.Add(part,mode==0?3:mode==1?1:0);
   }
  }
  return f;
 }
 static Al26Batch Batch(InventoryStore s,string order,int batch){return s.ListAl26Batches(order).Single(b=>b.Index==batch);}
 static Dictionary<long,long> Quantities(InventoryStore s,string order,int batch,Fixture fixture){return s.ListAl26Lines(order).Where(l=>l.BatchIndex==batch).ToDictionary(l=>l.PartId,l=>fixture.Actual[l.PartId]);}
 static void SingleGripper(InventoryStore s,string order){Need(s.ListAl26Commands(order).Count(c=>c.State=="held")<=1,"more than one box held by single gripper");}
 static Al26Command Next(InventoryStore s,string order,string kind,int batch){
  var command=s.NextAl26Command(order);
  Need(command!=null&&command.Kind==kind&&command.BatchIndex==batch,"unexpected next command; expected "+kind+" batch "+batch);
  Need(s.NextAl26Command(order).Id==command.Id,"polling allocated a second mechanical command");
  SingleGripper(s,order);return command;
 }
 static void Pick(InventoryStore s,string order,Al26Command command){
  s.Al26CommandPicked(order,command.Id);s.Al26CommandPicked(order,command.Id);
  Need(s.ListAl26Commands(order).Single(c=>c.Id==command.Id).State=="held","picked report did not persist gripper ownership");
  Need(s.NextAl26Command(order).Id==command.Id,"held command was replaced by another movement");SingleGripper(s,order);
 }
 static void Done(InventoryStore s,string order,Al26Command command){
  s.Al26CommandDone(order,command.Id);s.Al26CommandDone(order,command.Id);
  Need(s.ListAl26Commands(order).Single(c=>c.Id==command.Id).State=="done","done report not persisted");SingleGripper(s,order);
 }
 static List<string> MoveBatch(InventoryStore s,string order,string kind,int batch,int count){
  var completed=new List<string>();
  for(int i=0;i<count;i++){
   var command=Next(s,order,kind,batch);
   Need(command.State=="queued","new movement must wait for picked report");
   Reject(()=>s.Al26CommandDone(order,command.Id),"done before picked");
   Pick(s,order,command);Done(s,order,command);completed.Add(command.Id);
  }
  return completed;
 }
 static void InvalidConfirmationIsAtomic(InventoryStore s,string order,int batch,Fixture fixture){
  var amounts=Quantities(s,order,batch,fixture);var original=amounts.Keys.ToDictionary(id=>id,id=>s.GetPart(id).QtyExact);
  var incomplete=new Dictionary<long,long>(amounts);incomplete.Remove(incomplete.Keys.Last());
  Reject(()=>s.Al26ConfirmBatch(order,batch,incomplete),"must confirm every item, including zero takes");
  var excessive=new Dictionary<long,long>(amounts);excessive[excessive.Keys.Last()]=4;
  Reject(()=>s.Al26ConfirmBatch(order,batch,excessive),"actual quantity exceeds requested amount");
  var negative=new Dictionary<long,long>(amounts);negative[negative.Keys.Last()]=-1;
  Reject(()=>s.Al26ConfirmBatch(order,batch,negative),"negative actual amount");
  Need(original.All(x=>s.GetPart(x.Key).QtyExact==x.Value),"rejected batch leaked an earlier inventory deduction");
  Need(s.ListAl26Lines(order).Where(l=>l.BatchIndex==batch).All(l=>!l.Quantity.HasValue),"rejected batch partially confirmed its lines");
 }
 static void CheckConfirmed(InventoryStore s,string order,int batch,Fixture fixture){
  var amounts=Quantities(s,order,batch,fixture);s.Al26ConfirmBatch(order,batch,amounts);
  foreach(var line in s.ListAl26Lines(order).Where(l=>l.BatchIndex==batch)){
   Need(line.Requested==3&&line.Quantity==amounts[line.PartId],"requested / full, short, zero-take line mismatch");
   Need(s.GetPart(line.PartId).QtyExact==100-amounts[line.PartId],"confirmation retry changed inventory twice");
  }
  var changed=new Dictionary<long,long>(amounts);long first=changed.Keys.First();changed[first]=changed[first]==3?1:3;
  Reject(()=>s.Al26ConfirmBatch(order,batch,changed),"different quantities on retry");
 }
 static void ConcurrentConfirm(string path,string order,int batch,Dictionary<long,long> quantities){
  Exception first=null,second=null;
  using(var start=new ManualResetEvent(false)){
   var a=new Thread(()=>{try{using(var s=new InventoryStore(path)){start.WaitOne();s.Al26ConfirmBatch(order,batch,quantities);}}catch(Exception e){first=e;}});
   var b=new Thread(()=>{try{using(var s=new InventoryStore(path)){start.WaitOne();s.Al26ConfirmBatch(order,batch,quantities);}}catch(Exception e){second=e;}});
   a.Start();b.Start();start.Set();Need(a.Join(15000)&&b.Join(15000),"concurrent confirmation stalled");
  }
  if(first!=null)throw first;if(second!=null)throw second;
 }
 static void Close(InventoryStore s,string order,int batch){
  Reject(()=>s.Al26ConfirmCloseSafety(order,batch,true,true),"safety report without close request");
  s.Al26RequestClose(order,batch);s.Al26RequestClose(order,batch);
  Need(Batch(s,order,batch).State=="close_requested","close request bypassed safety confirmation");
  NoEarlyReturn(s,order,batch);
  var waiting=s.ListAl26Batches(order).FirstOrDefault(b=>b.Index!=batch&&b.State=="ready");
  if(waiting!=null)Reject(()=>s.Al26OpenTray(order,waiting.Index),"other tray cannot open while first tray is only close-requested");
  Reject(()=>s.Al26ConfirmLocked(order,batch,true,true,true),"lock report before safety / tray retraction");
  Reject(()=>s.Al26ConfirmCloseSafety(order,batch,false,true),"hand not clear");
  Reject(()=>s.Al26ConfirmCloseSafety(order,batch,true,false),"barrier not locked");
  Need(Batch(s,order,batch).State=="close_requested","unsafe report advanced retraction");
  s.Al26ConfirmCloseSafety(order,batch,true,true);
  Need(Batch(s,order,batch).State=="retracting","safe close must retract before returning boxes");
  NoEarlyReturn(s,order,batch);
  if(waiting!=null)Reject(()=>s.Al26OpenTray(order,waiting.Index),"other tray cannot open before first tray is seated and locked");
  Reject(()=>s.Al26ConfirmLocked(order,batch,false,true,true),"tray not seated");
  Reject(()=>s.Al26ConfirmLocked(order,batch,true,false,true),"door open");
  Reject(()=>s.Al26ConfirmLocked(order,batch,true,true,false),"door not locked");
  Need(Batch(s,order,batch).State=="retracting","partial lock sensors released return movement");
  s.Al26ConfirmLocked(order,batch,true,true,true);
  Need(Batch(s,order,batch).State=="returning","safe closed tray did not enter return phase");
 }
 static void NoEarlyReturn(InventoryStore s,string order,int batch){
  var command=s.NextAl26Command(order);
  Need(command==null||command.BatchIndex!=batch||command.Kind!="return","return command dispatched before tray was safe, seated, closed and locked");
 }
 static void NoMovement(InventoryStore s,string order,string reason){
  try{Need(s.NextAl26Command(order)==null,reason);}catch(InvalidOperationException){return;}
 }
 static void VerifyFinal(InventoryStore s,string order,Fixture fixture){
  Need(s.GetAl26Order(order).State=="completed","order finished before or after physical homing incorrectly");
  Need(s.ListAl26Batches(order).All(b=>b.State=="done"),"not every tray batch completed");
  var items=s.ListAl26Items(order);Need(items.Count==20&&items.All(i=>i.State=="returned"),"not all 20 boxes physically returned");
  var commands=s.ListAl26Commands(order);Need(commands.Count==40&&commands.All(c=>c.State=="done")&&commands.Count(c=>c.Kind=="fetch")==20&&commands.Count(c=>c.Kind=="return")==20,"mechanical command count differs from one fetch + one return per box");
  var lines=s.ListAl26Lines(order);Need(lines.Count==40&&lines.All(l=>l.Quantity==fixture.Actual[l.PartId]),"multi-item quantities were lost");
  foreach(var pair in fixture.Actual){
   var part=s.GetPart(pair.Key);Need(part.QtyExact==100-pair.Value,"final persisted quantity differs for item "+pair.Key);
   var issue=s.Query("SELECT delta FROM oplog WHERE action='issue' AND part_id=?",pair.Key);
   Need(issue.Count==1&&(long)issue[0]["delta"]==-pair.Value,"full/short/zero take was posted other than exactly once");
  }
  foreach(var pair in fixture.Places)Need(Place(s.GetStorageBox(pair.Key))==pair.Value,"retrieval mutated fixed home location or box identity");
  SingleGripper(s,order);
 }
 static void Main(string[] args){try{if(!args.Contains("--regressions"))Run();RunRegressions();}catch(Exception e){Console.Error.WriteLine(e.GetType().Name+": "+e.Message);Console.Error.WriteLine(e.StackTrace);Environment.ExitCode=1;}}
 static void RunRegressions(){
  string root=Path.Combine(Path.GetTempPath(),"partsdesk-al26-regression-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
  try{CancellationRegression(Path.Combine(root,"cancel-parts.db"));EarlyFinishRegression(Path.Combine(root,"early-parts.db"),root);}
  finally{Directory.Delete(root,true);}
 }
 static void CancellationRegression(string path){
  Fixture fixture;string cancelled,active;
  using(var s=new InventoryStore(path)){
   fixture=Seed(s);cancelled=s.StartAl26Order(fixture.Cabinet,fixture.Selections).Id;
   s.CancelUnsentAl26Order(cancelled);s.CancelUnsentAl26Order(cancelled);
   Need(s.GetAl26Order(cancelled).State=="cancelled"&&s.ListAl26Commands(cancelled).Count==0,"unissued cancellation is not idempotent or dispatched commands");
   Need(s.ListAl26Items(cancelled).All(i=>i.State=="home")&&s.ListAl26Lines(cancelled).All(l=>!l.Quantity.HasValue),"cancellation changed physical/quantity state");
   Need(fixture.Actual.All(x=>s.GetPart(x.Key).QtyExact==100)&&s.Query("SELECT id FROM oplog WHERE action='issue'").Count==0,"cancellation debited inventory");
   var released=s.GetStorageBox(fixture.Selections[0].BoxId);released.Note="撤单后可以编辑";s.UpdateStorageBox(released);
  }
  using(var s=new InventoryStore(path)){
   s.CancelUnsentAl26Order(cancelled);
   var faulted=s.StartAl26Order(fixture.Cabinet,fixture.Selections);
   Need(faulted.Id!=cancelled&&faulted.State=="active","cancelled order kept cabinet or boxes reserved across reopen");
   s.Al26Fault(faulted.Id,"未下发但有异常，不允许取消");Reject(()=>s.CancelUnsentAl26Order(faulted.Id),"faulted order cannot be silently cancelled");
   s.Al26ResumeSimulation(faulted.Id);s.CancelUnsentAl26Order(faulted.Id);
   active=s.StartAl26Order(fixture.Cabinet,fixture.Selections).Id;
   var pending=Next(s,active,"fetch",0);Reject(()=>s.CancelUnsentAl26Order(active),"queued command already counts as dispatched");
   s.CancelUnsentAl26Order(cancelled);
   Need(s.GetAl26Order(active).State=="active"&&s.NextAl26Command(active).Id==pending.Id,"retry of old cancellation disturbed replacement order");
  }
  using(var s=new InventoryStore(path))Need(s.GetAl26Order(cancelled).State=="cancelled"&&s.GetAl26Order(active).State=="active"&&s.ListAl26Commands(active).Count==1,"cancel/rebuild state not durable");
  Console.WriteLine("PASS AL26B regression: unissued cancellation is repeatable across restart, preserves stock, releases reservations, permits rebuilding, and rejects faulted/already-dispatched cancellation.");
 }
 static void EarlyFinishRegression(string path,string root){
  Fixture fixture;string order;
  using(var s=new InventoryStore(path)){
   fixture=Seed(s);order=s.StartAl26Order(fixture.Cabinet,fixture.Selections).Id;
   MoveBatch(s,order,"fetch",0,8);s.Al26OpenTray(order,0);MoveBatch(s,order,"fetch",1,2);
   Need(Batch(s,order,1).State=="filling"&&s.ListAl26Items(order).Count(i=>i.BatchIndex==1&&i.State=="tray")==2,"early-finish fixture must leave six B boxes unfilled");
   CheckConfirmed(s,order,0,fixture);Close(s,order,0);
   Need(Batch(s,order,0).State=="returning"&&Batch(s,order,1).State=="filling","early A close incorrectly waited for B completion");
   Need(!s.ListAl26Commands(order).Any(c=>c.Kind=="return"),"A return preempted incomplete B tray");
   MoveBatch(s,order,"fetch",1,6);
   Need(Batch(s,order,1).State=="ready"&&Batch(s,order,0).State=="returning"&&!s.ListAl26Commands(order).Any(c=>c.Kind=="return"),"scheduler must finish B before dispatching A returns");
   var firstReturn=Next(s,order,"return",0);Pick(s,order,firstReturn);s.Al26OpenTray(order,1);
   Need(Batch(s,order,1).State=="open"&&Batch(s,order,0).State=="returning","B must be pickable during A return");
   string source=Path.Combine(root,"consistent-al26.db");s.Backup(source);CheckCorruptRecovery(source,root,order,firstReturn.Id);
   Done(s,order,firstReturn);MoveBatch(s,order,"return",0,7);
   Need(Batch(s,order,0).State=="done"&&s.ListAl26Items(order).Where(i=>i.BatchIndex==2).All(i=>i.State=="home"),"A4 reused the tray before A8 had fully returned");
   MoveBatch(s,order,"fetch",2,4);
   Need(Batch(s,order,1).State=="open"&&Batch(s,order,2).State=="ready","A4 did not refill in background during B picking");
   CheckConfirmed(s,order,1,fixture);Close(s,order,1);var firstB=Next(s,order,"return",1);Pick(s,order,firstB);s.Al26OpenTray(order,2);
   CheckConfirmed(s,order,2,fixture);Close(s,order,2);Done(s,order,firstB);MoveBatch(s,order,"return",1,7);MoveBatch(s,order,"return",2,4);VerifyFinal(s,order,fixture);
  }
  using(var s=new InventoryStore(path))VerifyFinal(s,order,fixture);
  Console.WriteLine("PASS AL26B regression: A finishes with six B boxes pending; fill B first, present B during A return, then refill A4 while B stays open; all boxes and quantities persist correctly.");
 }
 static void CheckCorruptRecovery(string source,string root,string order,string heldCommand){
  InventoryStore.InspectBackup(source);
  string target=Path.Combine(root,"recovery-target.db");long marker;
  using(var s=new InventoryStore(target))marker=s.Add(new Part{Name="恢复失败必须保留",QtyExact=17});
  string[] mutations={"UPDATE al26_batch SET state='done' WHERE order_id=? AND batch_index=0","UPDATE al26_item SET state='home' WHERE order_id=? AND box_id=(SELECT box_id FROM al26_command WHERE id='"+heldCommand+"')","UPDATE al26_command SET state='done' WHERE order_id=? AND id='"+heldCommand+"'"};
  for(int i=0;i<mutations.Length;i++){
   string corrupt=Path.Combine(root,"corrupt-al26-"+i+".db"),rollback=Path.Combine(root,"corrupt-rollback-"+i+".db");File.Copy(source,corrupt);
   using(var s=new InventoryStore(corrupt))s.Execute(mutations[i],order);
   Reject(()=>InventoryStore.InspectBackup(corrupt),"inconsistent AL26 batch/item/command backup "+i);
   Reject(()=>InventoryStore.RestoreBackup(corrupt,target,rollback),"inconsistent AL26 restore "+i);
   Need(!File.Exists(rollback),"invalid recovery produced rollback publication");
   using(var s=new InventoryStore(target))Need(s.GetPart(marker).QtyExact==17&&s.ListAl26Orders().Count==0,"invalid recovery changed destination");
  }
  Console.WriteLine("PASS AL26B recovery regression: inconsistent batch, box and command states are rejected before replacing the live database.");
 }
 static void Run(){
  string root=Path.Combine(Path.GetTempPath(),"partsdesk-al26-acceptance-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
  string path=Path.Combine(root,"parts.db"),order=null,heldReturn=null,staleFetch=null;Fixture fixture=null;
  try{
   using(var s=new InventoryStore(path)){
    fixture=Seed(s);order=s.StartAl26Order(fixture.Cabinet,fixture.Selections).Id;
    var batches=s.ListAl26Batches(order).OrderBy(b=>b.Index).ToArray();
    Need(batches.Length==3&&batches.Select(b=>b.Tray).SequenceEqual(new[]{"A","B","A"}),"20-box order did not partition A8/B8/A4");
    Need(batches.Select(b=>s.ListAl26Items(order).Count(i=>i.BatchIndex==b.Index)).SequenceEqual(new[]{8,8,4}),"batch capacity counts differ");
    Need(batches.Select(b=>s.ListAl26Lines(order).Count(l=>l.BatchIndex==b.Index)).SequenceEqual(new[]{16,16,8}),"items in the same box were split across tray batches");
    Reject(()=>s.StartAl26Order(fixture.Cabinet,fixture.Selections),"second active order on same cabinet");
    Reject(()=>s.Al26OpenTray(order,1),"opening an unfilled tray");
    Reject(()=>s.Al26CommandPicked(order,"missing-command"),"unknown callback");
    staleFetch=MoveBatch(s,order,"fetch",0,8).First();
    Need(Batch(s,order,0).State=="ready","A8 did not become available");s.Al26OpenTray(order,0);
    Need(Batch(s,order,0).State=="open","A tray did not open for picking");
    Reject(()=>s.Al26RequestClose(order,0),"close before every quantity is confirmed");
    MoveBatch(s,order,"fetch",1,8);
    Need(Batch(s,order,0).State=="open"&&Batch(s,order,1).State=="ready","background B fetch interrupted A picking or failed to expose B ready");
    Reject(()=>s.Al26OpenTray(order,1),"opening both user trays concurrently");
    InvalidConfirmationIsAtomic(s,order,0,fixture);
    ConcurrentConfirm(path,order,0,Quantities(s,order,0,fixture));CheckConfirmed(s,order,0,fixture);
    Close(s,order,0);
    Need(Batch(s,order,0).State=="returning"&&Batch(s,order,1).State=="ready","A returning and B ready cannot coexist");
    var command=Next(s,order,"return",0);Pick(s,order,command);heldReturn=command.Id;
    s.Al26OpenTray(order,1);
    Need(Batch(s,order,1).State=="open"&&Batch(s,order,0).State=="returning","B cannot be picked during A return");
    s.Al26CommandDone(order,staleFetch);s.Al26CommandPicked(order,staleFetch);
    Need(s.NextAl26Command(order).Id==heldReturn,"late A-fetch reports stole current gripper command");
    s.Al26Fault(order,"模拟抓手持盒时断线，需要恢复核对");
    Need(s.GetAl26Order(order).State=="faulted","fault was not durable order state");
    Reject(()=>s.Al26CommandDone(order,heldReturn),"fault must stop mechanics");NoMovement(s,order,"fault dispatched a new motion");
   }
   using(var s=new InventoryStore(path)){
    Need(s.GetAl26Order(order).State=="faulted"&&s.GetAl26Order(order).Error.Length>0,"restart forgot unresolved fault");
    Need(Batch(s,order,0).State=="returning"&&Batch(s,order,1).State=="open","restart collapsed independent tray states");
    Need(s.ListAl26Commands(order).Single(c=>c.Id==heldReturn).State=="held","restart lost held box ownership");
    CheckConfirmed(s,order,0,fixture);
    s.Al26ResumeSimulation(order);Need(s.GetAl26Order(order).State=="active","explicit simulation resume failed");
    var held=Next(s,order,"return",0);Need(held.Id==heldReturn&&held.State=="held","recovery allocated a duplicate command");Done(s,order,held);
    MoveBatch(s,order,"return",0,7);Need(Batch(s,order,0).State=="done","A8 not returned before A tray reuse");
    MoveBatch(s,order,"fetch",2,4);
    Need(Batch(s,order,1).State=="open"&&Batch(s,order,2).State=="ready","background A4 refill failed while B was open");
    Reject(()=>s.Al26OpenTray(order,2),"A4 cannot open while B remains open");
    NoMovement(s,order,"unconfirmed open tray dispatched return");
    InvalidConfirmationIsAtomic(s,order,1,fixture);CheckConfirmed(s,order,1,fixture);Close(s,order,1);
    var firstBReturn=Next(s,order,"return",1);Pick(s,order,firstBReturn);s.Al26OpenTray(order,2);
    Need(Batch(s,order,1).State=="returning"&&Batch(s,order,2).State=="open","A4 picking must coexist with background B return");
    InvalidConfirmationIsAtomic(s,order,2,fixture);CheckConfirmed(s,order,2,fixture);Close(s,order,2);
    Need(s.GetAl26Order(order).State=="active","quantity confirmation incorrectly completed order before homing");
    s.Al26CommandDone(order,staleFetch);Need(s.NextAl26Command(order).Id==firstBReturn.Id,"old callback disturbed later tray cycle");
    Done(s,order,firstBReturn);MoveBatch(s,order,"return",1,7);
    Need(s.GetAl26Order(order).State=="active"&&Batch(s,order,2).State=="returning","last four boxes did not retain unfinished state");
    MoveBatch(s,order,"return",2,3);Need(s.GetAl26Order(order).State=="active","order completed before final box reached home");
    MoveBatch(s,order,"return",2,1);VerifyFinal(s,order,fixture);NoMovement(s,order,"completed order dispatched a new command");
    foreach(int batch in new[]{0,1,2})CheckConfirmed(s,order,batch,fixture);
    foreach(var command in s.ListAl26Commands(order)){s.Al26CommandPicked(order,command.Id);s.Al26CommandDone(order,command.Id);}
    VerifyFinal(s,order,fixture);
   }
   using(var s=new InventoryStore(path))VerifyFinal(s,order,fixture);
   Console.WriteLine("PASS AL26B: 20 boxes / 40 items in A8-B8-A4, independent trays, one gripper, background fetch/return, full/short/zero actual quantities, atomic/idempotent confirmations, stale/out-of-order reports, safe request-retract-lock, fault/restart, final homing and persisted inventory.");
  }finally{Directory.Delete(root,true);}
 }
}

using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Inventory {
 internal sealed partial class Desk {
  void SeedCompactCabinet() {
   if(store.ListCabinets().Count>0)return;
   long cabinet=store.AddCabinet("创新教室 · A 柜",6,4);
   long robot=store.AddBoxProject("循迹小车","控制板、传动件与调试配件分盒收纳。"), bridge=store.AddBoxProject("桥梁承重实验","教学模型与连接件，可按组借用后归还。");
   string[] names={"常用电阻","常用电容","传感器","接线端子","控制板","轮组与电机","螺钉螺母","轴承与联轴器","模型连接件","教学积木","胶带与扎带","备用空盒"};
   int[] rows={1,1,1,1,2,2,3,3,4,4,5,6}, cols={1,2,3,4,1,3,1,2,1,3,1,4}, spans={1,1,1,1,2,2,1,1,2,2,1,1};
   for(int i=0;i<names.Length;i++) {
    string code="BX-"+(i+1).ToString("000");
    store.AddStorageBox(new StorageBox{Code=code,Name=names[i],Source=i%3==0?"采购":"打印",Size=spans[i]==2?"110 × 150 × 40":"54 × 150 × 40",Span=spans[i],CabinetId=cabinet,Row=rows[i],Column=cols[i],ProjectId=i==4||i==5?robot:i==8||i==9?(long?)bridge:null,Note="示例尺寸；按实际盒子填写"});
    if(i<11)store.Add(new Part{Name=i==4?"小车主控板":i==5?"减速电机":i==6?"M3 螺钉":names[i],Category=i<4?"电子元件":i<8?"机械与控制":"教学用品",Value=i==6?"M3 × 12":"",Box=code,Slot="",QtyMode="exact",QtyExact=i==4?2:i==5?4:12,LastConfirmedAt=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")});
   }
   store.AddStorageBox(new StorageBox{Code="BX-013",Name="学生作品 · 待归位",Source="采购",Size="110 × 150 × 40",Span=2,ProjectId=bridge,Note="大于格口的作品可登记在待摆放区。"});
   unplacedBoxes=false;selectedCabinet=cabinet;selectedStorageBox=store.ListStorageBoxes().First(b=>b.Code=="BX-005").Id;
  }
  void VerifyCompactBoxes(string directory) {
   Action<bool,string> check=(ok,what)=>{if(!ok)throw new InvalidOperationException("Compact cabinet: "+what);};
   SeedCompactCabinet();ShowPage("cabinets");UpdateLayout();
   var box=store.ListStorageBoxes().Single(b=>b.Code=="BX-005");
   check(cabinetBoxButtons.Count==12&&cabinetEmptyButtons.Count==8,"grid reflects 16 occupied slots and eight free slots");
   check(Grid.GetColumnSpan(cabinetBoxButtons[box.Id])==2,"double-width box spans two columns");
   cabinetBoxButtons[box.Id].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   check(selectedStorageBox==box.Id,"box selection");
   LocateStorageBox(store.ListStorageBoxes().Single(b=>b.Code=="BX-012"));
   check(cabinetScroller.ScrollableHeight==0||cabinetScroller.VerticalOffset>0,"locating a lower box scrolls its cell into view");
   LocateStorageBox(box);cabinetScroller.ScrollToTop();UpdateLayout();
   Snapshot(Path.Combine(directory,"cabinet-dark.png"));ToggleTheme();Snapshot(Path.Combine(directory,"cabinet-light.png"));ToggleTheme();
   cabinetSearch.Text="减速电机";
   check(cabinetBoxButtons.Values.Count(b=>b.Opacity==1)==1,"search finds contained generic item");
   cabinetSearch.Text="BX-013";
   cabinetSearch.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(this),0,Key.Enter){RoutedEvent=Keyboard.PreviewKeyDownEvent});
   check(unplacedBoxes&&selectedStorageBox==store.ListStorageBoxes().Single(b=>b.Code=="BX-013").Id,"scanner exact code locates unplaced box");
   Snapshot(Path.Combine(directory,"cabinet-unplaced.png"));
   Exception fail=null;
   cabinetFormProbe=(d,name,rows,cols,save)=>{try{name.Text="验收柜";rows.Text="3";cols.Text="4";save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));check(!d.IsVisible,"cabinet form save");}catch(Exception ex){fail=ex;d.Close();}};
   try{NewCabinet();}finally{cabinetFormProbe=null;}if(fail!=null)throw fail;
   long target=selectedCabinet;
   projectFormProbe=(d,name,note,save)=>{try{name.Text="学生项目 · 验收";note.Text="跨柜归组";save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));check(!d.IsVisible,"project form save");}catch(Exception ex){fail=ex;d.Close();}};
   try{NewBoxProject();}finally{projectFormProbe=null;}if(fail!=null)throw fail;
   long projectId=selectedBoxProject;
   boxFormProbe=(d,fields,choices,save)=>{try{
    fields[0].Text="TEST-001";fields[1].Text="项目零件盒";fields[2].Text="110 × 150 × 40";fields[3].Text="1";fields[4].Text="1";
    choices[1].SelectedIndex=1;choices[2].SelectedIndex=store.ListBoxProjects().FindIndex(p=>p.Id==projectId)+1;
    SnapshotElement((FrameworkElement)d.Content,Path.Combine(directory,"cabinet-box-form.png"));
    save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));check(!d.IsVisible,"double-width box form saves");
   }catch(Exception ex){fail=ex;d.Close();}};
   try{EditStorageBox(null);}finally{boxFormProbe=null;}if(fail!=null)throw fail;
   var created=store.GetStorageBox(selectedStorageBox);
   check(created.CabinetId==target&&created.Span==2&&created.ProjectId==projectId,"form persists placement and project");
   editProbe=(d,name,value,category,package,spec,code,slot,qty,save)=>{try{
    check(code.Text==created.Code,"new inventory prefills stable box code");name.Text="教学模型连接件";category.Text="教学用品";qty.Text="7";
    save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));check(!d.IsVisible,"generic inventory save");
   }catch(Exception ex){fail=ex;d.Close();}};
   try{Edit(null,created.Code,"cabinets");}finally{editProbe=null;}if(fail!=null)throw fail;
   var part=store.ListParts().Single(p=>p.Box==created.Code);long revision=part.Revision;
   boxFormProbe=(d,fields,choices,save)=>{try{
    check(fields[0].IsReadOnly,"box code is immutable");fields[3].Text="2";fields[4].Text="2";
    save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));check(!d.IsVisible,"box move save");
   }catch(Exception ex){fail=ex;d.Close();}};
   try{EditStorageBox(created);}finally{boxFormProbe=null;}if(fail!=null)throw fail;
   check(store.GetPart(part.Id).Revision==revision&&store.GetPart(part.Id).QtyExact==7&&store.GetStorageBox(created.Id).Row==2,"moving whole box leaves inventory unchanged");
   boxFormProbe=(d,fields,choices,save)=>{try{
    fields[0].Text="TEST-CONFLICT";fields[1].Text="冲突盒";fields[3].Text="2";fields[4].Text="3";
    int before=store.ListStorageBoxes().Count;save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    check(d.IsVisible&&store.ListStorageBoxes().Count==before,"occupied cell rejected without closing or inserting");d.Close();
   }catch(Exception ex){fail=ex;d.Close();}};
   try{EditStorageBox(null);}finally{boxFormProbe=null;}if(fail!=null)throw fail;
   OpenBoxItem(part);check(page=="stock"&&stockViewTable.Items.Count==1,"box content opens inventory record");
   selectedBoxProject=box.ProjectId.Value;ShowPage("projects");Snapshot(Path.Combine(directory,"cabinet-projects.png"));
   using(var reopened=new InventoryStore(database))check(reopened.GetStorageBox(created.Id).Column==2&&reopened.GetPart(part.Id).QtyExact==7,"reopened database retains UI changes");
   VerifyControllerSimulation(directory);
   VerifyAl26Page(directory);
   File.WriteAllText(Path.Combine(directory,"cabinet-verification.txt"),"PASS: create cabinet/project, single/double-width render, dark/light, content search, scan to unplaced box, add generic inventory, immutable box code, move without changing stock, collision rejection, project screen, persisted reopen; simulated cabinet task, exactly-once stock and restore of fault state.");
  }
  void VerifyControllerSimulation(string directory){
   Action<bool,string> check=(ok,what)=>{if(!ok)throw new InvalidOperationException("Controller UI: "+what);};
   SetupSimulationExample();UpdateLayout();
   var cabinet=store.ListCabinets().Single(c=>store.ControllerCabinetPrefix(c.Id)=="C03-A144");
   var box=store.ListStorageBoxes().Single(b=>b.Code=="SIM-BOX-01");
   check(cabinet.Rows==16&&cabinet.Columns==9&&box.Row==11&&box.Column==7,"mechanical table mapping");
   ShowPage("controller");UpdateLayout();Snapshot(Path.Combine(directory,"controller-simulation.png"));
   check(simulateStart!=null&&simulateStart.IsEnabled,"simulation start is available");
   simulateStart.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   var task=store.GetControllerTask(controllerTaskId);
   check(task.Location=="C03-A144-R06-C07"&&task.State=="fetching","task captures precise location");
   simulateArrived.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   check(store.GetControllerTask(task.Id).State=="at_port","simulated arrival");
   UpdateLayout();Snapshot(Path.Combine(directory,"controller-at-port.png"));
   simulateQuantity.Text="3";simulateConfirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   store.ConfirmControllerQuantity(task.Id,3);
   check(store.GetPart(task.PartId).QtyExact==7&&store.GetControllerTask(task.Id).Quantity==3,"repeated confirmation deducted only once");
   store.ControllerFault(task.Id,"模拟断线");
   using(var reopened=new InventoryStore(database))check(reopened.GetControllerTask(task.Id).State=="faulted"&&reopened.GetPart(task.PartId).QtyExact==7,"fault and ledger survive reopen");
   store.ResumeControllerTask(task.Id);ShowPage("controller");
   simulateReturn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   check(store.GetControllerTask(task.Id).State=="returning","simulated door close/lock and return request");
   simulateReturned.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   check(store.GetControllerTask(task.Id).State=="completed"&&store.GetPart(task.PartId).QtyExact==7,"simulated return completes without second deduction");
  }
 }
}

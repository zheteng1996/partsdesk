using System;
using System.Linq;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace Inventory {
 internal sealed partial class Desk {
  long controllerBoxId;
  string controllerTaskId;
  Button simulateStart, simulateArrived, simulateConfirm, simulateReturn, simulateReturned;
  TextBox simulateQuantity;
  ComboBox simulateBoxChoice, simulatePartChoice;
  string ControllerState(string state) {
   switch(state){case "fetching":return "取盒中";case "at_port":return "已到取物口";case "returning":return "归还中";case "completed":return "已归位";case "faulted":return "异常 · 保留原货位";default:return state;}
  }
  void SetupSimulationExample() {
   if(!demo)throw new InvalidOperationException("模拟示例仅可在独立演示库中创建。");
   var existing=store.ListStorageBoxes().FirstOrDefault(b=>b.Code=="SIM-BOX-01");
   if(existing!=null){controllerBoxId=existing.Id;ShowPage("controller");return;}
   var cabinet=store.ListCabinets().FirstOrDefault(c=>store.ControllerCabinetPrefix(c.Id)=="C03-A144");
   long id=cabinet==null?store.AddControllerCabinet("C03 · 144 位机械柜（模拟）","C03-A144"):cabinet.Id;
   var box=new StorageBox{Code="SIM-BOX-01",Name="模拟取物盒",Source="打印",Span=1,CabinetId=id,Row=11,Column=7,Note="模拟示例，货位为第 6 层第 7 列"};
   controllerBoxId=store.AddStorageBox(box);
   store.Add(new Part{Name="模拟教学连接件",Category="教学用品",Box=box.Code,Slot="",QtyMode="exact",QtyExact=10,LastConfirmedAt=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")});
   ShowPage("controller");Say("模拟示例已创建：C03-A144-R06-C07");
  }
  void DrawControllerPage() {
   simulateStart=simulateArrived=simulateConfirm=simulateReturn=simulateReturned=null;
   var work=Work("软件联调","柜控模拟","演示取盒、确认数量和归还；不连接机械设备。",demo?GAction("创建模拟示例","plus",SetupSimulationExample):null);
   if(!demo){work.Children.Add(CabinetEmpty("请在演示库使用模拟", "模拟会修改演示库存。当前为正式库，柜控通信协议尚未约定，暂不发送运动命令。", "返回小盒柜", delegate{ShowPage("cabinets");}));return;}
   var outer=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto};work.Children.Add(outer);
   var body=new StackPanel{MaxWidth=1050,HorizontalAlignment=HorizontalAlignment.Stretch};outer.Content=body;
   var notice=Txt("模拟模式 · 按钮是人工模拟柜控回报，不代表真实门锁或设备状态。确认数量只扣除独立演示库的库存。",12,Accent,true);
   notice.Margin=Gap(0,0,0,12);body.Children.Add(notice);
   var boxes=store.ListStorageBoxes().Where(b=>b.CabinetId.HasValue&&b.Span==1&&!String.IsNullOrEmpty(store.ControllerCabinetPrefix(b.CabinetId.Value))).ToList();
   var parts=store.ListParts();
   var available=boxes.Where(b=>parts.Any(p=>InStorageBox(p,b)&&p.QtyMode=="exact"&&p.QtyExact.HasValue)).ToList();
   var create=new StackPanel();create.Children.Add(Txt("1  选择盒子和物品",17,ink,true));
   create.Children.Add(Txt("仅列出机械柜的单宽盒及其中的精确数量库存。",12,muted));
   var boxItems=available.Select(b=>b.Code+" · "+b.Name+" · "+StoragePosition(b,store.ListCabinets())).ToArray();
   simulateBoxChoice=new ComboBox{ItemsSource=boxItems,SelectedIndex=available.Count==0?-1:Math.Max(0,available.FindIndex(b=>b.Id==controllerBoxId)),Margin=Gap(0,10,0,8)};
   create.Children.Add(simulateBoxChoice);simulatePartChoice=new ComboBox{Margin=Gap(0,0,0,8)};create.Children.Add(simulatePartChoice);
   Action updateParts=delegate {
    int i=simulateBoxChoice.SelectedIndex;var list=i<0?new Part[0]:parts.Where(p=>InStorageBox(p,available[i])&&p.QtyMode=="exact"&&p.QtyExact.HasValue).ToArray();
    simulatePartChoice.ItemsSource=list.Select(p=>p.Name+" · "+Quantity(p)+" · 记录 #"+p.Id).ToArray();simulatePartChoice.Tag=list;simulatePartChoice.SelectedIndex=list.Length==0?-1:0;
   };
   simulateBoxChoice.SelectionChanged+=delegate{updateParts();};updateParts();
   simulateStart=GAction("模拟下发取盒", "arrow",delegate {
    int i=simulateBoxChoice.SelectedIndex,j=simulatePartChoice.SelectedIndex;if(i<0||j<0)throw new InvalidOperationException("请选择盒子和物品。");
    controllerBoxId=available[i].Id;controllerTaskId=store.StartControllerTask(controllerBoxId,((Part[])simulatePartChoice.Tag)[j].Id).Id;ShowPage("controller");
   },1);simulateStart.IsEnabled=available.Count>0;create.Children.Add(simulateStart);body.Children.Add(Card(create));
   var tasks=store.ListControllerTasks();
   var task=tasks.FirstOrDefault(t=>t.Id==controllerTaskId)??tasks.FirstOrDefault(t=>t.State!="completed")??tasks.FirstOrDefault();
   if(task==null){var empty=Txt("尚无任务。先创建模拟示例，再选择物品。",13,muted);empty.Margin=Gap(0,18,0,0);body.Children.Add(empty);return;}
   controllerTaskId=task.Id;
   var panel=new StackPanel();panel.Children.Add(Txt("2  当前任务 · "+ControllerState(task.State),17,ink,true));
   var taskChoice=new ComboBox{ItemsSource=tasks.Select(t=>t.Id+" · "+t.BoxCode+" · "+ControllerState(t.State)).ToArray(),SelectedIndex=tasks.FindIndex(t=>t.Id==task.Id),Margin=Gap(0,10,0,10)};
   taskChoice.SelectionChanged+=delegate{if(taskChoice.SelectedIndex>=0){controllerTaskId=tasks[taskChoice.SelectedIndex].Id;ShowPage("controller");}};panel.Children.Add(taskChoice);
   panel.Children.Add(Txt("任务号  "+task.Id+"\n盒号  "+task.BoxCode+"\n原货位  "+task.Location+"\n已确认数量  "+(task.Quantity.HasValue?task.Quantity.Value.ToString(CultureInfo.InvariantCulture):"尚未确认"),13,ink));
   if(task.State=="faulted"){var warning=Txt("故障："+task.Error,12,Danger,true);warning.Margin=Gap(0,10,0,0);panel.Children.Add(warning);}
   var actions=new WrapPanel{Margin=Gap(0,12,0,6)};
   if(task.State=="fetching"){
    simulateArrived=GAction("模拟回报：已到取物口","check",delegate{store.ControllerArrived(task.Id);ShowPage("controller");},1);actions.Children.Add(simulateArrived);
   }
   if(task.State=="at_port"){
    if(!task.Quantity.HasValue){
     var entry=new StackPanel{Orientation=Orientation.Horizontal};entry.Children.Add(Txt("实际取出数量",12,ink));
     simulateQuantity=new TextBox{Width=90,Text="1",Margin=Gap(8,0,8,0)};entry.Children.Add(simulateQuantity);
     simulateConfirm=GAction("确认数量并记账","check",delegate{long amount;if(!long.TryParse(simulateQuantity.Text,NumberStyles.Integer,CultureInfo.InvariantCulture,out amount))throw new ArgumentException("请填写整数数量。");store.ConfirmControllerQuantity(task.Id,amount);InvalidateForStockChange();ShowPage("controller");},1);
     entry.Children.Add(simulateConfirm);actions.Children.Add(entry);
    } else {
     simulateReturn=GAction("模拟门已关锁 · 请求归还","arrow",delegate{store.RequestControllerReturn(task.Id,true,true);ShowPage("controller");},1);actions.Children.Add(simulateReturn);
    }
   }
   if(task.State=="returning"){
    simulateReturned=GAction("模拟回报：已归位","check",delegate{store.ControllerReturned(task.Id);ShowPage("controller");},1);actions.Children.Add(simulateReturned);
   }
   if(task.State!="completed"&&task.State!="faulted"){
    var fault=GAction("模拟故障 / 断线","warn",delegate{store.ControllerFault(task.Id,"模拟故障或断线，需核对实际状态");ShowPage("controller");});fault.Margin=Gap(8,0,0,0);actions.Children.Add(fault);
   }
   if(task.State=="faulted"){
    var resume=GAction("恢复模拟任务","arrow",delegate{store.ResumeControllerTask(task.Id);ShowPage("controller");});actions.Children.Add(resume);
    panel.Children.Add(Txt("恢复仅继续模拟状态，不代表真实设备已经安全或完成复位。",12,muted));
   }
   panel.Children.Add(actions);var card=Card(panel);card.Margin=Gap(0,0,0,12);body.Children.Insert(1,card);
  }
 }
}

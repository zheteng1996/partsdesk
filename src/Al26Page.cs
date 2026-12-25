using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace Inventory {
 internal sealed partial class Desk {
  sealed class Al26DraftItem {
   public Part Item;
   public StorageBox Box;
   public long Requested;
  }

  long al26CabinetId;
  string al26OrderId;
  readonly List<Al26DraftItem> al26Draft = new List<Al26DraftItem>();
  DispatcherTimer al26Timer;
  bool al26Automatic;
  ContentControl al26StatusHost, al26TrayHost, al26PickHost;
  string al26PickKey;
  Button al26DemoButton, al26NextButton, al26DoneButton;
  readonly Dictionary<long, TextBox> al26ActualInputs = new Dictionary<long, TextBox>();

  static string Al26Home(StorageBox box) {
   return String.Format(CultureInfo.InvariantCulture, "R{0:00}-C{1:00}", 12-box.Row, box.Column);
  }
  void Al26OpenCabinet() {
   selectedCabinet=al26CabinetId; selectedStorageBox=0; unplacedBoxes=false;
   selectedCellRow=selectedCellColumn=1; ShowPage("cabinets");
  }
  void Al26CreateCabinet() {
   var dialog=Dialog("新建 AL26B 双层取物柜",440,330);
   var shell=new DockPanel{Margin=new Thickness(20)};
   var fields=new StackPanel();
   var name=Field(fields,"柜名","双层取物柜");
   var prefix=Field(fields,"柜号","LAB-01");
   fields.Children.Add(Txt("11 层 × 9 列；最底层为 R01，最左列为 C01。",12,muted));
   var error=Txt("",12,Danger);fields.Children.Add(error);
   var save=Btn("创建",delegate {
    try {al26CabinetId=store.AddAl26Cabinet(name.Text,prefix.Text);dialog.DialogResult=true;}
    catch(Exception ex){error.Text=ex.Message;}
   },true);
   var cancel=Btn("取消",dialog.Close);cancel.IsCancel=true;
   Dock(shell,Row(save,cancel),System.Windows.Controls.Dock.Bottom);shell.Children.Add(fields);dialog.Content=shell;
   if(dialog.ShowDialog()==true){al26Draft.Clear();al26OrderId=null;ShowPage("al26");}
  }

  FrameworkElement Al26DraftEditor(Cabinet cabinet) {
   var stack=new StackPanel();
   var header=new DockPanel();
   Dock(header,GAction("查看储位", "box",Al26OpenCabinet),System.Windows.Controls.Dock.Right);
   header.Children.Add(Txt("选择领料品目",19,ink,true));stack.Children.Add(header);
   var boxes=store.ListStorageBoxes().Where(b=>b.CabinetId==cabinet.Id&&b.Span==1).ToList();
   var candidates=(from p in store.ListParts()
                   where p.QtyMode=="exact"&&p.QtyExact.GetValueOrDefault()>0
                   from b in boxes where InStorageBox(p,b)
                   orderby b.Row,b.Column,p.Name,p.Id
                   select new Al26DraftItem{Item=p,Box=b}).ToList();
   if(candidates.Count==0){
    stack.Children.Add(Txt("在「查看储位」中登记单宽盒，并在盒内录入精确数量的物品。",13,muted));
    return Card(stack);
   }
   var controls=new DockPanel{Margin=Gap(0,12,0,10)};
   var select=new ComboBox{ItemsSource=candidates.Select(x=>x.Item.Name+"  ·  "+x.Box.Code+"  ·  "+Al26Home(x.Box)+"  ·  库存 "+x.Item.QtyExact).ToArray(),SelectedIndex=0};
   var amount=new TextBox{Width=62,Text="1",ToolTip="应取数量",Margin=Gap(6,0,6,0)};
   var add=GAction("加入清单","plus",delegate {
    var entry=candidates[select.SelectedIndex];long qty;
    if(!long.TryParse(amount.Text,NumberStyles.None,CultureInfo.InvariantCulture,out qty)||qty<1||qty>entry.Item.QtyExact.Value)throw new InvalidOperationException("应取数量须为正整数，且不能超过当前库存。");
    var old=al26Draft.FirstOrDefault(d=>d.Item.Id==entry.Item.Id);
    if(old==null){entry.Requested=qty;al26Draft.Add(entry);}else old.Requested=qty;
    ShowPage("al26");
   });
   Dock(controls,add,System.Windows.Controls.Dock.Right);Dock(controls,amount,System.Windows.Controls.Dock.Right);
   controls.Children.Add(select);stack.Children.Add(controls);
   if(al26Draft.Count==0)return Card(stack);
   int distinct=al26Draft.Select(x=>x.Box.Id).Distinct().Count();
   stack.Children.Add(Txt(al26Draft.Count+" 个品目 · "+distinct+" 盒 · "+(1+(distinct-1)/8)+" 批",13,Cyan,true));
   var groups=al26Draft.Select(x=>x.Box.Id).Distinct().ToList();
   foreach(var entry in al26Draft){
    int index=groups.IndexOf(entry.Box.Id);
    var row=new DockPanel{Margin=Gap(0,4,0,0)};
    Dock(row,IconAction("close","移除 "+entry.Item.Name,delegate{al26Draft.Remove(entry);ShowPage("al26");}),System.Windows.Controls.Dock.Right);
    row.Children.Add(Txt(String.Format("第 {0} 批   {1}-{2:00}     {3} · {4}     应取 {5}",index/8+1,index/8%2==0?"A":"B",index%8+1,entry.Box.Code,entry.Item.Name,entry.Requested),12,ink));
    stack.Children.Add(row);
   }
   var start=GAction("创建领料单", "arrow",delegate{Al26SubmitDraft();},1);
   start.HorizontalAlignment=HorizontalAlignment.Left;start.Margin=Gap(0,10,0,0);stack.Children.Add(start);
   if(!demo)stack.Children.Add(Txt("实机通信待接入。创建后将保存为待派发领料单。",12,muted));
   return Card(stack);
  }

  void Al26SetupTwenty() {
   if(!demo)throw new InvalidOperationException("请在演示库创建样单。");
   var cabinet=store.ListCabinets().FirstOrDefault(c=>store.Al26CabinetPrefix(c.Id)=="AL26-DEMO");
   al26CabinetId=cabinet==null?store.AddAl26Cabinet("教学用品 · 双层演示柜","AL26-DEMO"):cabinet.Id;
   var active=store.ListAl26Orders().FirstOrDefault(o=>o.CabinetId==al26CabinetId&&(o.State=="active"||o.State=="faulted"));
   if(active!=null){al26OrderId=active.Id;ShowPage("al26");return;}
   var boxes=store.ListStorageBoxes();var parts=store.ListParts();
   var sample=new List<Al26DraftItem>();
   string[] names={"M3 螺钉","尼龙垫片","黄铜柱","小轴承","短轴","橡胶轮","联轴器","齿轮","接线端子","跳线帽","拨动开关","小灯板","导线夹","电池座","传感器支架","排针","塑料夹","扎带","六角螺母","插接件"};
   for(int i=0;i<20;i++){
    string code="AL26-D"+(i+1).ToString("00",CultureInfo.InvariantCulture);
    var box=boxes.SingleOrDefault(b=>b.Code==code);
    if(box==null){
     box=new StorageBox{Code=code,Name=names[i],Source="打印",CabinetId=al26CabinetId,Row=11-i/9,Column=i%9+1,Span=1};store.AddStorageBox(box);
    }
    if(box.CabinetId!=al26CabinetId||box.Span!=1)throw new InvalidOperationException("示例盒 "+code+" 当前未放在演示柜内，请先核对柜位。");
    var itemNames=i==0?new[]{names[i],"M3 弹簧垫圈"}:new[]{names[i]};
    foreach(var itemName in itemNames){
     var item=parts.FirstOrDefault(p=>InStorageBox(p,box)&&p.Name==itemName);
     if(item==null){
      item=new Part{Name=itemName,Category="教学用品",Box=code,QtyMode="exact",QtyExact=50,LastConfirmedAt=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture)};
      item.Id=store.Add(item);
     }
     if(item.QtyMode!="exact"||item.QtyExact.GetValueOrDefault()<1)throw new InvalidOperationException("演示库存不足，请先为 "+itemName+" 补货。");
     sample.Add(new Al26DraftItem{Box=box,Item=item,Requested=Math.Min(2,item.QtyExact.Value)});
    }
   }
   al26Draft.Clear();al26Draft.AddRange(sample);Al26SubmitDraft();
  }

  void DrawAl26Page() {
   var menu=new WrapPanel();
   if(demo){al26DemoButton=GAction("20 盒演示单","layers",Al26SetupTwenty,1);menu.Children.Add(al26DemoButton);}
   var add=GAction("新建柜子","plus",Al26CreateCabinet);add.Margin=Gap(6,0,0,0);menu.Children.Add(add);
   var work=Work("取物柜","AL26B 双层取物柜",demo?"演示库 · 柜控回报模拟":"正式库存 · 柜控通信待接入",menu);
   var cabinets=store.ListCabinets().Where(c=>store.Al26CabinetPrefix(c.Id)!=null).ToList();
   if(cabinets.Count==0){
    var intro=new StackPanel{MaxWidth=480,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(12)};
    intro.Children.Add(Txt("选择取物柜",21,ink,true));
    intro.Children.Add(Txt("新建 11 层 × 9 列柜，登记储位和盒子后可选择领料品目。"+(demo?"也可以打开 20 盒演示单。":""),14,muted));
    work.Children.Add(Card(intro));return;
   }
   if(!cabinets.Any(c=>c.Id==al26CabinetId))al26CabinetId=cabinets[0].Id;
   var cabinet=cabinets.Single(c=>c.Id==al26CabinetId);
   var toolbar=new DockPanel{Margin=Gap(0,0,0,8)};
   var choice=new ComboBox{ItemsSource=cabinets.Select(c=>store.Al26CabinetPrefix(c.Id)+"  ·  "+c.Name).ToArray(),SelectedIndex=cabinets.IndexOf(cabinet),Width=compact?190:250};
   choice.SelectionChanged+=delegate{if(choice.SelectedIndex>=0){al26CabinetId=cabinets[choice.SelectedIndex].Id;al26OrderId=null;al26Draft.Clear();Al26StopTimer();ShowPage("al26");}};
   Dock(toolbar,choice,System.Windows.Controls.Dock.Left);
   var orders=store.ListAl26Orders().Where(o=>o.CabinetId==al26CabinetId).ToList();
   var active=orders.FirstOrDefault(o=>o.State=="active"||o.State=="faulted");
   var selected=orders.FirstOrDefault(o=>o.Id==al26OrderId)??active;
   al26OrderId=selected==null?null:selected.Id;
   if(orders.Count>0){
    var choices=(active==null?new[]{"新领料单"}:new string[0]).Concat(orders.Select(o=>(o.State=="completed"?"已完成":o.State=="cancelled"?"已撤销":o.State=="faulted"?"待核对":"领料中")+" · "+o.Id)).ToArray();
    var history=new ComboBox{ItemsSource=choices,Margin=Gap(7,0,0,0),SelectedIndex=selected==null?0:orders.IndexOf(selected)+(active==null?1:0)};
    history.SelectionChanged+=delegate{
     if(history.SelectedIndex<0)return;
     int index=history.SelectedIndex-(active==null?1:0);
     al26OrderId=index<0?null:orders[index].Id;Al26StopTimer();ShowPage("al26");
    };toolbar.Children.Add(history);
   }else toolbar.Children.Add(new Border());
   Dock(work,toolbar,System.Windows.Controls.Dock.Top);
   var body=new StackPanel();var scroll=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
   if(selected==null){body.Children.Add(Al26DraftEditor(cabinet));work.Children.Add(scroll);return;}
   al26StatusHost=new ContentControl();al26TrayHost=new ContentControl{Margin=Gap(0,0,0,9)};al26PickHost=new ContentControl();al26PickKey=null;
   Dock(work,al26TrayHost,System.Windows.Controls.Dock.Top);work.Children.Add(scroll);
   body.Children.Add(al26StatusHost);body.Children.Add(al26PickHost);
   Al26RefreshOrder();
  }

  void Al26StopTimer(){al26Automatic=false;if(al26Timer!=null)al26Timer.Stop();}
  void Al26StartTimer(){
   if(!demo)return;
   if(al26Timer==null){
    al26Timer=new DispatcherTimer(DispatcherPriority.Background,Dispatcher){Interval=TimeSpan.FromMilliseconds(1000)};
    Closed+=delegate{Al26StopTimer();};
    al26Timer.Tick+=delegate{
     if(page!="al26"||!al26Automatic||al26OrderId==null){Al26StopTimer();return;}
     try{Al26Step();}
     catch(Exception ex){Al26StopTimer();Say(ex.Message);Al26RefreshOrder();}
    };
   }
   al26Automatic=true;al26Timer.Start();
  }
  void Al26SubmitDraft(){
   var request=al26Draft.Select(x=>new Al26Selection{BoxId=x.Box.Id,PartId=x.Item.Id,Requested=x.Requested});
   al26OrderId=store.StartAl26Order(al26CabinetId,request).Id;
   al26Draft.Clear();if(demo)Al26StartTimer();ShowPage("al26");
  }
  void Al26Step(){
   if(!demo||al26OrderId==null)return;
   string id=al26OrderId;
   if(store.GetAl26Order(id).State!="active"){Al26StopTimer();return;}
   var batches=store.ListAl26Batches(id);
   var closing=batches.FirstOrDefault(b=>b.State=="close_requested"||b.State=="retracting");
   var ready=batches.FirstOrDefault(b=>b.State=="ready");
   if(closing!=null){
    if(closing.State=="close_requested")store.Al26ConfirmCloseSafety(id,closing.Index,true,true);
    else store.Al26ConfirmLocked(id,closing.Index,true,true,true);
   }else if(ready!=null&&!batches.Any(b=>b.State=="open")&&batches.Where(b=>b.Index<ready.Index).All(b=>b.State=="returning"||b.State=="done")){
    store.Al26OpenTray(id,ready.Index);
   }else{
    var command=store.NextAl26Command(id);if(command==null)return;
    if(command.State=="queued")store.Al26CommandPicked(id,command.Id);
    else if(command.State=="held")store.Al26CommandDone(id,command.Id);
   }
   Al26RefreshOrder();
  }
  static string Al26PhaseLabel(string phase){
   switch(phase){
    case "empty":return "空盘";
    case "waiting":return "待装盘";
    case "filling":return "装盘中";
    case "ready":return "已备好 · 等待送出";
    case "presenting":return "送出中";
    case "open":return "可取";
    case "close_requested":return "已请求收盘";
    case "retracting":return "收盘中";
    case "returning":return "归还中";
    case "done":return "已清空";
    default:return phase;
   }
  }

  Border Al26TrayCard(string tray,string phase,int number,string[] slotHints,bool[] occupied,int total,int loaded,int returned){
   var stack=new StackPanel();var header=new DockPanel();
   var tone=phase=="open"?Good:phase=="returning"?Accent:Cyan;
   var state=Txt(Al26PhaseLabel(phase),compact?14:17,tone,true);Dock(header,state,System.Windows.Controls.Dock.Right);
   header.Children.Add(Txt(tray+(tray=="A"?" 上盘":" 下盘"),compact?17:21,ink,true));stack.Children.Add(header);
   var summary=number==0?"8 个盘格":String.Format("第 {0} 批   ·   {1} {2} / {3} 盒",number,phase=="returning"||phase=="done"?"归位":"交接",phase=="returning"||phase=="done"?returned:loaded,total);
   var progress=Txt(summary,12,muted);progress.Margin=Gap(0,4,0,6);stack.Children.Add(progress);
   var cells=new UniformGrid{Rows=1,Columns=8};
   for(int i=0;i<8;i++){
    var label=Txt((i+1).ToString("00",CultureInfo.InvariantCulture),compact?10:12,occupied[i]?ink:muted,occupied[i]);
    label.HorizontalAlignment=HorizontalAlignment.Center;
    cells.Children.Add(new Border{Child=label,ToolTip=slotHints[i],Background=occupied[i]?Graph("#23424A","#D5EDEF"):Recess,BorderBrush=occupied[i]?Cyan:line,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(3),Padding=Gap(1,4,1,4),Margin=Gap(0,0,2,0)});
   }
   stack.Children.Add(cells);return Card(stack,new Thickness(compact?8:14));
  }

  void Al26RefreshOrder(){
   if(al26OrderId==null||page!="al26")return;
   var order=store.GetAl26Order(al26OrderId);var batches=store.ListAl26Batches(order.Id);
   var items=store.ListAl26Items(order.Id);var commands=store.ListAl26Commands(order.Id);
   if(order.State!="active")Al26StopTimer();
   var trayCards=new Grid();trayCards.ColumnDefinitions.Add(new ColumnDefinition());trayCards.ColumnDefinitions.Add(new ColumnDefinition());
   foreach(string tray in new[]{"A","B"}){
    var rounds=batches.Where(b=>b.Tray==tray).ToList();
    var batch=rounds.FirstOrDefault(b=>b.State!="done")??rounds.LastOrDefault();
    var contents=items.Where(x=>batch!=null&&x.BatchIndex==batch.Index).ToList();
    bool[] occupied=new bool[8];string[] hints=new string[8];
    for(int i=0;i<8;i++){
     var box=contents.ElementAtOrDefault(i);hints[i]=tray+"-"+(i+1).ToString("00")+"  未分配";
     if(box==null)continue;
     occupied[i]=box.State=="tray"||box.State=="queued_return";
     hints[i]=box.TraySlot+"  "+box.BoxCode+"  原位 "+box.Home;
    }
    var card=Al26TrayCard(tray,batch==null?"empty":batch.State,batch==null?0:batch.Index+1,hints,occupied,contents.Count,contents.Count(x=>x.State=="tray"||x.State=="returned"||x.State=="gripper_return"||x.State=="queued_return"),contents.Count(x=>x.State=="returned"));
    card.Margin=tray=="A"?Gap(0,0,4,0):Gap(4,0,0,0);Grid.SetColumn(card,tray=="A"?0:1);trayCards.Children.Add(card);
   }
   al26TrayHost.Content=trayCards;
   var status=new StackPanel{Margin=Gap(0,0,0,10)};
   var inFlight=commands.SingleOrDefault(c=>c.State!="done");
   var last=inFlight??commands.LastOrDefault();
   if(order.State=="cancelled")status.Children.Add(Txt("未派发领料单已撤销",14,muted,true));
   else if(order.State=="faulted")status.Children.Add(Txt("故障待核对 · "+order.Error,14,Danger,true));
   else if(order.State=="completed")status.Children.Add(Txt("整单已完成 · "+items.Count+" 个盒子全部归位",14,Good,true));
   else if(last==null)status.Children.Add(Txt(demo?"等待模拟柜控接单":"领料单已保存，等待柜控派发",12,muted));
   else {
    string route=last.Kind=="fetch"?last.Home+" → "+last.TraySlot:last.TraySlot+" → "+last.Home;
    string action=last.State=="held"?"抓手持盒":last.State=="queued"?"等待抓手接盒":last.Kind=="fetch"?"已交接到盘格":"已归原位";
    status.Children.Add(Txt(action+"   "+last.BoxCode+"   "+route,12,muted));
   }
   var controls=new WrapPanel{Margin=Gap(0,6,0,0)};
   al26NextButton=null;
   if(demo&&order.State=="active"){
    var auto=GAction(al26Automatic?"暂停自动模拟":"自动模拟",al26Automatic?"clock":"arrow",delegate{
     if(al26Automatic)Al26StopTimer();else Al26StartTimer();Al26RefreshOrder();
    });controls.Children.Add(auto);
    al26NextButton=GAction("模拟一步","arrow",delegate{Al26StopTimer();Al26Step();Al26RefreshOrder();});al26NextButton.Margin=Gap(5,0,0,0);controls.Children.Add(al26NextButton);
    var fault=GAction("模拟故障","warn",delegate{Al26StopTimer();store.Al26Fault(order.Id,"模拟柜控故障，等待核对");Al26RefreshOrder();});fault.Margin=Gap(5,0,0,0);controls.Children.Add(fault);
   }else if(demo&&order.State=="faulted"){
    controls.Children.Add(GAction("核对后恢复模拟","arrow",delegate{store.Al26ResumeSimulation(order.Id);Al26RefreshOrder();}));
   }
   if(!demo&&order.State=="active"&&commands.Count==0){
    controls.Children.Add(GAction("撤销未派发单","close",delegate{store.CancelUnsentAl26Order(order.Id);al26OrderId=null;ShowPage("al26");}));
   }
   if(order.State=="completed")controls.Children.Add(GAction("新领料单","plus",delegate{al26OrderId=null;ShowPage("al26");}));
   status.Children.Add(controls);al26StatusHost.Content=status;
   var open=batches.FirstOrDefault(b=>b.State=="open");
   string key=order.Id+"/"+order.State+"/"+(open==null?"-":open.Index.ToString(CultureInfo.InvariantCulture));
   if(key!=al26PickKey){
    al26PickKey=key;al26DoneButton=null;al26ActualInputs.Clear();al26PickHost.Content=null;
    if(open!=null&&order.State=="active")al26PickHost.Content=Al26PickList(order,open,items);
   }
  }

  FrameworkElement Al26PickList(Al26Order order,Al26Batch batch,List<Al26Item> items){
   var rootPanel=new StackPanel();rootPanel.Children.Add(Txt(batch.Tray+" 盘 · 核对实际取用量",17,ink,true));
   var rows=store.ListAl26Lines(order.Id).Where(l=>l.BatchIndex==batch.Index).ToList();
   var parts=store.ListParts(true).ToDictionary(p=>p.Id);
   foreach(var lineItem in rows){
    var box=items.Single(x=>x.BoxId==lineItem.BoxId);
    var row=new DockPanel{Margin=Gap(0,5,0,0)};
    var actual=new TextBox{Width=58,Text=(lineItem.Quantity??lineItem.Requested).ToString(CultureInfo.InvariantCulture),IsReadOnly=lineItem.Quantity.HasValue};
    System.Windows.Automation.AutomationProperties.SetName(actual,box.TraySlot+" "+parts[lineItem.PartId].Name+" 实取数量");
    Dock(row,actual,System.Windows.Controls.Dock.Right);
    var requested=Txt("应取 "+lineItem.Requested+"   实取",12,muted);requested.Margin=Gap(5,0,6,0);Dock(row,requested,System.Windows.Controls.Dock.Right);
    row.Children.Add(Txt(box.TraySlot+"   "+lineItem.BoxCode+"   "+parts[lineItem.PartId].Name,13,ink));
    al26ActualInputs[lineItem.PartId]=actual;rootPanel.Children.Add(row);
   }
   var error=Txt("",12,Danger);rootPanel.Children.Add(error);
   al26DoneButton=GAction("取完 · 确认实取并请求收盘","check",delegate{
    try{
     var quantities=new Dictionary<long,long>();
     foreach(var lineItem in rows){
      long actual;
      if(!long.TryParse(al26ActualInputs[lineItem.PartId].Text,NumberStyles.None,CultureInfo.InvariantCulture,out actual)||actual<0||actual>lineItem.Requested)throw new InvalidOperationException("请为 "+parts[lineItem.PartId].Name+" 填写 0 到 "+lineItem.Requested+" 的整数。");
      quantities.Add(lineItem.PartId,actual);
     }
     store.Al26ConfirmBatch(order.Id,batch.Index,quantities);InvalidateForStockChange();store.Al26RequestClose(order.Id,batch.Index);Al26RefreshOrder();
    }catch(Exception ex){error.Text=ex.Message;}
   },1);
   al26DoneButton.HorizontalAlignment=HorizontalAlignment.Left;al26DoneButton.Margin=Gap(0,10,0,0);rootPanel.Children.Add(al26DoneButton);
   return Card(rootPanel,new Thickness(compact?10:15));
  }

  void VerifyAl26Page(string directory){
   ShowPage("al26");
   Action<Button> click=b=>{
    if(b==null||!b.IsEnabled)throw new InvalidOperationException("AL26B 验收按钮不可用。");
    b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   };
   click(al26DemoButton);Al26StopTimer();Al26RefreshOrder();
   string job=al26OrderId;var lines=store.ListAl26Lines(job);
   if(lines.Count!=21||lines.Select(l=>l.BoxId).Distinct().Count()!=20)throw new InvalidOperationException("AL26B 演示单需包含 20 盒、21 品目。");
   bool captured=false;int confirmations=0;
   for(int step=0;step<200&&store.GetAl26Order(job).State!="completed";step++){
    var batches=store.ListAl26Batches(job);
    var open=batches.SingleOrDefault(b=>b.State=="open");
    if(open!=null){
     var items=store.ListAl26Items(job);
     bool waitForPreload=open.Index==0&&batches[1].State!="ready";
     bool waitForOverlap=open.Index==1&&(batches[0].State!="done"||batches[2].State!="ready");
     if(open.Index==1&&!captured&&batches[0].State=="returning"&&items.Any(i=>i.BatchIndex==0&&i.State=="returned")){
      UpdateLayout();Snapshot(Path.Combine(directory,"al26-dual-picking.png"));captured=true;
     }
     if(!waitForPreload&&!waitForOverlap){
      if(open.Index==0){
       var first=lines.Where(x=>x.BatchIndex==0).Take(2).ToList();al26ActualInputs[first[0].PartId].Text="0";al26ActualInputs[first[1].PartId].Text="1";
      }
      click(al26DoneButton);confirmations++;
      if(store.ListAl26Batches(job).Single(b=>b.Index==open.Index).State!="close_requested")throw new InvalidOperationException("取完后应先请求收盘。");
      continue;
     }
    }
    click(al26NextButton);
   }
   if(!captured||confirmations!=3||store.GetAl26Order(job).State!="completed"||store.ListAl26Items(job).Any(i=>i.State!="returned"))throw new InvalidOperationException("AL26B 双盘 20 盒界面验收失败。");
   var ledger=store.ListAl26Lines(job);if(ledger.Count(l=>l.Quantity==0)!=1||ledger.Count(l=>l.Quantity==1)!=1||ledger.Count(l=>l.Quantity==2)!=19)throw new InvalidOperationException("AL26B 逐项实取数不匹配。");
   File.WriteAllText(Path.Combine(directory,"al26-verification.txt"),"PASS 20 distinct boxes, 21 item lines, A8 / B8 / A4; B picking while A returns; per-line zero and short quantities; retract request before safety report and then closed/locked; all boxes confirmed home.");
  }
 }
}

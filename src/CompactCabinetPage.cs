using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Inventory {
 internal sealed partial class Desk {
  long selectedCabinet, selectedStorageBox, selectedBoxProject;
  int selectedCellRow = 1, selectedCellColumn = 1;
  bool unplacedBoxes;
  string cabinetQuery = "";
  TextBox cabinetSearch;
  Grid cabinetGrid;
  ScrollViewer cabinetScroller;
  ContentControl cabinetPreview;
  Dictionary<long, Button> cabinetBoxButtons = new Dictionary<long, Button>();
  Dictionary<string, Button> cabinetEmptyButtons = new Dictionary<string, Button>();
  Action<Window, TextBox[], ComboBox[], Button> boxFormProbe;
  Action<Window, TextBox, TextBox, TextBox, Button> cabinetFormProbe;
  Action<Window, TextBox, TextBox, Button> projectFormProbe;

  static bool InStorageBox(Part part, StorageBox box) {
   return string.Equals((part.Box ?? "").Trim(), box.Code, StringComparison.OrdinalIgnoreCase);
  }
  static string CellName(int row, int column) {
   return row.ToString("00", CultureInfo.InvariantCulture) + "-" + column.ToString("00", CultureInfo.InvariantCulture);
  }
  string StoragePosition(StorageBox box, IList<Cabinet> cabinets) {
   var cabinet = cabinets.FirstOrDefault(c => c.Id == box.CabinetId);
   if(cabinet==null)return "待摆放";
   string prefix=MechanicalPrefix(cabinet);
   string address=String.IsNullOrEmpty(prefix)?CellName(box.Row,box.Column):prefix+"-"+DisplayCell(cabinet,true,box.Row,box.Column);
   return cabinet.Name + " / " + address + (box.Span == 2 ? " · 双宽" : "");
  }
  string MechanicalPrefix(Cabinet cabinet) {
   return cabinet.Rows == 11 && cabinet.Columns == 9
    ? store.Al26CabinetPrefix(cabinet.Id) : store.ControllerCabinetPrefix(cabinet.Id);
  }
  static string DisplayCell(Cabinet cabinet, bool mechanical, int row, int column) {
   return mechanical ? String.Format(CultureInfo.InvariantCulture, "R{0:00}-C{1:00}", cabinet.Rows + 1 - row, column) : CellName(row, column);
  }
  Brush BoxTone(StorageBox box) {
   return box.ProjectId.HasValue ? Cyan : box.Source == "打印" ? Good : Accent;
  }
  TextBlock CabinetText(string value, double size, Brush color = null, bool bold = false) {
   return OneLine(value, size, color ?? ink, bold);
  }
  UIElement CabinetEmpty(string title, string description, string action, Action run) {
   var content = new StackPanel { Margin = new Thickness(26), MaxWidth = 540, VerticalAlignment = VerticalAlignment.Center };
   content.Children.Add(Mark("box", Cyan, 38));
   var head = Txt(title, 23, ink, true); head.Margin = Gap(0, 18, 0, 8); content.Children.Add(head);
   content.Children.Add(Txt(description, 13, muted));
   var button = GAction(action, "plus", run, 1); button.HorizontalAlignment = HorizontalAlignment.Left;
   button.Margin = Gap(0, 18, 0, 0); content.Children.Add(button);
   return Card(content);
  }
  void DrawCabinetPage() {
   var cabinets = store.ListCabinets();
   var boxes = store.ListStorageBoxes();
   var projects = store.ListBoxProjects();
   var parts = store.ListParts();
   if (selectedCabinet == 0 || !cabinets.Any(c => c.Id == selectedCabinet)) selectedCabinet = cabinets.Select(c => c.Id).FirstOrDefault();
   var cabinet = cabinets.FirstOrDefault(c => c.Id == selectedCabinet);
   if(cabinets.Count==0)unplacedBoxes=true;
   var tools = new WrapPanel();
   tools.Children.Add(GAction("新建柜子", "plus", NewCabinet));
   var mechanical=GAction("添加机械柜", "layers", NewMechanicalCabinet);mechanical.Margin=Gap(8,0,0,0);tools.Children.Add(mechanical);
   var add = GAction("登记盒子", "box", delegate { EditStorageBox(null); }, 1); add.Margin = Gap(8, 0, 0, 0); tools.Children.Add(add);
   var work = Work("我的收纳", "小盒柜", "按实际格口找盒子，按盒码管理里面的物品。", tools);
   if (cabinets.Count == 0 && boxes.Count == 0) {
    work.Children.Add(CabinetEmpty("从一组小盒柜开始", "填写柜子的行列数，再把打印或采购的盒子放到对应格口。已有库存可按原盒号绑定。", "创建第一个柜子", NewCabinet));
    return;
   }
   var toolbar = new DockPanel { Margin = Gap(0, 0, 0, 14) };
   var choices = cabinets.Select(c => c.Name + " · " + c.Columns + " 列 × " + c.Rows + " 行").Concat(new[] { "待摆放的盒子" }).ToList();
   var cabinetChoice = new ComboBox { Width = compact ? 185 : 230, ItemsSource = choices,
    SelectedIndex = unplacedBoxes ? cabinets.Count : Math.Max(0, cabinets.FindIndex(c => c.Id == selectedCabinet)), Margin = Gap(0, 0, 10, 0) };
   System.Windows.Automation.AutomationProperties.SetName(cabinetChoice, "选择小盒柜");
   Dock(toolbar, cabinetChoice, System.Windows.Controls.Dock.Left);
   var searchWrap = new Grid();
   cabinetSearch = new TextBox { Text = cabinetQuery, ToolTip = "输入盒码、物品名称或项目名；扫码后按 Enter 定位" };
   System.Windows.Automation.AutomationProperties.SetName(cabinetSearch, "搜索盒码、物品或项目");
   searchWrap.Children.Add(cabinetSearch);
   var placeholder = Txt("搜索盒码、物品或项目   /   扫码后按 Enter", 12, muted);
   placeholder.Margin = Gap(11, 0, 0, 0); placeholder.IsHitTestVisible = false;
   placeholder.Visibility = cabinetQuery.Length == 0 ? Visibility.Visible : Visibility.Collapsed; searchWrap.Children.Add(placeholder);
   toolbar.Children.Add(searchWrap); Dock(work, toolbar, System.Windows.Controls.Dock.Top);
   cabinetChoice.SelectionChanged += delegate {
    unplacedBoxes = cabinetChoice.SelectedIndex == cabinets.Count;
    if (!unplacedBoxes) selectedCabinet = cabinets[cabinetChoice.SelectedIndex].Id;
    selectedStorageBox = 0; selectedCellRow = selectedCellColumn = 1; ShowPage("cabinets");
   };
   cabinetSearch.TextChanged += delegate {
    cabinetQuery = cabinetSearch.Text;
    placeholder.Visibility = cabinetQuery.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    foreach (var entry in cabinetBoxButtons) {
     var box = boxes.First(b => b.Id == entry.Key);
     entry.Value.Opacity = BoxSearchMatches(box, cabinetQuery, parts, projects) ? 1 : .25;
    }
   };
   cabinetSearch.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
    if (e.Key != Key.Enter) return;
    e.Handled = true;
    var hits = boxes.Where(b => BoxSearchMatches(b, cabinetQuery, parts, projects)).ToList();
    var exact = boxes.FirstOrDefault(b => string.Equals(b.Code, cabinetQuery.Trim(), StringComparison.OrdinalIgnoreCase));
    if (exact != null) LocateStorageBox(exact);
    else if (hits.Count == 1) LocateStorageBox(hits[0]);
    else Say(hits.Count == 0 ? "没有匹配的盒子，请检查盒码" : "找到 " + hits.Count + " 个盒子，输入完整盒码可跨柜定位");
   };
   var placed = boxes.Where(b => unplacedBoxes ? !b.CabinetId.HasValue : b.CabinetId == selectedCabinet).ToList();
   if (selectedStorageBox != 0 && !placed.Any(b => b.Id == selectedStorageBox)) selectedStorageBox = 0;
   var columns = new Grid();
   columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
   columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(compact ? 245 : 314) });
   work.Children.Add(columns);
   var cabinetBody = new DockPanel { Margin = new Thickness(compact ? 10 : 18) };
   var status = new DockPanel { Margin = Gap(0, 0, 0, 12) };
   int total = cabinet == null ? 0 : cabinet.Rows * cabinet.Columns;
   int used = placed.Sum(b => b.Span);
   var nameLabel = CabinetText(unplacedBoxes ? "待摆放" : cabinet.Name, 18, ink, true); status.Children.Add(nameLabel);
   Dock(cabinetBody, status, System.Windows.Controls.Dock.Top);
   var count = CabinetText(unplacedBoxes ? placed.Count + " 盒" : placed.Count + " 盒  /  " + total + " 格位     ·     空余 " + (total - used) + " 格", 12, muted);
   count.Margin = Gap(0, 0, 0, 14); Dock(cabinetBody, count, System.Windows.Controls.Dock.Top);
   bool mechanicalSlots = cabinet!=null && !String.IsNullOrEmpty(MechanicalPrefix(cabinet));
   if(!unplacedBoxes && mechanicalSlots) {
    var direction=Txt("机械层号从下往上：R01 在最底层",11,muted);direction.Margin=Gap(0,0,0,9);Dock(cabinetBody,direction,System.Windows.Controls.Dock.Top);
   }
   if (!unplacedBoxes && total > 0) {
    var meter = new Grid { Height = 3, Margin = Gap(0, 0, 0, 13), Background = line };
    meter.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, used), GridUnitType.Star) });
    meter.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, total - used), GridUnitType.Star) });
    meter.Children.Add(new Border { Background = Cyan }); Dock(cabinetBody, meter, System.Windows.Controls.Dock.Top);
   }
   var legend = new WrapPanel { Margin = Gap(0, 12, 0, 0) };
   foreach (var pair in new[] { Tuple.Create("项目盒", Cyan), Tuple.Create("打印盒", Good), Tuple.Create("采购 / 其他", Accent) }) {
    var label = Row(new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = pair.Item2, VerticalAlignment = VerticalAlignment.Center }, CabinetText(pair.Item1, 10.5, muted));
    label.Margin = Gap(0, 0, 12, 0); legend.Children.Add(label);
   }
   Dock(cabinetBody, legend, System.Windows.Controls.Dock.Bottom);
   cabinetGrid = new Grid { VerticalAlignment = VerticalAlignment.Top };
   cabinetBoxButtons.Clear(); cabinetEmptyButtons.Clear();
   cabinetPreview = new ContentControl();
   var panel = Card(cabinetPreview, new Thickness(0)); panel.Margin = Gap(12, 0, 0, 0);
   Grid.SetColumn(panel, 1); columns.Children.Add(panel);
   Action<StorageBox, int, int> select = (box, row, col) => {
    selectedStorageBox = box == null ? 0 : box.Id; selectedCellRow = row; selectedCellColumn = col;
    foreach (var entry in cabinetBoxButtons) {
     var chosen = entry.Key == selectedStorageBox;
     entry.Value.Background = chosen ? Graph("#243946", "#E8F4FA") : Recess;
     entry.Value.BorderBrush = chosen ? Cyan : line;
     entry.Value.BorderThickness = new Thickness(chosen ? 2 : 1);
    }
    foreach (var entry in cabinetEmptyButtons) entry.Value.BorderBrush = box == null && entry.Key == CellName(row, col) ? Cyan : line;
    cabinetPreview.Content = BoxDetail(box, cabinets, projects, parts);
   };
   int gridColumns = unplacedBoxes ? 2 : cabinet.Columns;
   for (int c = 0; c < gridColumns; c++) cabinetGrid.ColumnDefinitions.Add(new ColumnDefinition());
   int gridRows = unplacedBoxes ? Math.Max(1, (placed.Count + 1) / 2) : cabinet.Rows;
   for (int row = 0; row < gridRows; row++) cabinetGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
   int ix = 0;
   foreach (var box in placed) {
    int row = unplacedBoxes ? ix / 2 : box.Row - 1;
    int col = unplacedBoxes ? ix % 2 : box.Column - 1; ix++;
    var contents = parts.Where(p => InStorageBox(p, box)).ToList();
    var body = new StackPanel();
    var code = new DockPanel();
    var cue = new Border { Width = 5, Height = 14, Background = BoxTone(box), CornerRadius = new CornerRadius(2), Margin = Gap(0, 0, 7, 0) };
    Dock(code, cue, System.Windows.Controls.Dock.Left);
    code.Children.Add(CabinetText(box.Code, 12, BoxTone(box), true)); body.Children.Add(code);
    var title = CabinetText(box.Name, compact ? 11.5 : 13, ink, true); title.Margin = Gap(0, 6, 0, 4); body.Children.Add(title);
    body.Children.Add(CabinetText(contents.Count == 0 ? "空盒" : contents.Count + " 种物品", 10.5, muted));
    body.Children.Add(new Border { Width = 24, Height = 3, Background = muted, Opacity = .36, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Center, Margin = Gap(0, 9, 0, 0) });
    var button = Btn(box.Code, delegate { select(box, box.Row, box.Column); });
    button.Content = body; button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
    button.Padding = new Thickness(compact ? 8 : 11); button.Margin = new Thickness(3);
    button.Background = Recess; button.MinWidth = 95;
    button.ToolTip = box.Code + " · " + box.Name + "\n" + StoragePosition(box, cabinets);
    System.Windows.Automation.AutomationProperties.SetName(button, "选择盒子 " + box.Code);
    button.Opacity = BoxSearchMatches(box, cabinetQuery, parts, projects) ? 1 : .25;
    Grid.SetRow(button, row); Grid.SetColumn(button, col); Grid.SetColumnSpan(button, unplacedBoxes ? 1 : box.Span);
    cabinetGrid.Children.Add(button); cabinetBoxButtons.Add(box.Id, button);
   }
   if (!unplacedBoxes) {
    for (int r = 1; r <= cabinet.Rows; r++) for (int c = 1; c <= cabinet.Columns; c++) {
     if (placed.Any(b => b.Row == r && c >= b.Column && c < b.Column + b.Span)) continue;
     int row = r, col = c;
     var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
     string cellLabel=DisplayCell(cabinet,mechanicalSlots,r,c);
     body.Children.Add(CabinetText("＋", 19, muted)); body.Children.Add(CabinetText(cellLabel, 10, muted));
     var button = Btn("空格 " + CellName(r, c), delegate { select(null, row, col); });
     button.Content = body; button.MinHeight = compact ? 83 : 92; button.MinWidth = 95;
     button.Margin = new Thickness(3); button.Background = Brushes.Transparent; button.BorderBrush = line;
     System.Windows.Automation.AutomationProperties.SetName(button, "选择空格 " + CellName(r, c));
     Grid.SetRow(button, r - 1); Grid.SetColumn(button, c - 1); cabinetGrid.Children.Add(button); cabinetEmptyButtons.Add(CellName(r, c), button);
    }
   }
   cabinetScroller=new ScrollViewer { Content = cabinetGrid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
   cabinetBody.Children.Add(cabinetScroller);
   columns.Children.Add(Card(cabinetBody, new Thickness(0)));
   var chosenBox=placed.FirstOrDefault(b => b.Id == selectedStorageBox);
   if(chosenBox==null&&!unplacedBoxes)chosenBox=placed.FirstOrDefault(b=>b.Row==selectedCellRow&&selectedCellColumn>=b.Column&&selectedCellColumn<b.Column+b.Span);
   select(chosenBox, selectedCellRow, selectedCellColumn);
  }
  bool BoxSearchMatches(StorageBox box, string query, List<Part> parts, List<BoxProject> projects) {
   var project = projects.FirstOrDefault(p => p.Id == box.ProjectId);
   string text = string.Join(" ", box.Code, box.Name, box.Size, box.Source, box.Note, project == null ? "" : project.Name,
    string.Join(" ", parts.Where(p => InStorageBox(p, box)).Select(p => p.Name + " " + p.Value + " " + p.Category)));
   return (query ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries).All(t => text.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0);
  }
  void LocateStorageBox(StorageBox box) {
   selectedStorageBox = box.Id; unplacedBoxes = !box.CabinetId.HasValue;
   if (box.CabinetId.HasValue) selectedCabinet = box.CabinetId.Value;
   cabinetQuery = ""; ShowPage("cabinets");
   UpdateLayout();
   Button target;
   if(cabinetBoxButtons.TryGetValue(box.Id,out target)){
    var point=target.TransformToAncestor(cabinetGrid).Transform(new Point(0,0));
    cabinetScroller.ScrollToVerticalOffset(point.Y);cabinetScroller.ScrollToHorizontalOffset(point.X);UpdateLayout();
   }
   Say("已定位 " + box.Code + " · " + box.Name);
  }
  UIElement BoxDetail(StorageBox box, List<Cabinet> cabinets, List<BoxProject> projects, List<Part> parts) {
   var selected=cabinets.FirstOrDefault(c=>c.Id==selectedCabinet);
   if (box == null) return CabinetEmpty(unplacedBoxes ? "选择一个盒子" : "空格 " + DisplayCell(selected,selected!=null&&!String.IsNullOrEmpty(MechanicalPrefix(selected)),selectedCellRow,selectedCellColumn),
    unplacedBoxes ? "盒子可暂放桌面，稍后再指定柜位。" : "登记一个单宽或双宽盒，也可在盒子详情中把已有盒子移到这里。", "登记盒子", delegate { EditStorageBox(null); });
   var shell = new StackPanel { Margin = new Thickness(compact ? 13 : 18) };
   var header = new StackPanel();
   header.Children.Add(CabinetText("盒子详情", 11, muted));
   var code = CabinetText(box.Code, 26, Cyan, true); code.Margin = Gap(0, 8, 0, 3); header.Children.Add(code);
   header.Children.Add(Txt(box.Name, 18, ink, true));
   var position = Txt(StoragePosition(box, cabinets), 12, muted); position.Margin = Gap(0, 7, 0, 13); header.Children.Add(position);
   var edit = GAction("编辑 / 移动盒子", "box", delegate { EditStorageBox(box); });
   edit.Margin = Gap(0, 0, 0, 13); header.Children.Add(edit);
   shell.Children.Add(header);
   if(box.CabinetId.HasValue && !String.IsNullOrEmpty(store.Al26CabinetPrefix(box.CabinetId.Value))) {
    var order=GAction("进入 AL26B 领料", "layers",delegate{
     if(al26CabinetId!=box.CabinetId.Value){
      Al26StopTimer();al26Draft.Clear();al26OrderId=null;al26CabinetId=box.CabinetId.Value;
     }
     ShowPage("al26");
    },2);
    order.Margin=Gap(0,0,0,12); shell.Children.Add(order);
   }
   if(box.CabinetId.HasValue&&!String.IsNullOrEmpty(store.ControllerCabinetPrefix(box.CabinetId.Value))) {
    var simulate=GAction("模拟取盒任务", "layers", delegate {controllerBoxId=box.Id;ShowPage("controller");},2);
    simulate.Margin=Gap(0,0,0,12);shell.Children.Add(simulate);
   }
   var body = new StackPanel();
   body.Children.Add(CabinetText(box.Source + "  ·  " + (box.Span == 2 ? "双宽 / 占 2 格" : "单宽 / 占 1 格"), 12, BoxTone(box), true));
   if (!string.IsNullOrWhiteSpace(box.Size)) { var size = Txt(box.Size, 12, muted); size.Margin = Gap(0, 5, 0, 0); body.Children.Add(size); }
   var project = projects.FirstOrDefault(p => p.Id == box.ProjectId);
   if (project != null) {
    var projectButton = GAction(project.Name, "folder", delegate { selectedBoxProject = project.Id; ShowPage("projects"); }, 2);
    projectButton.Margin = Gap(0, 14, 0, 3); body.Children.Add(projectButton);
   } else { var free = Txt("公共库存 · 未关联项目", 11, muted); free.Margin = Gap(0, 12, 0, 0); body.Children.Add(free); }
   if (!string.IsNullOrWhiteSpace(box.Note)) { var note = Txt(box.Note, 12, muted); note.Margin = Gap(0, 10, 0, 0); body.Children.Add(note); }
   var items = parts.Where(p => InStorageBox(p, box)).ToList();
   var lineHead = new DockPanel { Margin = Gap(0, 18, 0, 9) };
   var add = IconAction("plus", "新增盒内物品", delegate { Edit(null, box.Code, "cabinets"); });
   Dock(lineHead, add, System.Windows.Controls.Dock.Right); lineHead.Children.Add(CabinetText("盒内物品  " + items.Count, 13, ink, true)); body.Children.Add(lineHead);
   if (items.Count == 0) body.Children.Add(Txt("这个盒子还没有物品。点 + 登记第一件。", 12, muted));
   foreach (var p in items) {
    var row = new StackPanel(); row.Children.Add(Txt(p.Name, 12.5, ink, true));
    row.Children.Add(Txt((p.Category ?? "") + "  ·  " + Quantity(p) + (p.QtyMode == "presence" ? "" : " 件"), 11, muted));
    var open = Btn(p.Name, delegate { OpenBoxItem(p); }); open.Content = row; open.Background = Recess;
    open.Padding = Gap(10, 8, 10, 8); open.Margin = Gap(0, 0, 0, 7); open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
    body.Children.Add(open);
   }
   shell.Children.Add(body);
   return new ScrollViewer {Content=shell,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
  }
  void OpenBoxItem(Part p) {
   stockQuery = ""; stockScope = "全部"; stockSelection = p.Id; stockLocation = LocKey(p); ShowPage("stock");
  }
 }
}

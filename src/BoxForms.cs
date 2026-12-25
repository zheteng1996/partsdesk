using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Inventory {
 internal sealed partial class Desk {
  ComboBox BoxChoice(Panel host, string title, string[] values, int selection) {
   host.Children.Add(Caption(title));
   var input = new ComboBox { ItemsSource = values, SelectedIndex = Math.Max(0, selection), Margin = Gap(0, 0, 0, 12) };
   System.Windows.Automation.AutomationProperties.SetName(input, title); host.Children.Add(input); return input;
  }
  int FormNumber(TextBox input, string label) {
   int value;
   if (!int.TryParse(input.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) throw new ArgumentException(label + "需填写整数。");
   return value;
  }
  void NewMechanicalCabinet() {
   var dialog=Dialog("添加机械柜",480,505);
   var shell=new DockPanel{Margin=new Thickness(22)};var fields=new StackPanel();
   var model=BoxChoice(fields,"柜型",new[]{"AL26B · 11 层 × 9 列 · 双盘","A144 · 16 层 × 9 列 · 单盒"},0);
   var name=Field(fields,"柜子名称","AL26B 双层取物柜");
   var prefix=Field(fields,"柜号","LAB-01");
   model.SelectionChanged+=delegate{
    if(name.Text=="AL26B 双层取物柜" || name.Text=="C03 机械柜") name.Text=model.SelectedIndex==0?"AL26B 双层取物柜":"C03 机械柜";
    if(prefix.Text=="LAB-01" || prefix.Text=="C03-A144") prefix.Text=model.SelectedIndex==0?"LAB-01":"C03-A144";
   };
   fields.Children.Add(Txt("R01 在最底层，C01 在最左列。",12,muted));
   var error=Txt("",12,Danger);error.Margin=Gap(0,10,0,8);
   var save=Btn("创建机械柜",delegate{try{
    selectedCabinet=model.SelectedIndex==0?store.AddAl26Cabinet(name.Text,prefix.Text):store.AddControllerCabinet(name.Text,prefix.Text);
    unplacedBoxes=false;selectedStorageBox=0;selectedCellRow=selectedCellColumn=1;dialog.DialogResult=true;
   }catch(Exception ex){error.Text=ex.Message;}},true);
   var cancel=Btn("取消",dialog.Close);cancel.IsCancel=true;
   var bottom=new StackPanel();bottom.Children.Add(error);bottom.Children.Add(Row(save,cancel));Dock(shell,bottom,System.Windows.Controls.Dock.Bottom);
   shell.Children.Add(fields);dialog.Content=shell;
   if(dialog.ShowDialog()==true){ShowPage("cabinets");Say("已创建机械柜，可登记储位中的盒子");}
  }
  void NewCabinet() {
   var dialog = Dialog("新建小盒柜", 460, 485);
   var shell = new DockPanel { Margin = new Thickness(22) };
   var form = new StackPanel();
   var name = Field(form, "柜子名称", ""); name.MaxLength = 80;
   var columns = Field(form, "列数（从左到右，1–12）", "4");
   var rows = Field(form, "行数（从上到下，1–12）", "6");
   form.Children.Add(Txt("按现有柜子的格口排列填写。双宽盒在同一行占两个相邻格口。", 12, muted));
   var error = Txt("", 12, Danger);
   var save = Btn("创建柜子", delegate {
    try {
     selectedCabinet = store.AddCabinet(name.Text, FormNumber(rows, "行数"), FormNumber(columns, "列数"));
     unplacedBoxes = false; selectedStorageBox = 0; selectedCellRow = selectedCellColumn = 1; dialog.DialogResult = true;
    } catch (Exception ex) { error.Text = ex.Message; }
   }, true);
   var cancel = Btn("取消", dialog.Close); cancel.IsCancel = true;
   var bottom = new StackPanel(); bottom.Children.Add(error); bottom.Children.Add(Row(save, cancel));
   Dock(shell, bottom, System.Windows.Controls.Dock.Bottom);
   shell.Children.Add(new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }); dialog.Content = shell;
   dialog.Loaded += delegate { name.Focus(); };
   if (cabinetFormProbe != null) dialog.ContentRendered += delegate {
    dialog.Dispatcher.BeginInvoke(new Action(delegate { cabinetFormProbe(dialog, name, rows, columns, save); }));
   };
   if (dialog.ShowDialog() == true) { ShowPage("cabinets"); Say("柜子已创建，可选择空格登记盒子"); }
  }
  void EditStorageBox(StorageBox existing) {
   var box = existing == null ? null : store.GetStorageBox(existing.Id);
   var cabinets = store.ListCabinets(); var projects = store.ListBoxProjects();
   var dialog = Dialog(box == null ? "登记盒子" : "编辑 / 移动 " + box.Code, 615, 775);
   var shell = new DockPanel { Margin = new Thickness(22) };
   var grid = new Grid(); grid.ColumnDefinitions.Add(new ColumnDefinition());
   grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) }); grid.ColumnDefinitions.Add(new ColumnDefinition());
   var left = new StackPanel(); var right = new StackPanel(); grid.Children.Add(left); Grid.SetColumn(right, 2); grid.Children.Add(right);
   var code = Field(left, "固定盒码 · 字母、数字、- 或 _", box == null ? "" : box.Code); code.MaxLength = 32; code.IsReadOnly = box != null;
   var name = Field(right, "盒子名称", box == null ? "" : box.Name); name.MaxLength = 80;
   var source = BoxChoice(left, "来源", new[] { "打印", "采购", "其他" }, box == null ? 0 : Array.IndexOf(new[] { "打印", "采购", "其他" }, box.Source));
   var span = BoxChoice(right, "占用格口", new[] { "单宽 · 1 格", "双宽 · 2 格" }, box == null ? 0 : box.Span - 1);
   var size = Field(left, "外形尺寸 mm（宽 × 深 × 高，可留空）", box == null ? "" : box.Size); size.MaxLength = 80;
   var project = BoxChoice(right, "所属项目", new[] { "公共库存 · 未关联" }.Concat(projects.Select(p => p.Name)).ToArray(), box == null ? 0 : projects.FindIndex(p => p.Id == box.ProjectId) + 1);
   long? chosenCabinet = box == null ? (unplacedBoxes || selectedCabinet == 0 ? (long?)null : selectedCabinet) : box.CabinetId;
   var location = BoxChoice(left, "放在哪个柜子", new[] { "待摆放 / 暂放桌面" }.Concat(cabinets.Select(c => c.Name)).ToArray(), cabinets.FindIndex(c => c.Id == chosenCabinet) + 1);
   var row = Field(right, "所在行（从上到下）", (box == null ? selectedCellRow : Math.Max(1, box.Row)).ToString(CultureInfo.InvariantCulture));
   var column = Field(left, "起始列（从左到右）", (box == null ? selectedCellColumn : Math.Max(1, box.Column)).ToString(CultureInfo.InvariantCulture));
   var note = Field(right, "备注（可留空）", box == null ? "" : box.Note); note.MaxLength = 500; note.AcceptsReturn = true; note.Height = 72; note.TextWrapping = TextWrapping.Wrap;
   Action enable = delegate { row.IsEnabled = column.IsEnabled = location.SelectedIndex > 0; }; location.SelectionChanged += delegate { enable(); }; enable();
   left.Children.Add(Txt("盒码跟随盒子，换柜位后保持不变。", 11, muted));
   if (box == null) right.Children.Add(Txt("使用已有库存的盒号时，将按该盒号显示已有物品。", 11, muted));
   var warning = Txt("", 12, Danger); warning.Margin = Gap(0, 10, 0, 8);
   var save = Btn("保存盒子", delegate {
    try {
     var next = new StorageBox {
      Id = box == null ? 0 : box.Id, Revision = box == null ? 0 : box.Revision, Code = code.Text, Name = name.Text,
      Source = (string)source.SelectedItem, Size = size.Text, Note = note.Text, Span = span.SelectedIndex + 1,
      CabinetId = location.SelectedIndex == 0 ? (long?)null : cabinets[location.SelectedIndex - 1].Id,
      ProjectId = project.SelectedIndex == 0 ? (long?)null : projects[project.SelectedIndex - 1].Id,
      Row = location.SelectedIndex == 0 ? 0 : FormNumber(row, "行"), Column = location.SelectedIndex == 0 ? 0 : FormNumber(column, "列")
     };
     if (box == null) next.Id = store.AddStorageBox(next); else store.UpdateStorageBox(next);
     selectedStorageBox = next.Id; unplacedBoxes = !next.CabinetId.HasValue;
     if (next.CabinetId.HasValue) selectedCabinet = next.CabinetId.Value;
     selectedCellRow = next.Row; selectedCellColumn = next.Column; dialog.DialogResult = true;
    } catch (Exception ex) { warning.Text = ex.Message; }
   }, true);
   var cancel = Btn("取消", dialog.Close); cancel.IsCancel = true;
   var actions = Row(save, cancel);
   if (box != null) {
    var remove = Btn("删除空盒记录", delegate {
     try {
      if (MessageBox.Show(dialog, "删除 " + box.Code + " 的盒子登记？有库存记录的盒子需要先处理库存。", "删除空盒记录", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
      store.DeleteStorageBox(box.Id, box.Revision); selectedStorageBox = 0; dialog.DialogResult = true;
     } catch (Exception ex) { warning.Text = ex.Message; }
    }); actions.Children.Add(remove);
   }
   var bottom = new StackPanel(); bottom.Children.Add(warning); bottom.Children.Add(actions); Dock(shell, bottom, System.Windows.Controls.Dock.Bottom);
   shell.Children.Add(new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }); dialog.Content = shell;
   dialog.Loaded += delegate { if (box == null) code.Focus(); else name.Focus(); };
   if (boxFormProbe != null) dialog.ContentRendered += delegate {
    dialog.Dispatcher.BeginInvoke(new Action(delegate { boxFormProbe(dialog, new[] { code, name, size, row, column, note }, new[] { source, span, project, location }, save); }));
   };
   if (dialog.ShowDialog() == true) { cabinetQuery = ""; ShowPage("cabinets"); Say("盒子信息已保存"); }
  }
  void NewBoxProject() {
   var dialog = Dialog("新建项目", 470, 405);
   var shell = new DockPanel { Margin = new Thickness(22) };
   var form = new StackPanel();
   var name = Field(form, "项目名称", ""); name.MaxLength = 80;
   var note = Field(form, "项目说明", ""); note.MaxLength = 500; note.Height = 105; note.AcceptsReturn = true; note.TextWrapping = TextWrapping.Wrap;
   var error = Txt("", 12, Danger);
   var save = Btn("创建项目", delegate {
    try { selectedBoxProject = store.AddBoxProject(name.Text, note.Text); dialog.DialogResult = true; }
    catch (Exception ex) { error.Text = ex.Message; }
   }, true);
   var cancel = Btn("取消", dialog.Close); cancel.IsCancel = true;
   var bottom = new StackPanel(); bottom.Children.Add(error); bottom.Children.Add(Row(save, cancel)); Dock(shell, bottom, System.Windows.Controls.Dock.Bottom);
   shell.Children.Add(form); dialog.Content = shell; dialog.Loaded += delegate { name.Focus(); };
   if (projectFormProbe != null) dialog.ContentRendered += delegate { dialog.Dispatcher.BeginInvoke(new Action(delegate { projectFormProbe(dialog, name, note, save); })); };
   if (dialog.ShowDialog() == true) { ShowPage("projects"); Say("项目已创建，在盒子详情中关联项目"); }
  }
 }
}

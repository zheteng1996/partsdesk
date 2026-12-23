using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Inventory {
 internal sealed partial class Desk {
  void DrawBoxProjects() {
   var projects = store.ListBoxProjects();
   var boxes = store.ListStorageBoxes(); var cabinets = store.ListCabinets(); var items = store.ListParts();
   var work = Work("项目收纳", "项目用料", "把同一项目的盒子放在一起看，直接找到每一件物品。", GAction("新建项目", "plus", NewBoxProject, 1));
   if (projects.Count == 0) {
    work.Children.Add(CabinetEmpty("给正在做的项目建个清单", "创建项目后，在盒子详情里关联项目。一个项目可以分放在多个盒子、多个柜子中。", "创建第一个项目", NewBoxProject)); return;
   }
   if (!projects.Any(p => p.Id == selectedBoxProject)) selectedBoxProject = projects[0].Id;
   var selected = projects.First(p => p.Id == selectedBoxProject);
   var grid = new Grid(); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(compact ? 180 : 240) });
   grid.ColumnDefinitions.Add(new ColumnDefinition()); work.Children.Add(grid);
   var list = new StackPanel();
   foreach (var project in projects) {
    var projectBoxes = boxes.Where(b => b.ProjectId == project.Id).ToList();
    var body = new StackPanel(); body.Children.Add(Txt(project.Name, 15, ink, true));
    var count = Txt(projectBoxes.Count + " 个盒子", 11, muted); count.Margin = Gap(0, 7, 0, 0); body.Children.Add(count);
    var button = Btn(project.Name, delegate { selectedBoxProject = project.Id; ShowPage("projects"); });
    button.Content = body; button.HorizontalContentAlignment = HorizontalAlignment.Stretch; button.Padding = new Thickness(15); button.Margin = Gap(0, 0, 0, 8);
    button.Background = project.Id == selected.Id ? Graph("#243946", "#E8F4FA") : Panel;
    button.BorderBrush = project.Id == selected.Id ? Cyan : line;
    list.Children.Add(button);
   }
   grid.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = Gap(0, 0, 14, 0) });
   var linked = boxes.Where(b => b.ProjectId == selected.Id).ToList();
   var stock = items.Where(p => linked.Any(b => InStorageBox(p, b))).ToList();
   var details = new DockPanel();
   var summary = new StackPanel();
   summary.Children.Add(Txt(selected.Name, 26, ink, true));
   if (!string.IsNullOrWhiteSpace(selected.Note)) { var desc = Txt(selected.Note, 13, muted); desc.Margin = Gap(0, 8, 0, 0); summary.Children.Add(desc); }
   var stats = new WrapPanel { Margin = Gap(0, 18, 0, 16) };
   foreach (var item in new[] { linked.Count + " 盒", stock.Select(p => p.CatalogId).Distinct().Count() + " 种物品", linked.Count(b => !b.CabinetId.HasValue) + " 盒待摆放" }) {
    var t = Txt(item, 13, Cyan, true); t.Margin = Gap(0, 0, 22, 0); stats.Children.Add(t);
   }
   summary.Children.Add(stats);
   var meta = Txt("项目归组用于整理与定位。库存变动请在物品详情登记。", 11, muted); meta.Margin = Gap(0, 0, 0, 17); summary.Children.Add(meta);
   Dock(details, summary, System.Windows.Controls.Dock.Top);
   var entries = new StackPanel();
   if (linked.Count == 0) entries.Children.Add(CabinetEmpty("这个项目还没有盒子", "进入小盒柜，编辑盒子的所属项目即可关联。", "去小盒柜", delegate { ShowPage("cabinets"); }));
   foreach (var box in linked) {
    var card = new DockPanel();
    var open = GAction("定位盒子", "arrow", delegate { LocateStorageBox(box); }, 2); open.VerticalAlignment = VerticalAlignment.Center;
    Dock(card, open, System.Windows.Controls.Dock.Right);
    var text = new StackPanel { Margin = Gap(0, 0, 12, 0) };
    text.Children.Add(Txt(box.Code + "   " + box.Name, 15, ink, true));
    var location = Txt(StoragePosition(box, cabinets), 11, muted); location.Margin = Gap(0, 6, 0, 7); text.Children.Add(location);
    var contents = stock.Where(p => InStorageBox(p, box)).ToList();
    var inventory = Txt(contents.Count == 0 ? "空盒" : string.Join("   ·   ", contents.Select(p => p.Name + " × " + Quantity(p))), 12, muted);
    text.Children.Add(inventory); card.Children.Add(text);
    var frame = Card(card, new Thickness(15)); frame.Margin = Gap(0, 0, 0, 9); entries.Children.Add(frame);
   }
   details.Children.Add(new ScrollViewer { Content = entries, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }); Grid.SetColumn(details, 1); grid.Children.Add(details);
  }
 }
}

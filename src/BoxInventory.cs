using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Inventory {
public sealed class Cabinet { public long Id; public string Name; public int Rows, Columns; }
public sealed class BoxProject { public long Id; public string Name, Note; }
public sealed class StorageBox {
 public long Id, Revision;
 public string Code, Name, Source, Size, Note;
 public long? CabinetId, ProjectId;
 public int Row, Column, Span;
}
public sealed partial class InventoryStore {
 void PrepareBoxUpgrade(string path) {
  long version=(long)Query("PRAGMA user_version")[0]["user_version"];
  if(version<0||version>CurrentSchemaVersion)throw new InvalidOperationException("数据库版本不受支持："+version);
  if(version==CurrentSchemaVersion)return;
  bool data=Query("SELECT name FROM sqlite_master WHERE type='table' AND name='part'").Count==1 && Query("SELECT id FROM part LIMIT 1").Count!=0;
  if(version>=2&&!data)data=Query("SELECT id FROM cabinet LIMIT 1").Count!=0||Query("SELECT id FROM box_project LIMIT 1").Count!=0||Query("SELECT id FROM storage_box LIMIT 1").Count!=0;
  if(version==3&&!data)data=Query("SELECT id FROM controller_task LIMIT 1").Count!=0||Query("SELECT id FROM oplog LIMIT 1").Count!=0;
  string marker=version<2?".before-box-v2-":version==2?".before-controller-v3-":".before-al26-v4-";
  if(data)CopyNew(this,Path.GetFullPath(path)+marker+DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff")+"-"+Guid.NewGuid().ToString("N")+".db");
 }
 void BoxSchema() {
  long version=(long)Query("PRAGMA user_version")[0]["user_version"];
  if(version<2){
   Execute("CREATE TABLE IF NOT EXISTS cabinet(id INTEGER PRIMARY KEY AUTOINCREMENT,name TEXT NOT NULL CHECK(length(trim(name)) BETWEEN 1 AND 80),rows INTEGER NOT NULL CHECK(rows BETWEEN 1 AND 12),columns INTEGER NOT NULL CHECK(columns BETWEEN 1 AND 12))");
   Execute("CREATE TABLE IF NOT EXISTS box_project(id INTEGER PRIMARY KEY AUTOINCREMENT,name TEXT NOT NULL CHECK(length(trim(name)) BETWEEN 1 AND 80),note TEXT NOT NULL DEFAULT '' CHECK(length(note)<=500))");
   Execute("CREATE TABLE IF NOT EXISTS storage_box(id INTEGER PRIMARY KEY AUTOINCREMENT,revision INTEGER NOT NULL DEFAULT 0 CHECK(revision>=0),code TEXT NOT NULL UNIQUE CHECK(length(code) BETWEEN 1 AND 32 AND code NOT GLOB '*[^A-Z0-9_-]*'),name TEXT NOT NULL DEFAULT '' CHECK(length(name)<=80),source TEXT NOT NULL CHECK(source IN ('打印','采购','其他')),size TEXT NOT NULL DEFAULT '' CHECK(length(size)<=80),note TEXT NOT NULL DEFAULT '' CHECK(length(note)<=500),cabinet_id INTEGER REFERENCES cabinet(id),project_id INTEGER REFERENCES box_project(id),row INTEGER NOT NULL,column INTEGER NOT NULL,span INTEGER NOT NULL CHECK(span IN (1,2)),CHECK((cabinet_id IS NULL AND row=0 AND column=0) OR (cabinet_id IS NOT NULL AND row>=1 AND column>=1)))");
   Execute("CREATE INDEX IF NOT EXISTS idx_storage_box_cabinet ON storage_box(cabinet_id,row,column)");
   Execute("CREATE INDEX IF NOT EXISTS idx_storage_box_project ON storage_box(project_id)");
  }
  ValidateBoxSchema(this);
  if(version<2)Execute("PRAGMA user_version=2");
 }
 static string BoxText(string text,int max,string label,bool required) {
  text=text??"";
  if(text.Length>max||(required&&String.IsNullOrWhiteSpace(text)))throw new ArgumentException(label+"必须"+(required?"非空且":"")+"不超过 "+max+" 个字符。");
  return text;
 }
 static string BoxCode(string code) {
  code=(code??"").Trim();
  if(!Regex.IsMatch(code,@"\A[A-Za-z0-9_-]{1,32}\z"))throw new ArgumentException("盒码须为 1–32 位英文字母、数字、下划线或短横线。");
  return code.ToUpperInvariant();
 }
 static StorageBox DecodeBox(Dictionary<string,object> r) {
  return new StorageBox {Id=N(r,"id").Value,Revision=N(r,"revision").Value,Code=S(r,"code"),Name=S(r,"name"),Source=S(r,"source"),Size=S(r,"size"),Note=S(r,"note"),CabinetId=N(r,"cabinet_id"),ProjectId=N(r,"project_id"),Row=checked((int)N(r,"row").Value),Column=checked((int)N(r,"column").Value),Span=checked((int)N(r,"span").Value)};
 }
 public List<Cabinet> ListCabinets() {return Query("SELECT * FROM cabinet ORDER BY id").Select(r=>new Cabinet{Id=N(r,"id").Value,Name=S(r,"name"),Rows=checked((int)N(r,"rows").Value),Columns=checked((int)N(r,"columns").Value)}).ToList();}
 public long AddCabinet(string name,int rows,int columns) {
  name=BoxText((name??"").Trim(),80,"柜名",true);
  if(rows<1||rows>16||columns<1||columns>12)throw new ArgumentException("柜子的行数须为 1–16，列数须为 1–12。");
  long id=0;Transaction(delegate{Execute("INSERT INTO cabinet(name,rows,columns) VALUES(?,?,?)",name,rows,columns);id=N(Query("SELECT last_insert_rowid() AS id")[0],"id").Value;});return id;
 }
 public List<BoxProject> ListBoxProjects() {return Query("SELECT * FROM box_project ORDER BY id").Select(r=>new BoxProject{Id=N(r,"id").Value,Name=S(r,"name"),Note=S(r,"note")}).ToList();}
 public long AddBoxProject(string name,string note) {
  name=BoxText((name??"").Trim(),80,"项目名",true);note=BoxText(note,500,"项目备注",false);
  long id=0;Transaction(delegate{Execute("INSERT INTO box_project(name,note) VALUES(?,?)",name,note);id=N(Query("SELECT last_insert_rowid() AS id")[0],"id").Value;});return id;
 }
 public List<StorageBox> ListStorageBoxes() {return Query("SELECT * FROM storage_box ORDER BY code,id").Select(DecodeBox).ToList();}
 public StorageBox GetStorageBox(long id) {
  var rows=Query("SELECT * FROM storage_box WHERE id=?",id);
  if(rows.Count!=1)throw new InvalidOperationException("盒子不存在，请刷新后重试。");
  return DecodeBox(rows[0]);
 }
 object[] BoxValues(StorageBox box,long exclude) {
  if(box==null)throw new ArgumentException("请选择盒子。");
  string code=BoxCode(box.Code);
  string name=BoxText(box.Name,80,"盒名",false),size=BoxText(box.Size,80,"尺寸",false),note=BoxText(box.Note,500,"盒子备注",false);
  if(box.Source!="打印"&&box.Source!="采购"&&box.Source!="其他")throw new ArgumentException("盒子来源须为打印、采购或其他。");
  if(box.Span!=1&&box.Span!=2)throw new ArgumentException("盒子宽度须为单格或双格。");
  if(Query("SELECT id FROM storage_box WHERE code=? AND id<>?",code,exclude).Count!=0)throw new InvalidOperationException("盒码已存在，请使用其他盒码。");
  if(box.ProjectId.HasValue&&Query("SELECT id FROM box_project WHERE id=?",box.ProjectId).Count!=1)throw new InvalidOperationException("关联项目不存在，请刷新后重试。");
  if(!box.CabinetId.HasValue) {
   if(box.Row!=0||box.Column!=0)throw new ArgumentException("未放入柜子的盒子行列必须为 0。");
  } else {
   var cabinet=ListCabinets().SingleOrDefault(c=>c.Id==box.CabinetId.Value);
   if(cabinet==null)throw new InvalidOperationException("柜子不存在，请刷新后重试。");
   if(box.Row<1||box.Row>cabinet.Rows||box.Column<1||box.Column>cabinet.Columns-box.Span+1)throw new ArgumentException("盒子位置越界；双格盒须完整放在同一行内。");
   if(Query("SELECT id FROM storage_box WHERE cabinet_id=? AND row=? AND id<>? AND column<? AND column+span>? LIMIT 1",box.CabinetId,box.Row,exclude,box.Column+box.Span,box.Column).Count!=0)throw new InvalidOperationException("所选位置已被其他盒子占用，请刷新后重新选择。");
  }
  return new object[]{code,name,box.Source,size,note,box.CabinetId,box.ProjectId,box.Row,box.Column,box.Span};
 }
 public long AddStorageBox(StorageBox box) {
  long id=0;string code=null;
  Transaction(delegate{var values=BoxValues(box,0);code=(string)values[0];Execute("INSERT INTO storage_box(code,name,source,size,note,cabinet_id,project_id,row,column,span) VALUES(?,?,?,?,?,?,?,?,?,?)",values);id=N(Query("SELECT last_insert_rowid() AS id")[0],"id").Value;});
  box.Id=id;box.Revision=0;box.Code=code;return id;
 }
 public void UpdateStorageBox(StorageBox box) {
  if(box==null)throw new ArgumentException("请选择盒子。");
  Transaction(delegate{
   var old=GetStorageBox(box.Id);
   if(old.Revision!=box.Revision||box.Revision==long.MaxValue)throw new InvalidOperationException("盒子已被修改，请刷新后重试。");
   if(old.Code!=BoxCode(box.Code))throw new InvalidOperationException("盒码创建后不能修改。");
   if((old.CabinetId!=box.CabinetId||old.Row!=box.Row||old.Column!=box.Column||old.Span!=box.Span)&&(BoxHasActiveControllerTask(box.Id)||BoxHasActiveAl26Order(box.Id)))throw new InvalidOperationException("盒子有未结束的柜控任务，不能移动或更改占位。");
   var values=BoxValues(box,box.Id);
   if(Execute("UPDATE storage_box SET code=?,name=?,source=?,size=?,note=?,cabinet_id=?,project_id=?,row=?,column=?,span=?,revision=revision+1 WHERE id=? AND revision=?",values.Concat(new object[]{box.Id,box.Revision}).ToArray())!=1)throw new InvalidOperationException("盒子已被修改，请刷新后重试。");
  });
  box.Code=BoxCode(box.Code);box.Revision++;
 }
 public void DeleteStorageBox(long id,long expectedRevision) {
  Transaction(delegate{
   var box=GetStorageBox(id);
   if(box.Revision!=expectedRevision)throw new InvalidOperationException("盒子已被修改，请刷新后重试。");
   if(BoxHasActiveControllerTask(id)||BoxHasActiveAl26Order(id))throw new InvalidOperationException("盒子有未结束的柜控任务，不能删除。");
   if(ListParts(true).Any(p=>SameSite(p.Box,box.Code)))throw new InvalidOperationException("盒子仍有关联库存（含归档记录），请先处理库存后再删除。");
   if(Execute("DELETE FROM storage_box WHERE id=? AND revision=?",id,expectedRevision)!=1)throw new InvalidOperationException("盒子已被修改，请刷新后重试。");
  });
 }
 static void ValidateBoxSchema(InventoryStore store) {
  foreach(string item in new[]{"cabinet:id name rows columns","box_project:id name note","storage_box:id revision code name source size note cabinet_id project_id row column span"}) {
   var pair=item.Split(':');var actual=store.Query("PRAGMA table_info("+pair[0]+")").Select(r=>S(r,"name")).ToList();
   if(pair[1].Split(' ').Any(n=>!actual.Contains(n)))throw new InvalidDataException("盒柜数据库表不完整："+pair[0]);
  }
  try {
   var cabinets=store.ListCabinets();var projects=store.ListBoxProjects();var boxes=store.ListStorageBoxes();
   foreach(var c in cabinets) {BoxText(c.Name,80,"柜名",true);if(c.Id<=0||c.Rows<1||c.Rows>16||c.Columns<1||c.Columns>12)throw new InvalidDataException("柜子尺寸或编号无效。");}
   foreach(var p in projects) {BoxText(p.Name,80,"项目名",true);BoxText(p.Note,500,"项目备注",false);if(p.Id<=0)throw new InvalidDataException("项目编号无效。");}
   if(cabinets.Select(c=>c.Id).Distinct().Count()!=cabinets.Count||projects.Select(p=>p.Id).Distinct().Count()!=projects.Count||boxes.Select(b=>b.Id).Distinct().Count()!=boxes.Count)throw new InvalidDataException("盒柜数据含重复编号。");
   foreach(var b in boxes) {
    if(b.Id<=0||b.Revision<0||b.Code!=BoxCode(b.Code))throw new InvalidDataException("盒码或版本无效。");
    store.BoxValues(b,b.Id);
   }
   foreach(string query in new[]{"SELECT id FROM cabinet WHERE typeof(name)<>'text'","SELECT id FROM box_project WHERE typeof(name)<>'text' OR typeof(note)<>'text'","SELECT id FROM storage_box WHERE typeof(code)<>'text' OR typeof(name)<>'text' OR typeof(source)<>'text' OR typeof(size)<>'text' OR typeof(note)<>'text'"})
    if(store.Query(query).Count!=0)throw new InvalidDataException("盒柜文本字段类型无效。");
  } catch(ArgumentException e){throw new InvalidDataException("盒柜数据无效："+e.Message,e);} catch(InvalidOperationException e){throw new InvalidDataException("盒柜数据无效："+e.Message,e);} catch(OverflowException e){throw new InvalidDataException("盒柜整数超出范围。",e);}
 }
}
}

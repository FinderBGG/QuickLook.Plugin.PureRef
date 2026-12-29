using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;

namespace QuickLook.Plugin.PureRef
{
    // The adapter is the only consumer of SQLite-specific column positions and types.
    internal sealed class SceneRepository
    {
        readonly SqliteDb initial;
        readonly BoardStore store;
        SqliteDb db {get{return store==null?initial:store.Database;}}
        readonly LoadBudget budget;
        readonly SceneModel model=new SceneModel();
        readonly Dictionary<string,HashSet<string>> schema=new Dictionary<string,HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<long> links=new HashSet<long>();
        static readonly string[] Tables={"items","images","items_images","items_notes","items_groups","items_drawings","metadata"};
        internal SceneRepository(SqliteDb db,LoadBudget budget)
        {
            initial=db;
            this.budget=budget;
        }
        internal SceneRepository(BoardStore reader,LoadBudget budget):this(reader.Database,budget){store=reader;}
        internal SceneModel Read()
        {
            Inspect();
            HashSet<string> fields;
            if(schema.TryGetValue("metadata",out fields) && fields.Contains("scene_rect"))
                db.Visit("SELECT scene_rect FROM metadata"+(fields.Contains("id")?" ORDER BY id":"")+" LIMIT 1",1,delegate(SqliteDb.Row row){
                    if(row.Null(0))return;
                    try { model.SavedCanvas=GeometryReader.CanvasOf(row.Geometry(0,37)); }
                    catch(InvalidDataException) {}
                    catch(FieldLimitException) {}
                    catch(ArgumentException) {}
                });
            Rows("SELECT id,parent,transform,z,opacity FROM items",ReadItem);
            if(schema.ContainsKey("items_groups") && Has("items_groups","id"))
            {
                bool complete=schema["items_groups"].Contains("background_color");
                Rows(complete?"SELECT id,background_color FROM items_groups":"SELECT id,NULL FROM items_groups",delegate(SqliteDb.Row row){
                    Item item;
                    if(model.Items.TryGetValue(row.Id(0),out item))
                    {
                        if(item.Group || item.Blocked){model.Issues.Skip(UiText.InvalidGroup);return;}
                        item.Group=true;
                        item.Background=OptionalColor(row,1);
                        // A NULL colour in a modern group means the default panel.
                        // Minimal old tables without a group mode still inherit parent opacity.
                        item.ModernGroup=store!=null && store.Format=="2.1" && complete && schema["items_groups"].Contains("lock_mode");
                        item.GroupOwnsBackground=item.ModernGroup || (complete && item.Background!=null);
                    }
                    else model.Issues.Skip(UiText.OrphanGroup);
                });
            }
            if(schema.ContainsKey("items_images") && Has("items_images","id","image","image_transform","image_bounds"))
            {
                if(Has("images","id","source_type","width","height","data"))
                    Rows("SELECT id,source_type,width,height,CASE WHEN typeof(data)='blob' THEN length(data) ELSE 0 END FROM images",ReadAsset);
                Rows("SELECT id,image,image_transform,image_bounds FROM items_images",ReadPicture);
            }
            if(schema.ContainsKey("items_notes") && Has("items_notes","id","text"))
            {
                string color=schema["items_notes"].Contains("text_color")?"text_color":"NULL";
                string background=schema["items_notes"].Contains("background_color")?"background_color":"NULL";
                string width=schema["items_notes"].Contains("fixed_size")?"fixed_size":"NULL";
                string style=schema["items_notes"].Contains("style")?"style":"NULL";
                Rows("SELECT id,text,"+color+","+background+","+width+","+style+" FROM items_notes",ReadNote);
            }
            if(schema.ContainsKey("items_drawings") && Has("items_drawings","id"))
            {
                if(schema["items_drawings"].Contains("strokes"))
                    Rows("SELECT id,strokes FROM items_drawings",delegate(SqliteDb.Row row){
                        Item item=Binding(row.Id(0));
                        if(item!=null)item.Ink=InkStroke.Read(row.Geometry(1,8*PreviewLimits.MiB),budget);
                    });
                else Rows("SELECT id FROM items_drawings",delegate{model.Issues.Skip(UiText.MissingDrawing);});
            }
            // Distinguish absent optional tables on an empty branch from an unreadable branch.
            if(!schema.ContainsKey("items_groups") || !schema.ContainsKey("items_notes") ||
               !schema.ContainsKey("items_images") || !schema.ContainsKey("items_drawings"))
                model.Issues.OptionalTablesMissing=true;
            model.Resolve(budget);
            return model;
        }
        internal void Inspect()
        {
            db.Visit("SELECT name,sql FROM sqlite_master WHERE type='table' LIMIT 65",64,delegate(SqliteDb.Row row){
                string name=row.Text(0,256);
                if(!Tables.Contains(name,StringComparer.OrdinalIgnoreCase))return;
                string ddl=row.Text(1,16384).TrimStart();
                if(!ddl.StartsWith("CREATE TABLE",StringComparison.OrdinalIgnoreCase))
                    throw new PreviewFailure(UiText.TableType);
                schema[name]=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            });
            foreach(string table in Tables)
            {
                if(!schema.ContainsKey(table))continue;
                db.Visit("PRAGMA table_info("+table+")",128,delegate(SqliteDb.Row row){
                    schema[table].Add(row.Text(1,256));
                });
            }
            if(!Has("items","id","parent","transform","z","opacity"))
                throw new PreviewFailure(UiText.MissingFields);
        }
        bool Has(string name,params string[] fields)
        {
            HashSet<string> names;
            bool ok=schema.TryGetValue(name,out names) && fields.All(names.Contains);
            if(!ok)model.Issues.Partial=true;
            return ok;
        }
        void Rows(string sql,Action<SqliteDb.Row> read)
        {
            int limit=budget.Limits.Rows;
            db.Visit(sql+" LIMIT "+(limit+1).ToString(System.Globalization.CultureInfo.InvariantCulture),limit,
                delegate(SqliteDb.Row row)
                {
                    try { read(row); }
                    catch (FieldLimitException) {model.Issues.Skip(UiText.FieldLimit);}
                    catch (InvalidDataException) {model.Issues.Skip(UiText.InvalidData);}
                    catch (ArgumentException) {model.Issues.Skip(UiText.Encoding);}
                });
        }
        void ReadItem(SqliteDb.Row row)
        {
            long id=row.Id(0);
            Item previous;
            if(id<0)throw new InvalidDataException();
            if(model.Items.TryGetValue(id,out previous))
            {
                previous.Blocked=true;
                model.Issues.Skip(UiText.Duplicate);
                return;
            }
            var item=new Item { Id=id, Blocked=true };
            model.Items.Add(id,item);
            item.Parent=row.Null(1)?-1:row.Id(1);
            item.Local=GeometryReader.MatrixOf(row.Geometry(2,77));
            item.Z=row.Null(3)?0:row.Number(3);
            item.Opacity=row.Null(4)?1:Math.Max(0,Math.Min(1,row.Number(4)));
            item.Blocked=false;
        }
        void ReadAsset(SqliteDb.Row row)
        {
            long id=row.Id(0);
            if(model.Assets.ContainsKey(id)||links.Contains(id))throw new InvalidDataException();
            if(row.Id(1)!=1){links.Add(id);return;}
            double w,h;
            try {w=row.Number(2);h=row.Number(3);}
            catch(InvalidDataException) {return;} // Diagnose each affected binding exactly once.
            if(w<=0 || h<=0 || w>100000 || h>100000)return;
            model.Assets.Add(id,new Asset{Id=id,Width=w,Height=h,EncodedBytes=row.Id(4)});
        }
        Item Binding(long id)
        {
            Item item;
            if(!model.Items.TryGetValue(id,out item)){model.Issues.Skip(UiText.Orphan);return null;}
            if(item.Blocked)return null;
            if(item.Group || item.HasContent){model.Issues.Skip(UiText.Conflict);return null;}
            return item;
        }
        void ReadPicture(SqliteDb.Row row)
        {
            Item item=Binding(row.Id(0));
            if(item==null)return;
            long id=row.Id(1);
            Asset asset;
            if(!model.Assets.TryGetValue(id,out asset))
            {
                model.Issues.Skip(links.Contains(id)?UiText.Linked:UiText.MissingImage);
                return;
            }
            item.Picture=new ImageBinding {
                Resource=id, Width=asset.Width,Height=asset.Height,
                Local=GeometryReader.MatrixOf(row.Geometry(2,77)),
                Clip=GeometryReader.Clip(row.Geometry(3,200034),budget)
            };
        }
        static string OptionalColor(SqliteDb.Row row,int index)
        {
            if(row.Null(index))return null;
            try { return row.Text(index,64); }
            catch(InvalidDataException){return null;}
            catch(FieldLimitException){return null;}
        }
        void ReadNote(SqliteDb.Row row)
        {
            Item item=Binding(row.Id(0));
            if(item==null)return;
            string text=row.Text(1,checked(budget.Limits.MaxChars*4));
            string color=null;
            if(!row.Null(2))
            {
                try {color=row.Text(2,64);}
                catch(InvalidDataException) {}
                catch(FieldLimitException) {}
            }
            var note=PlainNote.Read(text,color,budget);
            item.Html=text;
            item.NoteBackground=OptionalColor(row,3);
            if(!row.Null(5))try {item.Compact=row.Id(5)==1;}catch(InvalidDataException) {}
            if(!row.Null(4))
            {
                try
                {
                    byte[] size=row.Geometry(4,21);
                    if(size.Length==21 && size[0]==0 && size[1]==0 && size[2]==0 && size[3]==22 && size[4]==0)
                    {
                        double width=GeometryReader.D(size,5);
                        double height=GeometryReader.D(size,13);
                        if(width>8 && width<=100000)item.NoteWidth=width;
                        if(height>0 && height<=100000)item.NoteHeight=height;
                    }
                }
                catch(InvalidDataException) {model.Issues.Partial=true;}
                catch(FieldLimitException) {model.Issues.Partial=true;}
            }
            // An explicitly sized empty note can be a coloured rectangle.
            if(note.Text.Length==0 && !(item.NoteWidth>0 && item.NoteHeight>0 &&
                !string.IsNullOrWhiteSpace(item.NoteBackground) &&
                RichNote.VisibleColor(item.NoteBackground)))
            {model.Issues.Skip(UiText.EmptyNote);return;}
            item.Note=note;
        }
        internal void FinishInputs()
        {
            if(store!=null)store.Dispose();
        }
        internal void ReadInput(long key,InputBuffer buffer)
        {
            if(store!=null)store.BeforeRead(budget);
            bool read=false;
            db.Visit("SELECT CASE WHEN typeof(data)='blob' AND length(data)<=134217728 THEN data ELSE NULL END FROM images WHERE id=?1 AND source_type=1 LIMIT 2",1,
                delegate(SqliteDb.Row row) {
                    if(row.Null(0))throw new FieldLimitException();
                    row.Asset(0,buffer);
                    read=true;
                },key);
            if(!read)throw new InvalidDataException();
            if(store!=null)store.ReadBytes+=buffer.Count;
        }
    }
}

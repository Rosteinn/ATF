using Microsoft.Data.Sqlite;
using System.Text.Json.Nodes;

namespace ATF;

/// <summary>One transactional SQLite catalog per Windows profile. No credentials in this database.</summary>
public sealed partial class LibraryStore : IDisposable
{
    readonly SqliteConnection connection;
    readonly object gate=new();
    public string Location { get; }
    public LibraryStore(string directory)
    {
        Directory.CreateDirectory(directory);
        Location=Path.Combine(directory,"library.sqlite3");
        connection=new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=Location,Pooling=false }.ConnectionString);
        try{connection.Open();Initialize();}
        catch{connection.Dispose();throw;}
    }
    void Initialize()
    {
        using var cmd=connection.CreateCommand();
        cmd.CommandText="PRAGMA user_version";
        int version=Convert.ToInt32(cmd.ExecuteScalar());
        if(version>2)throw new InvalidDataException("媒体库来自更新版本，请使用新版 ATF 打开。");
        cmd.CommandText=@"PRAGMA busy_timeout=5000;
            PRAGMA journal_mode=WAL;
            PRAGMA synchronous=FULL;
            CREATE TABLE IF NOT EXISTS state (k TEXT PRIMARY KEY NOT NULL, body TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS works (id TEXT PRIMARY KEY NOT NULL, body TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS premieres (period INTEGER PRIMARY KEY, updated INTEGER NOT NULL, body TEXT NOT NULL);";
        cmd.ExecuteNonQuery();
        if(version==2)return;
        // Upgrade once, in place. Keep row order and commit the version only with the image references.
        using var tx=connection.BeginTransaction();
        cmd.Transaction=tx;
        connection.CreateFunction<string,string>("atf_art_v2",UpgradeArtwork);
        cmd.CommandText=@"UPDATE works SET body=atf_art_v2(body) WHERE instr(body,'https://art.')>0;
            PRAGMA user_version=2;";
        cmd.ExecuteNonQuery();
        tx.Commit();
    }
    // Preserve optional and unknown fields exactly as data. A literal URL in a comment is user text.
    static string UpgradeArtwork(string json)
    {
        var work=JsonNode.Parse(json)!.AsObject();
        bool changed=false;
        void Map(JsonNode? item,string key)
        {
            if(item is not JsonObject obj||obj[key] is not JsonValue value||!value.TryGetValue<string>(out var url))return;
            string current=ImageCache.RebaseStoredUrl(url);
            if(current==url)return;
            obj[key]=current;
            changed=true;
        }
        Map(work,"poster");Map(work,"backdrop");Map(work,"logo");Map(work,"approvedBackdrop");
        if(work["pictures"] is JsonArray pictures)foreach(var p in pictures)Map(p,"url");
        if(work["artHistory"] is JsonArray history)foreach(var p in history)Map(p,"url");
        if(work["episodes"] is JsonArray episodes)foreach(var ep in episodes)Map(ep,"image");
        return changed?work.ToJsonString(Json.Options):json;
    }
    // The initial window paint only needs preferences, even for a very large library.
    public Settings ReadSettings()
    {
        lock(gate){
            using var cmd=connection.CreateCommand();
            cmd.CommandText="SELECT json_extract(body,'$.settings') FROM state WHERE k='settings'";
            return cmd.ExecuteScalar() is string s?Json.Read<Settings>(s):new Settings();
        }
    }
    // Starting a folder monitor does not require deserializing the works or their artwork.
    public List<MediaRoot> WatchedRoots()
    {
        lock(gate){
            using var cmd=connection.CreateCommand();
            cmd.CommandText=@"SELECT json_extract(body,'$.roots') FROM state
                WHERE k='settings' AND json_extract(body,'$.settings.watchFolders')=1";
            return cmd.ExecuteScalar() is string s?Json.Read<List<MediaRoot>>(s).Where(r=>!r.SingleFile).ToList():new();
        }
    }
    internal Library ScanPlan()
    {
        lock(gate){
            using var cmd=connection.CreateCommand();
            cmd.CommandText="SELECT json_extract(body,'$.settings'),json_extract(body,'$.roots') FROM state WHERE k='settings'";
            using var reader=cmd.ExecuteReader();
            if(!reader.Read())return new();
            return new(){
                Settings=reader.IsDBNull(0)?new():Json.Read<Settings>(reader.GetString(0)),
                Roots=reader.IsDBNull(1)?new():Json.Read<List<MediaRoot>>(reader.GetString(1))
            };
        }
    }
    // Playback and single-item commands never need to deserialize unrelated works.
    public Work? FindWork(string id)
    {
        lock(gate){
            using var cmd=connection.CreateCommand();
            cmd.CommandText="SELECT body FROM works WHERE id=$id";
            cmd.Parameters.AddWithValue("$id",id);
            return cmd.ExecuteScalar() is string body?Json.Read<Work>(body):null;
        }
    }
    public Library Read()
    {
        lock(gate){
            using var tx=connection.BeginTransaction(deferred:true);
            var result=Load(tx);
            tx.Commit();
            return result;
        }
    }
    Library LoadState(SqliteTransaction? tx)
    {
        using var query=connection.CreateCommand();
        query.Transaction=tx;
        query.CommandText="SELECT body FROM state WHERE k='settings'";
        return query.ExecuteScalar() is string s?Json.Read<Library>(s):new Library();
    }
    void SaveState(SqliteTransaction tx,Library db)
    {
        using var cmd=connection.CreateCommand();
        cmd.Transaction=tx;
        cmd.CommandText="INSERT OR REPLACE INTO state(k,body) VALUES ('settings', $body)";
        // Work rows have separate lifetime and change detection. Persist every other field.
        var works=db.Works;
        db.Works=new();
        try{cmd.Parameters.AddWithValue("$body",Json.Write(db));}finally{db.Works=works;}
        cmd.ExecuteNonQuery();
    }
    // Following public series links must not load or serialize every local episode and file.
    internal Dictionary<string,RelationList> ReadRelations()
    {
        lock(gate)return LoadState(null).Relations;
    }
    internal void UpdateRelations(Action<Dictionary<string,RelationList>> edit)
    {
        lock(gate){
            using var tx=connection.BeginTransaction();
            var db=LoadState(tx);
            edit(db.Relations);
            SaveState(tx,db);
            tx.Commit();
        }
    }
    Library Load(SqliteTransaction tx)
    {
        var db=LoadState(tx);
        using var query=connection.CreateCommand();
        query.Transaction=tx;
        query.CommandText="SELECT body FROM works ORDER BY rowid";
        using var reader=query.ExecuteReader();
        while(reader.Read())db.Works.Add(Json.Read<Work>(reader.GetString(0)));
        return db;
    }
    public T Change<T>(Func<Library,T> change)
    {
        lock(gate){
            using var tx=connection.BeginTransaction();
            var db=Load(tx);
            var previous=db.Works.ToDictionary(w=>w.Id,w=>Json.Write(w));
            var result=change(db);
            if(db.Works.Select(w=>w.Id).Distinct().Count()!=db.Works.Count)throw new InvalidDataException("发现重复的作品标识。");
            if(db.Settings.ManualOrder.Count>0){
                var present=db.Works.Select(w=>w.Id).ToHashSet(StringComparer.Ordinal);
                db.Settings.ManualOrder.RemoveAll(id=>!present.Contains(id));
            }
            if(db.Works.SelectMany(w=>w.Files).GroupBy(v=>v.Path,StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()>1))
                throw new InvalidDataException("同一文件不能重复入库。");
            SaveState(tx,db);
            using var cmd=connection.CreateCommand();
            cmd.Transaction=tx;
            var body=cmd.Parameters.Add("$body",SqliteType.Text);
            // Load orders by rowid. Replacing a row silently moved edited items to the end.
            cmd.CommandText="INSERT INTO works(id,body) VALUES ($id,$body) ON CONFLICT(id) DO UPDATE SET body=excluded.body";
            var id=cmd.Parameters.Add("$id",SqliteType.Text);
            foreach(var w in db.Works){
                string data=Json.Write(w);
                if(previous.Remove(w.Id,out var old)&&old==data)continue;
                id.Value=w.Id;body.Value=data;cmd.ExecuteNonQuery();
            }
            cmd.Parameters.Remove(body);
            cmd.CommandText="DELETE FROM works WHERE id=$id";
            foreach(var deleted in previous.Keys){id.Value=deleted;cmd.ExecuteNonQuery();}
            tx.Commit();
            return result;
        }
    }
    public void Update(Action<Library> edit) => Change(db=>{edit(db);return 0;});
    internal void Replace(Library incoming,Action<Library> before)
    {
        // Serialize the local safety copy and replacement with any in-flight writers.
        lock(gate){
            before(Read());
            Update(db=>{
                db.Works=incoming.Works;db.Settings=incoming.Settings;db.Excluded=incoming.Excluded;
                db.Roots=incoming.Roots;db.Calendar=incoming.Calendar;db.Viewing=incoming.Viewing;
                db.SyncLog=incoming.SyncLog;db.Relations=incoming.Relations;
            });
        }
    }
    public string Check()
    {
        lock(gate){using var cmd=connection.CreateCommand();cmd.CommandText="PRAGMA integrity_check";return cmd.ExecuteScalar()?.ToString()??"";}
    }
    public void Dispose(){lock(gate)connection.Dispose();}
}

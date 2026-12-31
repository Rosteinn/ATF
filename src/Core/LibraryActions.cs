using System.Text.Json;

namespace ATF;

public static class LibraryActions
{
    static readonly string[] EditKeys={"title","original","summary","tags","credits","year","total","poster","backdrop","logo","all"};
    // A single local sequence is projected onto filters and priority groups. Moving a work
    // never changes its collection, the order of other works, or any remote sync flags.
    public static void MoveInOrder(Library db,string id,string target,bool after)
    {
        var p=db.Settings;
        if(p.LibraryOrder!="manual")throw new ArgumentException("请先在排序菜单中选择手动拖动。");
        var from=db.Get(id);var to=db.Get(target);
        if(id==target)return;
        static int Group(int status)=>status is 1 or 3?status:0;
        if(p.StatusPriority!="custom"&&Group(from.Status)!=Group(to.Status))
            throw new ArgumentException("优先模式只能在组内移动。选择「自定义排序」后可以跨组拖动。");
        var current=db.Works.Select(w=>w.Id).ToHashSet(StringComparer.Ordinal);
        var order=p.ManualOrder.Where(current.Remove).ToList();
        order.AddRange(db.Works.Where(w=>current.Contains(w.Id)).OrderByDescending(w=>w.Added).Select(w=>w.Id));
        order.Remove(id);
        order.Insert(order.IndexOf(target)+(after?1:0),id);
        p.ManualOrder=order;
    }
    public static Work Create(Library db,string kind,string title,int season)
    {
        title=Media.Required(title);kind=Media.CheckKind(kind);
        season=Math.Clamp(season,0,99);
        var key=Scanner.WorkKey(kind,title,season,null);
        var existing=db.Works.FirstOrDefault(w=>w.Kind==kind&&w.Season==season&&
            (w.Key==key||MediaNames.Key(title)==MediaNames.Key(w.Title)));
        if(existing!=null)return existing;
        var w=new Work {Key=key,Kind=kind,Title=title,Query=title,Manual=true,Season=season};
        db.Works.Add(w);return w;
    }
    public static void Edit(Work w, JsonElement edit)
    {
        foreach(var field in edit.At("unlock").Items()){
            var key=field.GetString()??"";
            if(EditKeys.Contains(key))w.Locked.Remove(key);
        }
        void Set(string key,string value,Action<string> apply,int max=250){
            if(edit.At(key).ValueKind!=JsonValueKind.String)return;
            string next=Media.Text(edit.At(key).GetString(),max);
            if(next==value)return;
            if(key=="title")Media.Required(next);
            apply(next);w.Locked.Add(key);
        }
        Set("title",w.Title,s=>w.Title=s);
        Set("original",w.Original,s=>w.Original=s);
        Set("summary",w.Summary,s=>w.Summary=s,20000);
        Set("tags",w.Tags,s=>w.Tags=s,800);
        Set("credits",w.Credits,s=>w.Credits=s,2000);
        if(edit.At("year").ValueKind!=JsonValueKind.Undefined){
            int? year=edit.I("year")==0?null:edit.I("year");
            if(year is <1800 or >2300)throw new ArgumentException("年份超出范围。");
            if(year!=w.Year){w.Year=year;w.Locked.Add("year");}
        }
        var total=Math.Clamp(edit.I("total",w.Total),0,9999);
        if(total!=w.Total||w.ProvisionalTotal&&total>0&&edit.B("confirmTotal")){
            w.Total=total;w.Locked.Add("total");w.ProvisionalTotal=false;w.PendingFinish="";
        }
        int season=Math.Clamp(edit.I("season",w.Season),0,99);
        var kind=Media.CheckKind(edit.S("kind",w.Kind));
        if(season!=w.Season||kind!=w.Kind){
            w.MatchNote=kind!=w.Kind?"分类已变更，请重新匹配":"季号已变更，请重新匹配";
            w.Kind=kind;w.Season=kind==Media.Movie?1:season;
            w.Key=Scanner.WorkKey(w.Kind,w.Query==""?w.Title:w.Query,w.Season,w.Year);
            w.MatchKeys.Clear();w.Confirmed=false;w.Manual=true;
            w.Source="";w.SourceId=0;w.BangumiId=null;w.AlternateTvId=null;w.UsesTvFallback=false;
            w.Episodes.Clear();w.Pictures.Clear();w.Rating=null;
            w.Fetched=w.LastAttempt=w.LastDetailCheck=null;
            w.PendingFinish="";w.Premiere=null;w.ProvisionalTotal=false;w.SearchNames.Clear();
            w.ArtLinks.Clear();w.IgnoredArtSources.Clear();w.Platform="";
            w.PendingBangumi=null;w.BangumiMatched=false;
            w.Account="";w.LastSync=null;w.CloudProgress=0;
            foreach(var file in w.Files)file.ProgressDirty=false;
        }
        w.Focus=Math.Clamp(edit.I("focus",w.Focus),0,100);
        if(edit.B("lockAll",w.Locked.Contains("all")))w.Locked.Add("all");else w.Locked.Remove("all");
    }
    // The editor's local save must never queue a status change or change cloud visibility.
    public static void Rate(Work w,int status,int score,string comment)
    {
        status=Media.ValidateLocalStatus(status);
        score=Media.ValidateScore(score);
        comment=Media.Text(comment,380);
        if(w.PendingBangumi==null&&(w.Status,w.Score,w.Comment)==(status,score,comment))return;
        w.ReviewOnly=w.Status==status&&w.PendingBangumi==null&&(!w.Dirty||w.ReviewOnly);
        Viewing.StatusChanging(w,status);
        w.PendingBangumi=null;
        w.Status=status;w.Score=score;w.Comment=comment;w.Dirty=true;
    }
    public static void Watched(Work w,Video video,bool value)
    {
        foreach(var v in w.Files.Where(v=>v.Id==video.Id || (video.Number!=null&&v.Number==video.Number))){
            v.Watched=value;v.ProgressDirty=true;
            if(!value)v.Coverage.Clear();
        }
        if(w.Status==0)return; // Episode progress can be tracked independently of collection status.
        if(value&&w.Status==1){w.Status=3;w.Dirty=true;}
        if(value&&Viewing.AllWatched(w)){
            w.Status=2;w.Dirty=true;
        }else if(!value&&w.Status==2){w.Status=3;w.Dirty=true;}
    }
    public static void CorrectEpisode(Work w,string fileId,decimal? number,string caption,bool automatic)
    {
        var video=w.FileById(fileId);
        var previous=video.Number;
        if(number is <0 or >99999)throw new ArgumentException("集号超出范围。");
        video.Overridden=!automatic;
        if(automatic){
            var raw=MediaNames.Parse(video.Path,w.Kind);
            var parsed=w.Kind==Media.Anime?AbsoluteEpisodes.Relative(raw):raw;
            AbsoluteEpisodes.SetNumber(video,parsed.SubjectId==w.BangumiId?parsed:raw);
        }else{video.Number=number;video.AbsoluteNumber=null;}
        video.Caption=automatic?MediaNames.ExtraCaption(video.Path):Media.Text(caption);
        if(previous!=video.Number){
            video.ProgressDirty=false;
            if(w.PendingFinish==fileId)w.PendingFinish="";
        }
        w.Files=w.Files.OrderBy(f=>f.Number??decimal.MaxValue).ThenBy(f=>f.Path,StringComparer.OrdinalIgnoreCase).ToList();
    }
    public static void ChooseSub(Video video,int index)
    {
        video.SelectedSub=index switch{
            -2=>"off",-1=>"",>=0 when index<video.Subs.Count=>video.Subs[index].Path,
            _=>throw new ArgumentException("无效的字幕选项。")
        };
    }
    public static void AddSubtitle(Video video,string path)
    {
        if(!File.Exists(path)||!MediaNames.Subtitles.Contains(Path.GetExtension(path)))throw new ArgumentException("请选择有效的字幕文件。");
        video.Subs.RemoveAll(s=>string.Equals(s.Path,path,StringComparison.OrdinalIgnoreCase));
        video.Subs.Insert(0,new(path,MediaNames.Language(Path.GetFileNameWithoutExtension(path)),"手动"));video.SelectedSub=path;
    }
    public static void SetImage(Work w,string role,string url,bool locked)
    {
        if(url!=""&&!url.StartsWith(ImageCache.LocalUrl,StringComparison.Ordinal)&&!ImageCache.Trusted(url))throw new ArgumentException("图片来源不可用。");
        switch(role){
            case "poster":w.Poster=url;break;
            case "backdrop":
                if(locked||w.Backdrop!=url)w.ApprovedBackdrop=locked?url:"";
                w.Backdrop=url;break;
            case "logo":w.Logo=url;break;
            default:throw new ArgumentException("图片用途无效。");
        }
        if(locked)w.Locked.Add(role);else w.Locked.Remove(role);
    }
    static void FilesRemoved(Library db,Work w)
    {
        if(!w.Files.Any(f=>f.Id==w.PendingFinish))w.PendingFinish="";
        if(!w.Files.Any(f=>f.Id==w.LastVideo))w.LastVideo="";
        // A scan-only placeholder may disappear. Keep independent account and user records.
        if(w.Files.Count==0&&!w.Manual&&!w.Confirmed&&!w.Dirty&&w.Locked.Count==0&&w.LastPlay==null&&
           w.Account==""&&w.LastSync==null&&w.Status==1&&w.Score==0&&w.Comment==""&&w.PendingBangumi is not {CreateOnly:false})
            db.Works.Remove(w);
    }
    public static void DropRoot(Library db,string id)
    {
        var root=db.Roots.First(r=>r.Id==id);
        db.Roots.Remove(root);
        foreach(var w in db.Works.ToArray()){
            if(w.Files.RemoveAll(f=>f.Root==id)>0)FilesRemoved(db,w);
        }
        db.Excluded.RemoveAll(p=>root.SingleFile?string.Equals(p,root.Path,StringComparison.OrdinalIgnoreCase):Inside(p,root.Path));
    }
    static bool Inside(string file,string dir){
        var relative=Path.GetRelativePath(dir,file);
        return !Path.IsPathFullyQualified(relative)&&relative!=".."&&!relative.StartsWith(".."+Path.DirectorySeparatorChar);
    }
    public static void Remove(Library db,Work w)
    {
        db.Viewing.RemoveAll(row=>row.WorkId==w.Id);
        db.SyncLog.RemoveAll(row=>row.WorkId==w.Id);
        db.Excluded.AddRange(w.Files.Select(x=>x.Path));db.Works.Remove(w);
    }
    public static void Move(Library db,Work source,Work target,string videoId)
    {
        if(source.Id==target.Id)throw new ArgumentException("请选择其他作品。");
        var files=videoId==""?source.Files.ToList():new List<Video>{source.FileById(videoId)};
        if(files.Count==0)throw new ArgumentException("没有可以移动的视频。");
        foreach(var v in files){
            v.ProgressDirty=false;target.Files.Add(v);source.Files.Remove(v);
        }
        target.Files=target.Files.OrderBy(v=>v.Number??decimal.MaxValue).ToList();
        FilesRemoved(db,source);
    }
    public static string SearchUrl(string site,string q)
    {
        var text=Uri.EscapeDataString(Media.Required(q));
        return site switch {
            "nyaa"=>"https://nyaa.si/?f=0&c=0_0&q="+text,
            "dmhy"=>"https://share.dmhy.org/topics/list?keyword="+text,
            "bgm"=>"https://bgm.tv/subject_search/"+text+"?cat=2",
            "tmdb"=>"https://www.themoviedb.org/search?query="+text,
            _=>throw new ArgumentException("不支持的搜索站点。")
        };
    }
}

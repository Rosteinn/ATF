namespace ATF;

public record MediaRange(long Start,long End);
public sealed class ViewingDay
{
    public DateOnly Day { get; set; }
    public string WorkId { get; set; } = "";
    public string Title { get; set; } = "";
    public string Kind { get; set; } = "";
    public long PlayedMs { get; set; }
    public int Completed { get; set; }
}

public readonly record struct PlayerSample(long ClockMs,long PositionMs,long DurationMs,bool Playing);
public record ViewingBatch(long PositionMs,long DurationMs,long ElapsedMs,List<MediaRange> Ranges,bool Ended);
public record ViewingResult(string Id,string File,long PositionMs,long DurationMs,long TrialMs,bool Promoted,bool Watched,bool Prompt);

// The media clock only proves that playback advanced. Never add its delta to the trial clock.
public sealed class ViewingClock
{
    PlayerSample? last;
    List<MediaRange> ranges=new();
    long elapsed,tailAt=-1;
    public long PendingMs=>elapsed;
    public bool Changed { get; private set; }
    public bool HasSample=>last.HasValue;
    public void Break(){last=null;tailAt=-1;}
    public void Observe(PlayerSample now)
    {
        if(now.DurationMs<=0||now.PositionMs<0||now.PositionMs>now.DurationMs){Break();return;}
        var before=last;
        last=now;
        Changed|=before==null||now.PositionMs!=before.Value.PositionMs||now.Playing!=before.Value.Playing;
        if(before==null||before.Value.DurationMs!=now.DurationMs){tailAt=-1;return;}
        var prev=before.Value;
        var dt=now.ClockMs-prev.ClockMs;
        var advance=now.PositionMs-prev.PositionMs;
        // Reject suspension, stalls, backwards motion and seeks. 0.25–4x with player jitter.
        bool forward=advance>0&&dt is >0 and <=2000&&advance<=dt*4+160;
        long tail=Math.Clamp(now.DurationMs/20,100,1300);
        if(now.DurationMs-now.PositionMs>tail||advance<0||advance>0&&!forward)tailAt=-1;
        if(!prev.Playing||!now.Playing||!forward)return;
        elapsed+=dt;
        if(ranges.Count>0&&ranges[^1].End==prev.PositionMs)ranges[^1]=new(ranges[^1].Start,now.PositionMs);
        else ranges.Add(new(prev.PositionMs,now.PositionMs));
        if(now.DurationMs-now.PositionMs<=tail)tailAt=now.ClockMs;
    }
    public bool ReachedEnd(long clockMs)=>tailAt>=0&&clockMs>=tailAt&&clockMs-tailAt<=2500;
    public ViewingBatch Take(bool ended=false)
    {
        var s=last??throw new InvalidOperationException("还没有有效的播放位置。");
        var result=new ViewingBatch(s.PositionMs,s.DurationMs,elapsed,ranges,ended&&tailAt>=0);
        elapsed=0;ranges=new();Changed=false;
        return result;
    }
}

public static class Viewing
{
    public const long TrialLimit=600_000;
    public static bool CanResume(Video file)=>file.PositionMs>=1000&&file.DurationMs-file.PositionMs>1500;
    // A split season can be listed as episodes 13–24 while its actual length
    // is 12. Require a complete provider run, never just the local file count.
    static (decimal First,decimal Last)? ContinuedRange(Work w)
    {
        var numbers=w.Episodes.Select(e=>e.Number).Where(n=>n>0&&decimal.Truncate(n)==n).ToHashSet();
        if(numbers.Count==0||numbers.Count!=w.Total)return null;
        var first=numbers.Min();var last=numbers.Max();
        return first>1&&last-first+1==w.Total?(first,last):null;
    }
    static bool UsesContinuedNumbers(Work w,(decimal First,decimal Last) range)=>
        w.Files.Any(v=>v.Number is decimal n&&n>w.Total&&n>=range.First&&n<=range.Last&&decimal.Truncate(n)==n);
    internal static bool AllWatched(Work w)
    {
        if(w.Kind==Media.Movie)return true;
        if(w.ProvisionalTotal||w.Total<1)return false;
        if(w.Total==1&&w.Files.Count==1&&w.Files[0].Number==null)return w.Files[0].Watched;
        var seen=w.Files.Where(v=>v.Watched&&v.Number is decimal n&&n>0&&decimal.Truncate(n)==n)
            .Select(v=>v.Number!.Value).ToHashSet();
        if(seen.Count<w.Total)return false;
        if(ContinuedRange(w) is {} range&&UsesContinuedNumbers(w,range))
            return seen.Count(n=>n>=range.First&&n<=range.Last)==w.Total;
        return seen.Count(n=>n<=w.Total)==w.Total;
    }
    public static bool IsFinal(Work w,Video file)
    {
        if(w.Kind==Media.Movie)return true;
        if(w.ProvisionalTotal||w.Total<1)return false;
        if(file.Number==null)return w.Total==1&&w.Files.Count==1;
        if(ContinuedRange(w) is {} range){
            if(file.Number==range.Last)return true;
            if(UsesContinuedNumbers(w,range)||
                file.Number>=range.First&&!w.Files.Any(v=>v.Number>0&&v.Number<range.First))return false;
        }
        return file.Number==w.Total;
    }

    public static void StatusChanging(Work w,int next)
    {
        if(next==w.Status)return;
        if(next==1)w.TrialMs=0;
        if(next!=3||w.Status!=1)w.PendingFinish="";
    }

    static long AddCoverage(Video file,IEnumerable<MediaRange> add)
    {
        var merged=new List<MediaRange>();
        foreach(var part in file.Coverage.Concat(add).OrderBy(span=>span.Start)){
            if(part.End<=part.Start||part.Start<0||part.End>file.DurationMs)continue;
            if(merged.Count==0||part.Start>merged[^1].End)merged.Add(part);
            else if(part.End>merged[^1].End)merged[^1]=new(merged[^1].Start,part.End);
        }
        // Limit pathological fragmentation without crediting gaps as watched.
        if(merged.Count>512)merged=merged.OrderByDescending(x=>x.End-x.Start).Take(512).OrderBy(x=>x.Start).ToList();
        file.Coverage=merged;
        return merged.Sum(span=>span.End-span.Start);
    }
    static ViewingDay Day(Library db,Work w,DateOnly date)
    {
        var day=db.Viewing.LastOrDefault(x=>x.WorkId==w.Id&&x.Day==date);
        if(day==null){day=new(){Day=date,WorkId=w.Id};db.Viewing.Add(day);}
        day.Title=w.Title;day.Kind=w.Kind;
        return day;
    }
    public static ViewingResult Record(Library db,Work w,Video file,ViewingBatch batch,DateTimeOffset localTime)
    {
        if(batch.DurationMs<=0||batch.PositionMs<0||batch.PositionMs>batch.DurationMs||batch.ElapsedMs<0)
            throw new ArgumentException("播放位置不正确。");
        if(file.DurationMs!=batch.DurationMs)file.Coverage.Clear();
        file.DurationMs=batch.DurationMs;file.PositionMs=batch.PositionMs;
        bool promoted=false,watched=false,prompt=false;
        var date=DateOnly.FromDateTime(localTime.DateTime);
        if(batch.ElapsedMs>0){
            w.LastPlay=localTime.ToUniversalTime();w.LastVideo=file.Id;
            var today=Math.Min(batch.ElapsedMs,(long)localTime.TimeOfDay.TotalMilliseconds);
            if(today>0)Day(db,w,date).PlayedMs+=today;
            if(batch.ElapsedMs>today)Day(db,w,date.AddDays(-1)).PlayedMs+=batch.ElapsedMs-today;
            if(w.Status==1){
                w.TrialMs+=batch.ElapsedMs;
                if(w.TrialMs>TrialLimit){
                    Catalog.SetStatus(db,w,3);promoted=true;
                }
            }
        }
        var covered=AddCoverage(file,batch.Ranges);
        bool enough=covered>=.90m*file.DurationMs;
        if(enough&&batch.ElapsedMs>0&&db.Settings.AutoWatched&&!file.Watched){
            // Manual "mark watched" has different status semantics. Auto-detection only marks the episode.
            foreach(var v in w.Files.Where(v=>v==file||file.Number!=null&&v.Number==file.Number)){
                v.Watched=true;v.ProgressDirty=true;
            }
            Day(db,w,date).Completed++;
            watched=true;
        }
        if(enough&&batch.Ended){
            file.PositionMs=0;
            if(w.Status is 1 or 3&&IsFinal(w,file)&&db.Settings.AskOnFinish&&w.PendingFinish==""){
                w.PendingFinish=file.Id;prompt=true;
            }
        }
        return new(w.Id,file.Id,file.PositionMs,file.DurationMs,w.TrialMs,promoted,watched,prompt);
    }
    public static void Answer(Library db,Work w,string file,bool done)
    {
        if(file==""||w.PendingFinish!=file||w.Status is not (1 or 3))
            throw new InvalidOperationException("作品状态已更新，请刷新片库。");
        w.PendingFinish="";
        if(done){
            if(!IsFinal(w,w.FileById(file)))throw new InvalidOperationException("末集信息已变化，请重新确认。");
            Catalog.SetStatus(db,w,2);
        }
    }
}

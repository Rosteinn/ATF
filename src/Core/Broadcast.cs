namespace ATF;

public sealed record Airing(long Id,int Weekday,DateOnly? Premiere);
public sealed class BroadcastWeek
{
    public DateTimeOffset? Updated { get; set; }
    public List<Airing> Items { get; set; } = new();
}

public sealed partial class Providers
{
    public async Task<BroadcastWeek> Broadcasts(CancellationToken ct)
    {
        // Public weekly list, independent of account and collection. Keep no unrelated names/images.
        var json=await Request("https://api.bgm.tv/calendar",ct);
        var slots=new List<Airing>();
        foreach(var day in json.Items()){
            int n=day.At("weekday").I("id");
            foreach(var subject in day.At("items").Items()){
                int weekday=subject.I("air_weekday",n);
                if(weekday is <1 or >7)weekday=n;
                if(subject.L("id")>0&&weekday is >=1 and <=7)
                    slots.Add(new(subject.L("id"),weekday,subject.Date("air_date")));
            }
        }
        if(slots.Count==0)throw new ProviderException("Bangumi 日历暂时没有排期，已保留上次记录。");
        return new(){Updated=DateTimeOffset.UtcNow,Items=slots.DistinctBy(x=>x.Id).ToList()};
    }
}

public sealed partial class Catalog
{
    readonly SemaphoreSlim calendarGate=new(1,1);
    public async Task<BroadcastWeek> Calendar(bool force,CancellationToken ct)
    {
        await calendarGate.WaitAsync(ct);
        try{
            var db=Store.Read();
            if(!force&&(!db.Settings.FetchMetadata||
                db.Calendar.Updated is {} t&&DateTimeOffset.UtcNow-t<TimeSpan.FromHours(6)))return db.Calendar;
            var week=await Online.Broadcasts(ct);
            Store.Update(library=>library.Calendar=week);
            return week;
        }finally{calendarGate.Release();}
    }
}

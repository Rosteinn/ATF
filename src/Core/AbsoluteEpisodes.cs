namespace ATF;

// A release group may number TV episodes across several Bangumi subjects.
// Keep the original number for the file and use the subject-relative number
// for display and progress. Films, specials and explicitly named seasons do
// not participate. Never infer an offset from a typical cour length.
internal static class AbsoluteEpisodes
{
    // Verified public Bangumi TV subject IDs, in broadcast order, with eps.
    // The TV edit of Mugen Train counts here. The feature film does not.
    static readonly (long Id,int Episodes)[][] Series={
        new (long,int)[]{(245665,26),(350764,7),(328195,11),(369768,11),(441939,8)}
    };
    static readonly Lazy<Dictionary<string,(long Id,int Episodes)[]>> ByTitle=new(()=>{
        var lookup=new Dictionary<string,(long,int)[]>();
        foreach(var parts in Series){
            var first=AnimeIndex.Get(parts[0].Id);
            if(first==null)continue;
            foreach(var key in first.Keys)lookup[key]=parts;
        }
        return lookup;
    });
    internal static ParsedName Relative(ParsedName raw)
    {
        if(raw.Season!=1||raw.ExplicitSeason||raw.Extra||raw.Number is not decimal n||n<2||n!=decimal.Truncate(n))return raw;
        if(!ByTitle.Value.TryGetValue(AnimeIndex.AliasKey(raw.Title),out var parts))return raw;
        int offset=0;
        foreach(var part in parts){
            if(n<=offset+part.Episodes){
                if(offset==0||AnimeIndex.Get(part.Id) is not {} row||raw.Year!=null&&raw.Year!=row.Year)return raw;
                return raw with{Title=row.Titles[0],Number=n-offset,Year=row.Year,AbsoluteNumber=n,SubjectId=row.Id};
            }
            offset+=part.Episodes;
        }
        return raw;
    }
    internal static void SetNumber(Video video,ParsedName parsed)
    {
        if(video.Overridden)return;
        video.Number=parsed.Number;
        video.AbsoluteNumber=parsed.AbsoluteNumber;
    }
    internal static bool Repair(Work work)
    {
        if(work.Kind!=Media.Anime||work.SourceId!=0||work.BangumiId!=null||work.Manual||work.Confirmed||
           work.Season!=1||work.Locked.Count!=0||work.Files.Count==0||work.Files.Any(v=>v.Overridden)||
           !ByTitle.Value.ContainsKey(AnimeIndex.AliasKey(work.Query)))return false;
        // Existing mixed libraries may have independent playback history.
        // Rebind only an unambiguous single part, without moving any files.
        var parsed=work.Files.Select(v=>Relative(MediaNames.Parse(v.Path,Media.Anime))).ToList();
        var part=parsed[0];
        if(part.SubjectId==null||parsed.Any(p=>p.SubjectId!=part.SubjectId)||
           work.Year!=null&&work.Year!=part.Year||work.PendingBangumi is {Subject:>0} q&&q.Subject!=part.SubjectId)return false;
        for(int i=0;i<parsed.Count;i++)SetNumber(work.Files[i],parsed[i]);
        work.Title=work.Query=part.Title;work.Year=part.Year;
        work.MatchKeys.Remove(work.Key);
        work.Key=Scanner.WorkKey(Media.Anime,part.Title,part.Season,part.Year);
        work.LastAttempt=null;
        return true;
    }
}

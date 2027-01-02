using System.Text.Json;

namespace ATF;

public sealed record BangumiSearchPage(List<Premiere> Items,int? NextOffset);

public sealed partial class Providers
{
    // The public animation index needs neither an account nor library metadata.
    Task<JsonElement> SearchAnimeSubjects(string keyword,int limit,int? offset,CancellationToken ct)
    {
        var url=Bangumi+FormattableString.Invariant($"search/subjects?limit={limit}");
        if(offset!=null)url+=FormattableString.Invariant($"&offset={offset}");
        return Request(url,ct,animeKeyword:keyword);
    }

    static void ValidateSearchTerm(string keyword)
    {
        if(keyword.Length>180||keyword.Any(char.IsControl)||keyword.Contains("://")||
           keyword.Contains('\\')||Path.IsPathRooted(keyword))
            throw new ArgumentException("请用片名搜索 Bangumi，勿输入文件路径或网址。");
    }
    internal async Task<BangumiSearchPage> FindAnime(string query,int offset,CancellationToken ct)
    {
        const int limit=25;
        var keyword=Media.Required(query);
        ValidateSearchTerm(keyword);
        if(offset<0||offset>int.MaxValue-limit)throw new ArgumentException("搜索位置无效。");
        var json=await SearchAnimeSubjects(keyword,limit,offset,ct);
        var rows=json.At("data");
        var total=json.I("total",-1);
        if(rows.ValueKind!=JsonValueKind.Array||json.I("offset",offset)!=offset||total<0||
           rows.GetArrayLength()>limit||rows.GetArrayLength()==0&&offset<total)
            throw new ProviderException("Bangumi 返回的搜索结果不完整，请重试。");
        var items=new List<Premiere>();
        var seen=new HashSet<long>();
        foreach(var row in rows.Items()){
            ct.ThrowIfCancellationRequested();
            if(ParsePremiere(row) is {} item&&seen.Add(item.Subject.Id))items.Add(item);
        }
        // Pagination uses the server's raw row count, never the filtered card count.
        int next=offset+rows.GetArrayLength();
        return new(items,next<total?next:null);
    }
}

public sealed partial class Catalog
{
    // Keep only recent public results in memory. Never trust metadata sent back by the view
    // and never put search terms or results in the calendar, watch list or backups.
    readonly Queue<List<Premiere>> searchPages=new();
    async Task<BangumiSearchPage> SearchBangumi(string query,int offset,CancellationToken ct)
    {
        var result=await Online.FindAnime(query,offset,ct);
        ct.ThrowIfCancellationRequested();
        if(result.Items.Count!=0)lock(searchPages){
            if(searchPages.Count>=70)searchPages.Dequeue();
            searchPages.Enqueue(result.Items);
        }
        return result;
    }
    Premiere KnownSearchResult(long subjectId)
    {
        lock(searchPages){
            foreach(var page in searchPages.Reverse())
                if(page.Find(x=>x.Subject.Id==subjectId) is {} item)return item;
        }
        throw new ArgumentException("搜索结果已过期，请重新搜索后再试。");
    }
}

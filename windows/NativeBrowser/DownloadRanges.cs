namespace NativeBrowser;

internal static class DownloadRanges
{
    internal const int Chunk=2*1024*1024;
    internal static bool Strong(string? validator)=>validator!=null&&validator.Length>=2&&validator.StartsWith('"')&&validator.EndsWith('"');
    internal static IReadOnlyList<(long Start,long End)> Batch(long offset,long total){
        if(offset<0||total<offset)throw new ArgumentOutOfRangeException(nameof(offset));
        var ranges=new List<(long,long)>();
        for(long position=offset;position<total&&ranges.Count<4;){
            long length=Math.Min(Chunk,total-position);ranges.Add((position,position+length-1));position+=length;
        }
        return ranges;
    }
}

using System.Runtime.InteropServices;
namespace NativeBrowser;
internal static class DownloadFolder
{
    // FOLDERID_Downloads resolves moved/redirected folders, not just USERPROFILE.
    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(in Guid id,uint flags,IntPtr token,out IntPtr path);
    internal static string Root(){
        var id=new Guid("374DE290-123F-4565-9164-39C4925E467B");
        string? path=null;
        if(OperatingSystem.IsWindows()){
            var result=SHGetKnownFolderPath(in id,0,IntPtr.Zero,out var ptr);
            try{if(result==0)path=Marshal.PtrToStringUni(ptr);}finally{if(ptr!=IntPtr.Zero)Marshal.FreeCoTaskMem(ptr);}
        }
        path??=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads");
        Directory.CreateDirectory(path);return path;
    }
    internal static string SafeName(string name){
        foreach(char c in Path.GetInvalidFileNameChars().Concat("<>:\\|?*/\"".ToCharArray()).Distinct())name=name.Replace(c,'_');
        name=name.Trim().Trim('.');
        if(System.Text.RegularExpressions.Regex.IsMatch(name,@"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(?:\.|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase))name="_"+name;
        return string.IsNullOrWhiteSpace(name)?"download.bin":name[..Math.Min(name.Length,120)];
    }
    internal static void DeleteCompletedFile(string path){
        if(!Path.IsPathFullyQualified(path))throw new IOException("Download location unavailable");
        try{
            var attrs=File.GetAttributes(path);
            if((attrs&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)throw new IOException("Only individual downloaded files can be deleted");
            File.Delete(path);
        }catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
    }
    internal static string Publish(string source,string name,string? root=null){
        root??=Root();Directory.CreateDirectory(root);name=SafeName(name);
        var stem=Path.GetFileNameWithoutExtension(name);var ext=Path.GetExtension(name);
        for(int i=0;i<10000;i++){
            var target=Path.Combine(root,i==0?name:$"{stem} ({i}){ext}");
            try{File.Move(source,target,false);return target;}
            catch(IOException) when(File.Exists(target)||Directory.Exists(target)){}
        }
        throw new IOException("No available filename in Downloads.");
    }
}

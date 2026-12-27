using System.Runtime.InteropServices;
using System.Text.Json;
namespace NativeBrowser;
internal static class Core
{
    internal static readonly string Data = Environment.GetCommandLineArgs().Skip(1).FirstOrDefault()=="--smoke-report"
        ? Path.Combine(Path.GetTempPath(),"NativeBrowserSmoke-"+Guid.NewGuid())
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NativeBrowser");
    [DllImport("browser_core", CallingConvention=CallingConvention.Cdecl)]
    private static extern IntPtr browser_call([MarshalAs(UnmanagedType.LPUTF8Str)] string path, [MarshalAs(UnmanagedType.LPUTF8Str)] string request);
    [DllImport("browser_core", CallingConvention=CallingConvention.Cdecl)]
    private static extern void browser_free(IntPtr response);
    internal static JsonElement Call(string op, params (string Key, object Value)[] values)
    {
        if(!op.StartsWith("engine_",StringComparison.Ordinal))Directory.CreateDirectory(Data);
        var request = new Dictionary<string,object>{{"op",op}};
        foreach (var (key,value) in values) request[key]=value;
        IntPtr ptr=browser_call(Path.Combine(Data,"browser.sqlite"),JsonSerializer.Serialize(request));
        if(ptr==IntPtr.Zero) throw new InvalidOperationException("Rust core returned no response.");
        try {
            using var doc=JsonDocument.Parse(Marshal.PtrToStringUTF8(ptr)!);
            var result=doc.RootElement;
            if(!result.GetProperty("ok").GetBoolean()) throw new InvalidOperationException(result.GetProperty("error").GetString());
            return result.GetProperty("value").Clone();
        } finally { browser_free(ptr); }
    }
}

using System.Runtime.InteropServices;
using System.Text;

namespace Laurel;

// One process can only talk to Steam as one game, so this is used once per process
sealed class SteamSession : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate byte InitOld();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int InitFlat(byte[] error);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void Action0();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr Accessor();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate byte Self(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate byte Get(IntPtr self, byte[] name, out byte achieved);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate byte Change(IntPtr self, byte[] name);

    readonly IntPtr lib, stats;
    readonly Get get;
    readonly Change set, clear;
    readonly Self store;
    readonly Action0 callbacks, shutdown;

    public SteamSession(uint appId, string firstAchievement)
    {
        Environment.SetEnvironmentVariable("SteamAppId", appId.ToString());
        Environment.SetEnvironmentVariable("SteamGameId", appId.ToString());

        string dll = Steam.FindApiDll() ?? throw new Exception(
            "No steam_api64.dll found. Install any 64 bit Steam game, or put the file next to Laurel.exe.");
        lib = NativeLibrary.Load(dll);

        bool ok;
        if (Has("SteamAPI_InitFlat")) ok = Bind<InitFlat>("SteamAPI_InitFlat")(new byte[1024]) == 0;
        else ok = Bind<InitOld>("SteamAPI_Init")() != 0;
        if (!ok) throw new Exception("Could not connect. Check that Steam is running and that you own this game.");

        callbacks = Bind<Action0>("SteamAPI_RunCallbacks");
        shutdown = Bind<Action0>("SteamAPI_Shutdown");

        string accessor = Enumerable.Range(11, 10).Reverse()
            .Select(v => $"SteamAPI_SteamUserStats_v{v:000}").FirstOrDefault(Has)
            ?? throw new Exception("This steam_api64.dll is too old: " + dll);
        stats = Bind<Accessor>(accessor)();

        get = Bind<Get>("SteamAPI_ISteamUserStats_GetAchievement");
        set = Bind<Change>("SteamAPI_ISteamUserStats_SetAchievement");
        clear = Bind<Change>("SteamAPI_ISteamUserStats_ClearAchievement");
        store = Bind<Self>("SteamAPI_ISteamUserStats_StoreStats");

        if (Has("SteamAPI_ISteamUserStats_RequestCurrentStats"))
            Bind<Self>("SteamAPI_ISteamUserStats_RequestCurrentStats")(stats);

        for (int i = 0; i < 100; i++)
        {
            callbacks();
            if (IsUnlocked(firstAchievement) != null) return;
            Thread.Sleep(100);
        }
        throw new Exception("Steam did not send your achievements for this game.");
    }

    bool Has(string export) => NativeLibrary.TryGetExport(lib, export, out _);

    T Bind<T>(string export) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(lib, export));

    static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s + "\0");

    public bool? IsUnlocked(string id) => get(stats, Utf8(id), out byte done) != 0 ? done != 0 : null;

    public bool TryChange(string id, bool unlock) => (unlock ? set : clear)(stats, Utf8(id)) != 0;

    public bool Store()
    {
        bool ok = store(stats) != 0;
        for (int i = 0; i < 20; i++) { callbacks(); Thread.Sleep(50); }
        return ok;
    }

    public void Dispose() => shutdown?.Invoke();
}

using System.Drawing.Imaging;
using System.Globalization;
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

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate byte GetTime(IntPtr self, byte[] name, out byte achieved, out uint time);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int GetIcon(IntPtr self, byte[] name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate byte ImageSize(IntPtr self, int image, out uint w, out uint h);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate byte ImageData(IntPtr self, int image, byte[] buffer, int size);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate byte GetInt(IntPtr self, byte[] name, out int value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate byte GetFloat(IntPtr self, byte[] name, out float value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate byte SetInt(IntPtr self, byte[] name, int value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate byte SetFloat(IntPtr self, byte[] name, float value);

    readonly IntPtr lib, stats, utils;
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

        string utilsAccessor = Enumerable.Range(9, 10).Reverse()
            .Select(v => $"SteamAPI_SteamUtils_v{v:000}").FirstOrDefault(Has);
        if (utilsAccessor != null) utils = Bind<Accessor>(utilsAccessor)();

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

    // 0 when the date is unknown
    public uint UnlockTime(string id)
    {
        if (!Has("SteamAPI_ISteamUserStats_GetAchievementAndUnlockTime")) return 0;
        var call = Bind<GetTime>("SteamAPI_ISteamUserStats_GetAchievementAndUnlockTime");
        return call(stats, Utf8(id), out byte done, out uint time) != 0 && done != 0 ? time : 0;
    }

    // null until Steam has the picture, so ask again after RunCallbacks
    public Bitmap Icon(string id)
    {
        if (utils == IntPtr.Zero || !Has("SteamAPI_ISteamUserStats_GetAchievementIcon")) return null;
        int image = Bind<GetIcon>("SteamAPI_ISteamUserStats_GetAchievementIcon")(stats, Utf8(id));
        if (image == 0) return null;
        if (Bind<ImageSize>("SteamAPI_ISteamUtils_GetImageSize")(utils, image, out uint w, out uint h) == 0
            || w == 0 || h == 0 || w > 1024 || h > 1024) return null;

        var pixels = new byte[w * h * 4];
        if (Bind<ImageData>("SteamAPI_ISteamUtils_GetImageRGBA")(utils, image, pixels, pixels.Length) == 0) return null;
        for (int i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);

        var bitmap = new Bitmap((int)w, (int)h);
        var data = bitmap.LockBits(new Rectangle(0, 0, (int)w, (int)h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        bitmap.UnlockBits(data);
        return bitmap;
    }

    public void Pump() => callbacks();

    // as text, null if Steam won't give it
    public string ReadStat(Stat s)
    {
        string prefix = "SteamAPI_ISteamUserStats_GetStat";
        if (s.IsFloat)
        {
            var call = Bind<GetFloat>(Has(prefix + "Float") ? prefix + "Float" : prefix + "0");
            return call(stats, Utf8(s.Id), out float f) != 0 ? f.ToString(CultureInfo.InvariantCulture) : null;
        }
        var read = Bind<GetInt>(Has(prefix + "Int32") ? prefix + "Int32" : prefix);
        return read(stats, Utf8(s.Id), out int i) != 0 ? i.ToString(CultureInfo.InvariantCulture) : null;
    }

    public bool WriteStat(Stat s, string value)
    {
        string prefix = "SteamAPI_ISteamUserStats_SetStat";
        if (s.IsFloat)
            return float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float f)
                && Bind<SetFloat>(Has(prefix + "Float") ? prefix + "Float" : prefix + "0")(stats, Utf8(s.Id), f) != 0;
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i)
            && Bind<SetInt>(Has(prefix + "Int32") ? prefix + "Int32" : prefix)(stats, Utf8(s.Id), i) != 0;
    }

    public bool Store()
    {
        bool ok = store(stats) != 0;
        for (int i = 0; i < 20; i++) { callbacks(); Thread.Sleep(50); }
        return ok;
    }

    public void Dispose() => shutdown?.Invoke();
}

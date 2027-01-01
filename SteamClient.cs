using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

namespace Laurel;

// Talks to the steamclient64.dll that comes with Steam, so no game files are needed.
// Methods are called by their position in Valve's interface headers.
sealed class SteamClient : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr CreateInterface(string version, IntPtr code);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate int CreatePipe(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate byte ReleasePipe(IntPtr self, int pipe);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate int ConnectUser(IntPtr self, int pipe);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate void ReleaseUser(IntPtr self, int pipe, int user);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate IntPtr GetUtils(IntPtr self, int pipe, string version);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate IntPtr GetPart(IntPtr self, int user, int pipe, string version);

    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate byte Plain(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate byte Owns(IntPtr self, uint appId);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate byte GetFloat(IntPtr self, byte[] name, out float value);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate byte GetInt(IntPtr self, byte[] name, out int value);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate byte SetFloat(IntPtr self, byte[] name, float value);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate byte SetInt(IntPtr self, byte[] name, int value);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate byte GetDone(IntPtr self, byte[] name, out byte done);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate byte Named(IntPtr self, byte[] name);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate byte GetTime(IntPtr self, byte[] name, out byte done, out uint time);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate int GetIcon(IntPtr self, byte[] name);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate ulong Request(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate byte ImageSize(IntPtr self, int image, out uint w, out uint h);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate byte ImageData(IntPtr self, int image, byte[] buffer, int size);

    readonly IntPtr client, apps, stats, utils;
    readonly int pipe, user;

    public SteamClient()
    {
        string dll = Path.Combine(Steam.Root, "steamclient64.dll");
        if (!File.Exists(dll)) throw new Exception("Steam doesn't seem to be installed.");
        if (System.Diagnostics.Process.GetProcessesByName("steam").Length == 0)
            throw new Exception("Steam isn't running. Start it, log in and try again.");

        var lib = NativeLibrary.Load(dll);
        var create = Marshal.GetDelegateForFunctionPointer<CreateInterface>(NativeLibrary.GetExport(lib, "CreateInterface"));
        client = create("SteamClient018", IntPtr.Zero);
        if (client == IntPtr.Zero) throw new Exception("This version of Steam isn't supported.");

        pipe = Call<CreatePipe>(client, 0)(client);
        user = pipe == 0 ? 0 : Call<ConnectUser>(client, 2)(client, pipe);
        if (user == 0) throw new Exception("Could not connect to Steam. Check that you are logged in.");

        utils = Call<GetUtils>(client, 9)(client, pipe, "SteamUtils010");
        stats = Call<GetPart>(client, 13)(client, user, pipe, "STEAMUSERSTATS_INTERFACE_VERSION012");
        apps = Call<GetPart>(client, 15)(client, user, pipe, "STEAMAPPS_INTERFACE_VERSION008");
        if (stats == IntPtr.Zero || apps == IntPtr.Zero) throw new Exception("This version of Steam isn't supported.");
    }

    static T Call<T>(IntPtr self, int index) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(self), index * IntPtr.Size));

    static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s + "\0");

    public bool OwnsApp(uint appId) => Call<Owns>(apps, 6)(apps, appId) != 0;

    public void RequestStats()
    {
        Call<Plain>(stats, 0)(stats);
        Call<Request>(stats, 34)(stats); // how many players have each achievement
    }

    public float? ReadFloat(string id) => Call<GetFloat>(stats, 1)(stats, Utf8(id), out float v) != 0 ? v : null;
    public int? ReadInt(string id) => Call<GetInt>(stats, 2)(stats, Utf8(id), out int v) != 0 ? v : null;
    public bool Write(string id, float value) => Call<SetFloat>(stats, 3)(stats, Utf8(id), value) != 0;
    public bool Write(string id, int value) => Call<SetInt>(stats, 4)(stats, Utf8(id), value) != 0;
    public bool? IsUnlocked(string id) => Call<GetDone>(stats, 6)(stats, Utf8(id), out byte done) != 0 ? done != 0 : null;
    public bool Unlock(string id) => Call<Named>(stats, 7)(stats, Utf8(id)) != 0;
    public bool Lock(string id) => Call<Named>(stats, 8)(stats, Utf8(id)) != 0;

    public uint UnlockTime(string id) =>
        Call<GetTime>(stats, 9)(stats, Utf8(id), out byte done, out uint time) != 0 && done != 0 ? time : 0;

    public bool Store() => Call<Plain>(stats, 10)(stats) != 0;

    // -1 until Steam has answered
    public float Percent(string id) => Call<GetFloat>(stats, 37)(stats, Utf8(id), out float p) != 0 ? p : -1;

    // null until Steam has the picture
    public Bitmap Icon(string id)
    {
        int image = Call<GetIcon>(stats, 11)(stats, Utf8(id));
        if (image == 0 || utils == IntPtr.Zero) return null;
        if (Call<ImageSize>(utils, 5)(utils, image, out uint w, out uint h) == 0 || w == 0 || h == 0 || w > 1024 || h > 1024)
            return null;

        var pixels = new byte[w * h * 4];
        if (Call<ImageData>(utils, 6)(utils, image, pixels, pixels.Length) == 0) return null;
        for (int i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);

        var bitmap = new Bitmap((int)w, (int)h);
        var data = bitmap.LockBits(new Rectangle(0, 0, (int)w, (int)h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        bitmap.UnlockBits(data);
        return bitmap;
    }

    public void Dispose()
    {
        if (user != 0) Call<ReleaseUser>(client, 4)(client, pipe, user);
        if (pipe != 0) Call<ReleasePipe>(client, 1)(client, pipe);
    }
}

using System.Text;
using System.Text.RegularExpressions;

namespace Laurel;

static class Vdf
{
    // Steam's binary KeyValues, used by the files in appcache/stats
    public static Dictionary<string, object> ReadBinary(string path)
    {
        using var r = new BinaryReader(File.OpenRead(path));
        return ReadMap(r);
    }

    static Dictionary<string, object> ReadMap(BinaryReader r)
    {
        var map = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        while (r.BaseStream.Position < r.BaseStream.Length)
        {
            byte type = r.ReadByte();
            if (type == 8 || type == 11) break;
            string key = ReadString(r);
            map[key] = type switch
            {
                0 => ReadMap(r),
                1 => ReadString(r),
                2 or 4 or 6 => r.ReadInt32(),
                3 => r.ReadSingle(),
                7 or 10 => r.ReadInt64(),
                _ => throw new InvalidDataException("unknown type " + type)
            };
        }
        return map;
    }

    static string ReadString(BinaryReader r)
    {
        var bytes = new List<byte>();
        byte b;
        while ((b = r.ReadByte()) != 0) bytes.Add(b);
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    // enough of the text format for libraryfolders.vdf and appmanifest files
    public static IEnumerable<string> Values(string text, string key) =>
        Regex.Matches(text, "\"" + key + "\"\\s+\"((?:\\\\.|[^\"\\\\])*)\"")
             .Select(m => m.Groups[1].Value.Replace("\\\\", "\\").Replace("\\\"", "\""));
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

namespace Le2Fr.Core;

/// <summary>A versioned dub package: package.json plus, per stage, a manifest and a package file.</summary>
public sealed class Package
{
    public string Dir { get; private set; }
    public string Version { get; private set; }
    public List<string> Stages { get; } = new List<string>();
    public Dictionary<string, string> Pristine { get; } = new Dictionary<string, string>();
    public Dictionary<string, string> Output { get; } = new Dictionary<string, string>();

    public static string Sha256File(string path)
    {
        using (var sha = SHA256.Create())
        using (var f = File.OpenRead(path))
        {
            var hash = sha.ComputeHash(f);
            return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
        }
    }

    public static Package Load(string dir)
    {
        var metaPath = Path.Combine(dir, "package.json");
        if (!File.Exists(metaPath)) throw new InvalidDataException("package.json absent : " + dir);
        var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        var meta = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(metaPath));

        var pkg = new Package
        {
            Dir = dir,
            Version = meta.ContainsKey("version") ? Convert.ToString(meta["version"]) : null,
        };
        var stages = meta.ContainsKey("stages") ? meta["stages"] as Dictionary<string, object> : null;
        if (stages == null) throw new InvalidDataException("package.json sans stages : " + dir);

        foreach (var kv in stages)
        {
            var sid = kv.Key;
            var st = kv.Value as Dictionary<string, object>;
            if (st == null) throw new InvalidDataException("stage illisible : " + sid);
            var pristine = ReadHashes(st, "sha256_pristine");
            var output = ReadHashes(st, "sha256_out");

            foreach (var pair in new[] { new[] { "manifest", Path.Combine("manifests", sid) },
                                         new[] { "package", Path.Combine("packages", sid + "_0") } })
            {
                var key = pair[0];
                var path = Path.Combine(dir, pair[1]);
                if (!File.Exists(path)) throw new InvalidDataException("paquet incomplet : " + path);
                if (!output.ContainsKey(key) || Sha256File(path) != output[key])
                    throw new InvalidDataException("empreinte fausse dans le paquet : " + path);
            }
            pkg.Stages.Add(sid);
            foreach (var k in pristine.Keys) pkg.Pristine[sid + "/" + k] = pristine[k];
            foreach (var k in output.Keys) pkg.Output[sid + "/" + k] = output[k];
        }
        return pkg;
    }

    static Dictionary<string, string> ReadHashes(Dictionary<string, object> st, string name)
    {
        var result = new Dictionary<string, string>();
        var raw = st.ContainsKey(name) ? st[name] as Dictionary<string, object> : null;
        if (raw == null) throw new InvalidDataException("champ absent : " + name);
        foreach (var kv in raw) result[kv.Key] = Convert.ToString(kv.Value);
        return result;
    }

    public string PristineOf(string sid, string kind) => Pristine[sid + "/" + kind];
    public string OutputOf(string sid, string kind) => Output[sid + "/" + kind];
}

/// <summary>The stub fail state of the engine: reported to the user, never a crash.</summary>
public sealed class PatchException : Exception
{
    public PatchException(string message) : base(message) { }
}

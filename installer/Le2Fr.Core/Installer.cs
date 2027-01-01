using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace Le2Fr.Core;

public enum FileState { Pristine, Vf, Foreign, Missing }

/// <summary>
/// The installer engine. Same rules as the Python original, paid for during development:
/// the pristine backup is trusted by SHA-256, never by its existence; an unknown game is REFUSED;
/// refuse while the game runs; every copy is proven by re-hashing the destination.
/// </summary>
public sealed class Installer
{
    public const string StateFile = "vf_state.json";
    public const string PristineDir = "pristine";
    public const string LegacyDir = "_LE2FR_BACKUP";
    const string ExeName = "loneecho2.exe";

    public string GameDir { get; }
    public Action<string> Log { get; set; }

    public Installer(string gameDir, Action<string> log = null)
    {
        GameDir = gameDir;
        Log = log ?? (_ => { });
    }

    public string BackupDir => Path.Combine(GameDir, LegacyDir);
    public string StatePath => Path.Combine(BackupDir, StateFile);

    string Rad => Path.Combine(GameDir, GameLocator.DataRel);
    public string ManifestPath(string sid) => Path.Combine(Rad, "manifests", sid);
    public string PackagePath(string sid) => Path.Combine(Rad, "packages", sid + "_0");
    string PristinePath(string sid) => Path.Combine(BackupDir, PristineDir, sid);

    public Dictionary<string, object> ReadState()
    {
        if (!File.Exists(StatePath)) return new Dictionary<string, object>();
        try
        {
            var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            return ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(StatePath))
                   ?? new Dictionary<string, object>();
        }
        catch (Exception)
        {
            return new Dictionary<string, object>();
        }
    }

    public string InstalledVersion =>
        ReadState().ContainsKey("version") ? Convert.ToString(ReadState()["version"]) : null;

    public static bool GameRunning(out bool certain)
    {
        try
        {
            var procs = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExeName));
            certain = true;
            foreach (var p in procs) p.Dispose();
            return procs.Length > 0;
        }
        catch (Exception)
        {
            certain = false;   // cannot tell -> the caller treats it as running
            return true;
        }
    }

    /// <summary>pristine / vf / foreign, by comparing hashes only.</summary>
    public FileState Classify(string sid, Package pkg)
    {
        var m = ManifestPath(sid);
        var p = PackagePath(sid);
        if (!File.Exists(m) || !File.Exists(p)) return FileState.Missing;
        var hm = Package.Sha256File(m);
        var hp = Package.Sha256File(p);
        if (hm == pkg.PristineOf(sid, "manifest") && hp == pkg.PristineOf(sid, "package"))
            return FileState.Pristine;
        if (hm == pkg.OutputOf(sid, "manifest") && hp == pkg.OutputOf(sid, "package"))
            return FileState.Vf;
        var state = ReadState();
        var files = state.ContainsKey("files") ? state["files"] as Dictionary<string, object> : null;
        var known = files != null && files.ContainsKey(sid)
            ? files[sid] as Dictionary<string, object> : null;
        if (known != null
            && Convert.ToString(known["manifest"]) == hm
            && Convert.ToString(known["package"]) == hp)
            return FileState.Vf;
        return FileState.Foreign;
    }

    /// <summary>Paths of a valid pristine backup for this stage, or null.</summary>
    public string[] ValidBackup(string sid, Package pkg)
    {
        var dir = PristinePath(sid);
        var man = Path.Combine(dir, Path.GetFileName(ManifestPath(sid)));
        var pkgf = Path.Combine(dir, Path.GetFileName(PackagePath(sid)));
        if (File.Exists(man) && File.Exists(pkgf)
            && Package.Sha256File(man) == pkg.PristineOf(sid, "manifest")
            && Package.Sha256File(pkgf) == pkg.PristineOf(sid, "package"))
            return new[] { man, pkgf };

        // migrate the old flat layout, but only if its bytes are the real pristine
        var lman = Path.Combine(BackupDir, "manifests", sid);
        var lpkg = Path.Combine(BackupDir, "packages", sid + "_0");
        if (File.Exists(lman) && File.Exists(lpkg)
            && Package.Sha256File(lman) == pkg.PristineOf(sid, "manifest")
            && Package.Sha256File(lpkg) == pkg.PristineOf(sid, "package"))
        {
            Directory.CreateDirectory(dir);
            File.Copy(lman, man, true);
            File.Copy(lpkg, pkgf, true);
            return new[] { man, pkgf };
        }
        return null;
    }

    /// <summary>Install (or update to) the package. Returns true on success.</summary>
    public bool Install(Package pkg, bool force = false)
    {
        bool certain;
        var running = GameRunning(out certain);
        if (running || !certain)
        {
            Log("Lone Echo II semble tourner (ou l'etat est incertain). Ferme le jeu d'abord.");
            return false;
        }

        var state = ReadState();
        var filesState = new Dictionary<string, object>();
        foreach (var sid in pkg.Stages)
        {
            var kind = Classify(sid, pkg);
            if (kind == FileState.Foreign && !force)
            {
                Log(sid + " : version du jeu non reconnue (ni l'original, ni la VF)."
                    + " Utilise --force seulement si tu sais pourquoi.");
                return false;
            }
            if (kind == FileState.Missing)
            {
                Log(sid + " : fichiers du paquet introuvables dans le jeu.");
                return false;
            }

            var backup = ValidBackup(sid, pkg);
            if (backup == null)
            {
                if (kind != FileState.Pristine)
                {
                    Log(sid + " : pas de sauvegarde valable de l'original, et le jeu n'est pas"
                        + " dans son etat d'origine. Je refuse.");
                    return false;
                }
                var dir = PristinePath(sid);
                Directory.CreateDirectory(dir);
                File.Copy(ManifestPath(sid), Path.Combine(dir, Path.GetFileName(ManifestPath(sid))), true);
                File.Copy(PackagePath(sid), Path.Combine(dir, Path.GetFileName(PackagePath(sid))), true);
                backup = new[]
                {
                    Path.Combine(dir, Path.GetFileName(ManifestPath(sid))),
                    Path.Combine(dir, Path.GetFileName(PackagePath(sid))),
                };
                Log(sid + " : sauvegarde de l'original creee.");
            }

            // copy, then prove the destination by its own hash
            File.Copy(Path.Combine(pkg.Dir, "manifests", sid), ManifestPath(sid), true);
            if (Package.Sha256File(ManifestPath(sid)) != pkg.OutputOf(sid, "manifest"))
            {
                Log(sid + " : la copie du manifeste ne verifie pas son empreinte.");
                return false;
            }
            File.Copy(Path.Combine(pkg.Dir, "packages", sid + "_0"), PackagePath(sid), true);
            if (Package.Sha256File(PackagePath(sid)) != pkg.OutputOf(sid, "package"))
            {
                Log(sid + " : la copie du paquet ne verifie pas son empreinte.");
                return false;
            }

            filesState[sid] = new Dictionary<string, string>
            {
                { "manifest", pkg.OutputOf(sid, "manifest") },
                { "package", pkg.OutputOf(sid, "package") },
            };
            Log(sid + " : " + KindName(kind) + " -> VF " + pkg.Version);
        }

        state["version"] = pkg.Version;
        state["installed"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
        state["files"] = filesState;
        Directory.CreateDirectory(BackupDir);
        var wser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        File.WriteAllText(StatePath, wser.Serialize(state), new UTF8Encoding(false));
        Log("VF " + pkg.Version + " installee. Relance le jeu.");
        return true;
    }

    public bool Uninstall()
    {
        bool certain;
        var running = GameRunning(out certain);
        if (running || !certain)
        {
            Log("Lone Echo II semble tourner. Ferme le jeu d'abord.");
            return false;
        }
        var state = ReadState();
        var files = state.ContainsKey("files") ? state["files"] as Dictionary<string, object> : null;
        if (files == null || files.Count == 0)
        {
            Log("Aucune installation VF connue.");
            return false;
        }
        foreach (var kv in files)
        {
            var sid = kv.Key;
            var dir = PristinePath(sid);
            var man = Path.Combine(dir, Path.GetFileName(ManifestPath(sid)));
            var pkgf = Path.Combine(dir, Path.GetFileName(PackagePath(sid)));
            if (!File.Exists(man) || !File.Exists(pkgf))
            {
                Log(sid + " : sauvegarde de l'original absente. Restauration impossible.");
                return false;
            }
            File.Copy(man, ManifestPath(sid), true);
            File.Copy(pkgf, PackagePath(sid), true);
            Log(sid + " : original restaure.");
        }
        File.Delete(StatePath);
        Log("Jeu revenu a l'original. Relance le jeu.");
        return true;
    }

    static string KindName(FileState s)
    {
        switch (s)
        {
            case FileState.Pristine: return "original";
            case FileState.Vf: return "vf";
            default: return "inconnu";
        }
    }
}

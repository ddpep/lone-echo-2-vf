using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Le2Fr.Core;

/// <summary>
/// Locates a Lone Echo 2 install. Meta does not install in one fixed place: the library can sit on
/// any drive, and the only authoritative record is the manifest Meta writes for the app
/// (CoreData\Manifests\...loneecho2.json, field launchFile). We read that first, then the registry
/// base, then the usual folders, then a bounded scan of the fixed drives.
/// </summary>
public static class GameLocator
{
    public const string DataRel = @"_data\5932408047\rad16\win10";
    public const string ExeRel = @"bin\win10\loneecho2.exe";

    static readonly string[] BaseKeys =
    {
        @"SOFTWARE\WOW6432Node\Oculus VR, LLC\Oculus",
        @"SOFTWARE\Oculus VR, LLC\Oculus",
    };

    static readonly string[] RelativeRoots =
    {
        @"Software\ready-at-dawn-lone-echo-2",
        @"Oculus\Software\ready-at-dawn-lone-echo-2",
        @"Meta Horizon\Software\ready-at-dawn-lone-echo-2",
        @"Games\ready-at-dawn-lone-echo-2",
        @"Program Files\Oculus\Software\ready-at-dawn-lone-echo-2",
        @"Program Files (x86)\Oculus\Software\ready-at-dawn-lone-echo-2",
        @"Program Files\Meta Horizon\Software\ready-at-dawn-lone-echo-2",
    };

    public static bool IsGameDir(string dir) =>
        !string.IsNullOrEmpty(dir)
        && Directory.Exists(Path.Combine(dir, DataRel, "manifests"))
        && File.Exists(Path.Combine(dir, ExeRel));

    /// <summary>Install roots Meta registered, from the "Base" registry value.</summary>
    public static IEnumerable<string> MetaBases()
    {
        var found = new List<string>();
        foreach (var key in BaseKeys)
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(key))
                using (var sub = k?.OpenSubKey("Config"))
                {
                    var b = k?.GetValue("Base") as string;
                    if (!string.IsNullOrEmpty(b)) found.Add(b.TrimEnd('\\', '/'));
                    var b2 = sub?.GetValue("Base") as string;
                    if (!string.IsNullOrEmpty(b2)) found.Add(b2.TrimEnd('\\', '/'));
                }
            }
            catch (Exception) { }
        }
        return found.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Game folders recorded in Meta's app manifests (the authoritative record).</summary>
    public static IEnumerable<string> FromMetaManifests(IEnumerable<string> bases)
    {
        var result = new List<string>();
        var rx = new Regex("\"launchFile\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*loneecho2\\.exe)\"",
                           RegexOptions.IgnoreCase);
        foreach (var b in bases)
        {
            foreach (var rel in new[] { @"CoreData\Manifests", @"Manifests", @"Software\Manifests" })
            {
                var dir = Path.Combine(b, rel);
                if (!Directory.Exists(dir)) continue;
                string[] files;
                try { files = Directory.GetFiles(dir, "*.json"); }
                catch (Exception) { continue; }
                foreach (var f in files)
                {
                    var name = Path.GetFileName(f);
                    if (name.IndexOf("lone-echo", StringComparison.OrdinalIgnoreCase) < 0
                        && name.IndexOf("loneecho", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    try
                    {
                        var m = rx.Match(File.ReadAllText(f));
                        if (!m.Success) continue;
                        var exe = Regex.Unescape(m.Groups[1].Value);
                        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(exe), "..", "..", ".."));
                        result.Add(root);
                    }
                    catch (Exception) { }
                }
            }
        }
        return result.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    static IEnumerable<string> DriveScan()
    {
        foreach (var d in DriveInfo.GetDrives())
        {
            if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
            foreach (var rel in RelativeRoots)
                yield return Path.Combine(d.RootDirectory.FullName, rel);
        }
    }

    /// <summary>First valid install: explicit path, Meta manifests, registry base, usual folders, drive scan.</summary>
    public static string Find(string explicitPath = null)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrEmpty(explicitPath)) candidates.Add(explicitPath);
        var bases = MetaBases().ToList();
        candidates.AddRange(FromMetaManifests(bases));
        foreach (var b in bases)
            foreach (var rel in RelativeRoots)
                candidates.Add(Path.Combine(b, rel));
        candidates.AddRange(DriveScan());
        return candidates.FirstOrDefault(IsGameDir);
    }

    /// <summary>Explain where a game folder was found, for the log.</summary>
    public static string Provenance(string dir)
    {
        if (string.IsNullOrEmpty(dir)) return "introuvable";
        var bases = MetaBases().ToList();
        if (FromMetaManifests(bases).Any(p => string.Equals(p, dir, StringComparison.OrdinalIgnoreCase)))
            return "manifeste Meta";
        foreach (var b in bases)
            if (dir.StartsWith(b, StringComparison.OrdinalIgnoreCase)) return "dossier Meta";
        foreach (var rel in RelativeRoots)
            if (dir.EndsWith(rel, StringComparison.OrdinalIgnoreCase)) return "dossier usuel";
        return "chemin indique";
    }
}

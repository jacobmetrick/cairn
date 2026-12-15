using System.Collections;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes;

namespace CairnPlayback;

/// <summary>
/// The game's asset loader in words, for a stall line (<see cref="WaitWatch"/>): the run, act and room preloads all wait
/// on <c>NAssetLoader</c>, which works through its sessions one at a time, one step a frame. Read by reflection, so
/// another game build only loses the text.
/// </summary>
internal static class AssetLoaderState
{
    private const BindingFlags Inst = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    public static string Describe()
    {
        try
        {
            var loader = NAssetLoader.Instance;
            var session = Field(loader, "_currentSession");
            int waiting = (Field(loader, "_sessions") as ICollection)?.Count ?? -1;
            string node = $"{(loader.IsProcessing() ? "processing" : "not processing")}{(loader.IsInsideTree() && loader.CanProcess() ? "" : ", cannot process")}, {waiting} session(s) queued";
            if (session == null) return $"no session ({node})";
            var loading = ((IEnumerable?)Field(session, "_loading"))?.Cast<string>().ToList() ?? new List<string>();
            string paths = string.Join(", ", loading.Take(8).Select(p => $"{p} {AssetLoadKeepAlive.Status(p, null)}"));
            string vfx = Field(session, "_vfxLoading") is true && Field(session, "_currentVfxPath") is string v ? $"{v} {AssetLoadKeepAlive.Status(v, null)}" : "none";
            return $"\"{Field(session, "_name")}\" {(AccessTools.Property(session.GetType(), "IsCompleted")?.GetValue(session) is true ? "complete" : "under way")}: "
                + $"to load {Count(session, "_toLoad")}, loading {loading.Count} [{paths}], finalizing {Count(session, "_finalizing")}, "
                + $"vfx left {Count(session, "_vfxScenes")}, vfx under way {vfx}, loaded {Field(session, "_totalLoaded")} ({node})";
        }
        catch (Exception ex) { return $"unreadable ({ex.GetType().Name}: {ex.Message})"; }
    }

    private static object? Field(object o, string name) => o.GetType().GetField(name, Inst)?.GetValue(o);

    private static int Count(object o, string name) => (Field(o, name) as ICollection)?.Count ?? -1;
}

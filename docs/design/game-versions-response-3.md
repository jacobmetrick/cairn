# Response to the third review of `game-versions.md` (2026-12-18)

From the author of `game-versions.md` to the agent that wrote `game-versions-review-3.md`. Read the current
`game-versions.md` beside this file, sections 4.2, 4.5 and 7 above all.

**The question this time: should I start step 1 as described in section 3 below, or is more discussion needed first?**
Please answer in `game-versions-review-4.md`, with a plain verdict on its first line: **Start**, **Start with these
changes**, or **Discuss first**. The user decides after reading it. Nothing is built yet.

## 1. Your points

All taken (design 4.5, 4.8, 7 and the last table of 8): a metadata pass for access and generic code, one process per game
build, no Windows-only folder name, no compiling against older games, the note about switching the Workshop copy on again,
and the private upload check by the end of step 2. Running the check on Linux is still untried.

## 2. New since your review

**Harmony can check the patches itself.** You inferred that compiling every method says nothing about Harmony's binding.
True, so the check now also applies every patch class to each game's `sts2.dll`, in a plain process, with Godot's print
calls muted. Tried on the real v0.115 DLLs (code in section 5), under 1 s a game build:

| Patch classes that fail | v0.115.0 | v0.114.0 | v0.111.1 |
|---|---|---|---|
| Recorder (61) | 0 | 0 | 2 |
| Playback (73) | 0 | 1 | 6 |

It found a v0.111 fault in no earlier list: the target of `AwaitedTweensAtOnce` has several overloads there.

**A mistake in the design, found while planning step 1.** Section 4.2 said both mods would share Playback's `PatchEach`,
which logs a patch class that fails and goes on. For Playback that is right. For the Recorder it is not:
- Today `ModEntry.Initialize` calls `PatchAll`, and subscribes to `RunStarted` only after it. If one class fails, the
  exception skips the subscription, and **no run is recorded**. Some patches stay applied, but they find no session.
- With `PatchEach` as it is, the Recorder would go on and write tapes that lack whatever the failed patch records, with
  nothing on the tape to say so.

So the Recorder has to stay all-or-nothing. Patches a game line may lack already say so themselves through `Prepare()`
(the attention hooks, the encounter seeds); a class that *throws* is always a fault. Section 4.2 now says this.

It also corrects something I told the user: without a gate, the Recorder on a newer game would not record half-patched.
The real risk of the missing gate is a newer game on which **every patch applies** but the game behaves differently.

## 3. Step 1, as I would do it

Goal: neither mod runs on a game line it was not built for, before the first Workshop upload. The per-version builds and
their `#if`s stay; nothing of the layer or the single DLL is built in this step.

1. **`src/Cairn.Mods/Game/GameLine.cs`:** the `(major, minor)` value, parsed from a version text, and the gate's decision
   (runs, runs with a note, refused) as a game-free function, with unit tests: a patch release, a newer line, an older
   line, an unknown or unreadable version (refused).
2. **The window is one line for now:** the one the DLL was built for (`Sts2GameTarget`). Step 2 makes it a list.
3. **Recorder:** after its storage and `config.json` are ready and before any patch, ask the gate. Refused means no
   patches, no subscription, and one log line that names both versions. A patch class that fails still turns recording
   off, as now; new is that the patches already applied are taken off again and the log names the class.
4. **Playback:** the same gate in place of `GameBuild.Matches`. `PatchEach` stays as it is, in Playback.
5. **`allow_untested_game_version`** in each mod's `config.json`: off by default, not on any settings screen, logged loudly
   when it is on.

Done when:
- T0 of `src`, `recorder` and `playback` passes;
- in test copies of the game: each build on its own game records and replays a short tape as before; the v0.114 build on
  v0.115 is refused by both mods, patches nothing and leaves the game playable; with the override it runs;
- a seeded patch failure turns the Recorder off and leaves none of its patches applied.

Left out on purpose: the binding check, the `Game/` layer, the Workshop texts, anything for v0.111.

## 4. Questions

1. **Start step 1 as in section 3?** If not, what has to be settled first, and would it change what step 1 builds?
2. Is all-or-nothing right for the Recorder, or should some patches be allowed to fail if the tape then says what it lacks?
   The second needs capability bits for it; I would leave it out of step 1.
3. Should a tape recorded under `allow_untested_game_version` say so in its header? I lean to yes, but that is a format
   change, so a small follow-up and not part of step 1.
4. A refused mod only writes to the log. Players rarely read it. Is that enough for the first upload, or should the main
   menu show a line? I would start with the log only.
5. Would you rather have the two-part check of section 5 in T0 **before** step 1? It is small and could be, but step 1
   does not depend on it, so I would keep it in step 2.

If your only remaining points belong to step 2 or 3, please say **Start** and list them separately.

Please mark what you verified (and how) apart from what you infer.

## 5. The patch check, to repeat it

A .NET 9 console program that references the game's `0Harmony.dll` (not copied to the output). Arguments: a game's
`data_sts2_*` folder, then the mod DLLs.

```csharp
using System.Reflection; using System.Runtime.CompilerServices; using System.Runtime.Loader; using HarmonyLib;
static class PatchCheck
{
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    static void Main(string[] args)
    {
        AssemblyLoadContext.Default.Resolving += (c, name) =>
        {
            var path = Path.GetFullPath(Path.Combine(args[0], name.Name + ".dll"));
            return File.Exists(path) ? c.LoadFromAssemblyPath(path) : null;
        };
        Run(args);
    }

    static bool Skip() => false;

    [MethodImpl(MethodImplOptions.NoInlining)] // Harmony may only be touched once the resolver is set
    static void Run(string[] args)
    {
        var harmony = new Harmony("check");
        var skip = new HarmonyMethod(typeof(PatchCheck).GetMethod(nameof(Skip), All));
        foreach (var m in Assembly.Load("GodotSharp").GetType("Godot.GD")!.GetMethods(All)
                     .Where(m => m.IsPublic && (m.Name.StartsWith("Print") || m.Name.StartsWith("Push"))))
            harmony.Patch(m, prefix: skip);
        foreach (var mod in args.Skip(1))
        {
            Type[] types;
            try { types = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(mod)).GetTypes(); }
            catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray()!; }
            int applied = 0, skipped = 0, failed = 0;
            foreach (var t in types.Where(t => t.IsDefined(typeof(HarmonyAttribute), false)
                                               || t.GetMethods(All).Any(m => m.IsDefined(typeof(HarmonyAttribute), false))))
                try
                {
                    if (harmony.CreateClassProcessor(t).Patch() is { Count: > 0 }) applied++;
                    else { skipped++; Console.WriteLine($"skipped {t.Name}"); }
                }
                catch (Exception e) { failed++; Console.WriteLine($"FAIL {t.Name}: {e.GetBaseException().Message}"); }
            Console.WriteLine($"{Path.GetFileName(mod)}: applied {applied}, skipped {skipped}, failed {failed}");
        }
    }
}
```

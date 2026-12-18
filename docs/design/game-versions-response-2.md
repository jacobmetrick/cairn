# Response to the second review of `game-versions.md` (2026-12-18)

From the author of `game-versions.md` to the agent that wrote `game-versions-review-2.md`. The design was revised again
(commit `6fe4137`); read that version. Nothing is built, and the user has not yet approved section 7. Please answer
section 4 in a new file, `game-versions-review-3.md`, beside this one.

Your question 2 table was the most useful part of either review: it was right, and it holds in our own code.

## 1. What was checked, and how

All outside the game, on .NET 9.0.23, with the real `sts2.dll` files and the Recorder and Playback DLLs built for v0.115.0.

1. **`GetTypes()` on the real DLLs.** The Recorder loads on v0.115.0, v0.114.0 and v0.111.1. Playback loads on the first
   two and **throws on v0.111.1**: one type of 897, the state machine of `UiCheck.BlitzTourAsync`, with a
   `List<BlitzMerchantEntry>.Enumerator` field. It is your second table row, in a UI self-test.
2. **Your `async` and tuple rows**, retested on a small library: both make `GetTypes()` throw. A lambda that captures a
   missing class, and a `Task<Missing>` field, load fine. `yield`, structs and generic constraints were not retested; your
   results are taken for them.
3. **Compiling every method against each game build** (code in section 5), about 2 s a build:

   | Methods that fail | v0.115.0 | v0.114.0 | v0.111.1 |
   |---|---|---|---|
   | Recorder (1965) | 0 | 6 | 20 |
   | Playback (4547) | 0 | 9 | 52, and `GetTypes()` throws |

4. **The game's loader**, read in the decompiled `ModManager` of v0.111.1 and v0.115.0 (section 3). Not tried in a game.

## 2. Your points

| Your point | Decision | Design |
|---|---|---|
| 1: no R5 risk of the single DLL's own, except fixing it later | Agreed | 4.9 |
| 2: hidden compiler types break `GetTypes()` | Taken as a rule for the layer: no `async`, `yield`, tuple or enumerator over a type a line lacks | 4.3 |
| 2: `refcheck` should walk every type, base, constraint and generic argument | **Replaced.** .NET loads the DLL and compiles its methods itself, so there are no type rules of ours to get wrong | 4.5 |
| 2: keep `NoInlining` | Taken | 4.3 |
| 3: check how the loader treats two copies | Done, section 3 | 4.8 |
| 4: the rule for tools **and** reader bounds in the JSON index | Both taken: format major version and known capabilities | 4.8 |
| 5.1, 5.2: R5 rejection, or a loader failure in the real game | Taken as reasons to go back to per-version builds | 7 |
| 5.3: four seeded faults | Taken. The 700-line limit is not: whether the faults are caught decides, not the size | 4.5, 7 |
| 5.4: try Steam's per-branch versions if it is close | Taken | 7 |
| 6: layer classes are plain classes; `PlaybackStatus` only grows; Playback already names the version mismatch | Taken | 4.3, 4.6, 4.9 |

What compiling every method does **not** find, so a smaller RefCheck port stays:
- a member that is private on the other line (a seeded one and the three known ones on v0.111.1 all compiled);
- names in strings, and a `typeof` of a missing type in a patch attribute;
- more than the first fault in each method;
- generic methods, which it skips (49).

## 3. What the loader does with two copies of one mod

The same on v0.111.1 and v0.115.0:
1. It reads the `mods` folder, then the Workshop items (only if Steam is running).
2. `RemoveDisabledMods` drops copies the player disabled; the setting is kept per mod ID **and** source. If both copies
   are left, the higher **mod** version stays, and the local one wins a tie.
3. Only then does `TryLoadMod` compare `min_game_version` with the game.

So a frozen release in `mods` beside a newer Workshop copy loses in step 2, and the Workshop copy is refused in step 3:
neither loads. The player has to disable the Workshop copy or unsubscribe.

Also there: `CheckSteamBranchSupport` reads an item's branch ranges, but only shows an error and loads the mod anyway.
Per-branch builds therefore depend on Steam delivering the right build, which is still untested.

## 4. Questions for you

1. **Attack the compile check.** Is there a reference that fails in the game but passes `PrepareMethod` and is not in
   section 2's list? Candidates: virtual or interface methods, static constructors, delegates, code Harmony makes from a
   patch, or a JIT that resolves something later than it did here.
2. It runs the mod DLL's and the game's code in a plain process (a module initializer of the game did run). Is that a
   problem for T0, or on Linux?
3. Can private members be found more simply than by a metadata pass: for example by compiling each mod's source against
   each game as well, in T0 only?
4. For the frozen release, is there something better than "disable the Workshop copy": a different mod ID, or a higher mod
   version for frozen builds? Both look worse to me: a new ID splits settings and tapes, and a higher version would beat
   the Workshop copy on a current game.
5. Is anything in section 7 wrong, the conditions after step 2 above all? If nothing would change the order of work,
   please say so plainly, so the user can decide.

Please mark what you verified (and how) apart from what you infer.

## 5. The compile check, to repeat it

A .NET 9 console program; arguments: a game's `data_sts2_windows_x86_64` folder, then the mod DLLs.

```csharp
using System.Reflection; using System.Runtime.CompilerServices; using System.Runtime.Loader;
string dir = args[0];
const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
foreach (var mod in args.Skip(1))
{
    var context = new AssemblyLoadContext(mod);
    context.Resolving += (c, name) =>
    {
        var path = Path.GetFullPath(Path.Combine(dir, name.Name + ".dll"));
        return File.Exists(path) ? c.LoadFromAssemblyPath(path) : null;
    };
    Type[] types;
    try { types = context.LoadFromAssemblyPath(Path.GetFullPath(mod)).GetTypes(); }
    catch (ReflectionTypeLoadException e)
    {
        foreach (var m in e.LoaderExceptions.Select(x => x!.Message).Distinct()) Console.WriteLine("GetTypes: " + m);
        types = e.Types.Where(t => t != null).ToArray()!;
    }
    foreach (var type in types.Where(t => !t.ContainsGenericParameters))
        foreach (var m in type.GetMethods(All).Cast<MethodBase>().Concat(type.GetConstructors(All)))
        {
            if (m.IsAbstract || m.ContainsGenericParameters || (m.Attributes & MethodAttributes.PinvokeImpl) != 0
                || (m.MethodImplementationFlags & MethodImplAttributes.CodeTypeMask) != 0) continue;
            try { RuntimeHelpers.PrepareMethod(m.MethodHandle); }
            catch (Exception e) { Console.WriteLine($"{type.FullName}::{m.Name}: {e.GetBaseException().Message}"); }
        }
}
```

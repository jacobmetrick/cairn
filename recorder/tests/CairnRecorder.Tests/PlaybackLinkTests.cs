using System.Reflection;
using System.Reflection.Emit;
using CairnRecorder;
using Xunit;

namespace CairnRecorder.Tests;

/// <summary>The Recorder's link to Cairn Playback's <c>PlaybackStatus.DrivesRun</c>, by reflection.</summary>
public class PlaybackLinkTests
{
    [Fact]
    public void Absent_then_present_then_driving()
    {
        // No CairnPlayback assembly loaded: not driving.
        Assert.False(PlaybackLink.DrivesRun);

        // A stand-in for Cairn Playback 0.13.0: CairnPlayback.PlaybackStatus with a public static bool DrivesRun that
        // returns a static field.
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(PlaybackLink.AssemblyName), AssemblyBuilderAccess.Run);
        var module = assembly.DefineDynamicModule(PlaybackLink.AssemblyName);
        var type = module.DefineType(PlaybackLink.TypeName, TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        var field = type.DefineField("Value", typeof(bool), FieldAttributes.Public | FieldAttributes.Static);
        var getter = type.DefineMethod("get_DrivesRun", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.SpecialName, typeof(bool), Type.EmptyTypes);
        var il = getter.GetILGenerator();
        il.Emit(OpCodes.Ldsfld, field);
        il.Emit(OpCodes.Ret);
        type.DefineProperty("DrivesRun", PropertyAttributes.None, typeof(bool), null).SetGetMethod(getter);
        var built = type.CreateType();

        Assert.False(PlaybackLink.DrivesRun);
        built.GetField("Value")!.SetValue(null, true);
        Assert.True(PlaybackLink.DrivesRun);
        built.GetField("Value")!.SetValue(null, false);
        Assert.False(PlaybackLink.DrivesRun);
    }
}

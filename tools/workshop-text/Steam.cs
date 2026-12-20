using System.Diagnostics;
using Steamworks;

namespace WorkshopText;

/// <summary>What Steam holds for one item in one language. A language with no text of its own reads as the default one.</summary>
sealed record OnSteam(string Title, string Description);

/// <summary>The few Workshop calls the tool makes, through the Steam client that is signed in on this PC.</summary>
sealed class Steam : IDisposable
{
    static readonly AppId_t Game = new(2868840);

    public Steam()
    {
        // In place of a steam_appid.txt in the current folder.
        Environment.SetEnvironmentVariable("SteamAppId", Game.ToString());
        var result = SteamAPI.InitEx(out string error);
        if (result != ESteamAPIInitResult.k_ESteamAPIInitResult_OK) throw new InvalidOperationException($"Steam did not start: {result} {error}");
    }

    public void Dispose() => SteamAPI.Shutdown();

    public OnSteam Read(ulong item, string language)
    {
        var query = SteamUGC.CreateQueryUGCDetailsRequest([new PublishedFileId_t(item)], 1);
        try
        {
            Need(SteamUGC.SetLanguage(query, language), "SetLanguage");
            Need(SteamUGC.SetReturnLongDescription(query, true), "SetReturnLongDescription");
            Need(SteamUGC.SetAllowCachedResponse(query, 0), "SetAllowCachedResponse");
            var done = Wait<SteamUGCQueryCompleted_t>(SteamUGC.SendQueryUGCRequest(query));
            Ok(done.m_eResult, "the query");
            Need(SteamUGC.GetQueryUGCResult(query, 0, out var details), "GetQueryUGCResult");
            Ok(details.m_eResult, $"item {item}");
            Need(details.m_nPublishedFileId.m_PublishedFileId == item && details.m_nConsumerAppID == Game, "the item's ID and game");
            Need(details.m_ulSteamIDOwner == SteamUser.GetSteamID().m_SteamID, "being signed in as the item's owner");
            return new(ItemText.Normal(details.m_rgchTitle), ItemText.Normal(details.m_rgchDescription));
        }
        finally { SteamUGC.ReleaseQueryUGCRequest(query); }
    }

    /// <summary>Sets one language's title and description. Nothing else of the item is in the update.</summary>
    public void Write(ulong item, string language, string title, string description)
    {
        var update = SteamUGC.StartItemUpdate(Game, new PublishedFileId_t(item));
        // Without its language an update writes the English text, so a refusal here must stop it.
        Need(SteamUGC.SetItemUpdateLanguage(update, language), "SetItemUpdateLanguage");
        Need(SteamUGC.SetItemTitle(update, title), "SetItemTitle");
        Need(SteamUGC.SetItemDescription(update, description), "SetItemDescription");
        var done = Wait<SubmitItemUpdateResult_t>(SteamUGC.SubmitItemUpdate(update, null));
        Ok(done.m_eResult, "the update");
        if (done.m_bUserNeedsToAcceptWorkshopLegalAgreement) Console.WriteLine("Steam asks you to accept the Workshop agreement on its website.");
    }

    /// <summary>The item's pictures and videos after its main picture: what kind each is, and a video's YouTube ID.</summary>
    public List<(EItemPreviewType Kind, string Source)> Previews(ulong item)
    {
        var query = SteamUGC.CreateQueryUGCDetailsRequest([new PublishedFileId_t(item)], 1);
        try
        {
            Need(SteamUGC.SetReturnAdditionalPreviews(query, true), "SetReturnAdditionalPreviews");
            Need(SteamUGC.SetAllowCachedResponse(query, 0), "SetAllowCachedResponse");
            Ok(Wait<SteamUGCQueryCompleted_t>(SteamUGC.SendQueryUGCRequest(query)).m_eResult, "the query");
            var previews = new List<(EItemPreviewType, string)>();
            for (uint i = 0; i < SteamUGC.GetQueryUGCNumAdditionalPreviews(query, 0); i++)
            {
                Need(SteamUGC.GetQueryUGCAdditionalPreview(query, 0, i, out string source, 1024, out _, 1024, out var kind), "GetQueryUGCAdditionalPreview");
                previews.Add((kind, source));
            }
            return previews;
        }
        finally { SteamUGC.ReleaseQueryUGCRequest(query); }
    }

    /// <summary>Adds one YouTube video to the item's pictures. Nothing else of the item is in the update.</summary>
    public void AddVideo(ulong item, string youTubeId)
    {
        var update = SteamUGC.StartItemUpdate(Game, new PublishedFileId_t(item));
        Need(SteamUGC.AddItemPreviewVideo(update, youTubeId), "AddItemPreviewVideo");
        Ok(Wait<SubmitItemUpdateResult_t>(SteamUGC.SubmitItemUpdate(update, null)).m_eResult, "the update");
    }

    static T Wait<T>(SteamAPICall_t call) where T : struct
    {
        T? answer = null;
        bool failed = false;
        using var result = CallResult<T>.Create((value, ioFailure) => { answer = value; failed = ioFailure; });
        result.Set(call);
        for (var clock = Stopwatch.StartNew(); answer is null; Thread.Sleep(50))
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(60)) throw new TimeoutException($"Steam did not answer within a minute ({typeof(T).Name})");
            SteamAPI.RunCallbacks();
        }
        return failed ? throw new IOException($"Steam's answer was lost ({typeof(T).Name})") : answer.Value;
    }

    static void Need(bool ok, string what) { if (!ok) throw new InvalidOperationException($"Steam refused: {what}"); }
    static void Ok(EResult result, string what) { if (result != EResult.k_EResultOK) throw new InvalidOperationException($"Steam refused {what}: {result}"); }
}

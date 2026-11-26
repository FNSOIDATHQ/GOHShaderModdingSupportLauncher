using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using static GOHShaderModdingSupportLauncher.WorkshopPublishing.WorkshopReview;

namespace GOHShaderModdingSupportLauncher.WorkshopPublishing;

// Windows x64 flat API shipped with Gates of Hell (Steamworks 1.52, ISteamUGC015).
// Bind a versioned accessor before calling any methods that accept its interface pointer.
internal unsafe sealed class SteamWorkshopSession : IWorkshopAuthorSession
{
    private const uint App = 400750;
    private const ulong Invalid = ulong.MaxValue;
    private nint library, user, utils, ugc;
    private int pipe;
    private bool initialized;
    private readonly string game;
    public ulong Owner { get; private set; }
    public string? PersonaName { get; private set; }

    private SteamWorkshopSession(string game) => this.game = game;
    private nint Export(string name) => NativeLibrary.GetExport(library, "SteamAPI_" + name);
    private nint Interface(string name) => ((delegate* unmanaged[Cdecl]<nint>)Export(name))();

    internal static int CheckInstallation(string? game)
    {
        if (game is null || !FileManager.IsGameDirectory(game))
        {
            AppDiagnostics.Log("Usage: --check-workshop-author <installed game binaries/x64 directory>");
            return 2;
        }
        try
        {
            Environment.CurrentDirectory = game;
            using var session = Open(game);
            int count = session.Published(CancellationToken.None).Count;
            AppDiagnostics.Log($"Workshop author check passed. App ID {App}, logged on, {count} published items.");
            return 0;
        }
        catch (Exception ex) { AppDiagnostics.Log("Workshop author check: " + ex.Message); return 1; }
    }

    internal static SteamWorkshopSession Open(string game)
    {
        string appFile = Path.Combine(game, "steam_appid.txt");
        if (!FileManager.IsGameDirectory(game) || !DirectoryMatches(game) ||
            (File.Exists(appFile) && File.ReadAllText(appFile).Trim() != MainWindow.WorkshopAppId))
            throw Error("WP_Game");
        var session = new SteamWorkshopSession(game);
        try
        {
            string path = Path.Combine(game, "steam_api64.dll");
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            SteamLibrarySignature.Verify(path, file);
            session.library = NativeLibrary.Load(path,
                typeof(SteamWorkshopSession).Assembly, DllImportSearchPath.System32);
            session.initialized = ((delegate* unmanaged[Cdecl]<byte>)session.Export("Init"))() != 0;
            if (!session.initialized) throw Error("WP_Offline");
            session.utils = session.Interface("SteamUtils_v010");
            session.user = session.Interface("SteamUser_v021");
            session.ugc = session.Interface("SteamUGC_v015");
            if (session.utils == 0 || session.user == 0 || session.ugc == 0) throw Error("WP_Interface");
            ((delegate* unmanaged[Cdecl]<void>)session.Export("ManualDispatch_Init"))();
            session.pipe = ((delegate* unmanaged[Cdecl]<int>)session.Export("GetHSteamPipe"))();
            if (session.pipe == 0) throw Error("WP_Interface");
            session.Owner = session.CurrentOwner();
            session.PersonaName = session.ReadPersonaName();
            return session;
        }
        catch { session.Dispose(); throw; }
    }

    private static bool DirectoryMatches(string game) =>
        Path.TrimEndingDirectorySeparator(Environment.CurrentDirectory).Equals(
            Path.TrimEndingDirectorySeparator(game), StringComparison.OrdinalIgnoreCase);

    private string? ReadPersonaName()
    {
        if (!NativeLibrary.TryGetExport(library, "SteamAPI_SteamFriends_v017", out var accessor) ||
            !NativeLibrary.TryGetExport(library, "SteamAPI_ISteamFriends_GetPersonaName", out var getName)) return null;
        var friends = ((delegate* unmanaged[Cdecl]<nint>)accessor)();
        if (friends == 0) return null;
        return Marshal.PtrToStringUTF8(((delegate* unmanaged[Cdecl]<nint, nint>)getName)(friends));
    }

    private ulong CurrentOwner()
    {
        if (!DirectoryMatches(game) || ((delegate* unmanaged[Cdecl]<nint, uint>)Export("ISteamUtils_GetAppID"))(utils) != App)
            throw Error("WP_Game");
        if (((delegate* unmanaged[Cdecl]<nint, byte>)Export("ISteamUser_BLoggedOn"))(user) == 0)
            throw Error("WP_Offline");
        ulong id = ((delegate* unmanaged[Cdecl]<nint, ulong>)Export("ISteamUser_GetSteamID"))(user);
        if (id == 0) throw Error("WP_Offline");
        return id;
    }

    public void CheckOwner()
    {
        // Idle pump. Each publishing session has only one operation in flight; Wait reads its own call result.
        Pump<byte>(0, 0, out _);
        if (CurrentOwner() != Owner) throw Error("WP_AccountChanged");
    }

    // Fixed-size buffers and padding follow the SDK's Windows pack(8) declarations.
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct Details
    {
        public ulong Id;
        public int Result, Type;
        public uint Creator, Consumer;
        public fixed byte Title[129], Description[8000];
        public ulong Owner;
        public uint Created, Updated, Added;
        public int Visibility;
        public byte Banned, Accepted, TagsTruncated;
        public fixed byte Tags[1025];
        public ulong File, Preview;
        public fixed byte Name[260];
        public int FileSize, PreviewSize;
        public fixed byte Url[256];
        public uint Up, Down;
        public float Score;
        public uint Children;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct QueryResult
    {
        public ulong Handle;
        public int Result;
        public uint Returned, Total;
        public byte Cached;
        public fixed byte Cursor[256];
    }
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct CreateResult { public int Result; public ulong Id; public byte Agreement; }
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct SubmitResult { public int Result; public byte Agreement; public ulong Id; }
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct CallbackMessage { public int User, Id; public void* Data; public int Size; }
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct CallCompleted { public ulong Call; public int Callback; public uint Size; }

    internal static void CheckAbi()
    {
        Details item = default;
        if (sizeof(Details) != 9776 || (byte*)&item.Owner - (byte*)&item != 8160 ||
            item.Tags - (byte*)&item != 8187 || sizeof(QueryResult) != 280 ||
            sizeof(CreateResult) != 24 || sizeof(SubmitResult) != 16 || sizeof(TagArray) != 16 ||
            sizeof(CallbackMessage) != 24 || sizeof(CallCompleted) != 16)
            throw new PlatformNotSupportedException("Unexpected Steamworks 1.52 Windows x64 ABI.");
    }

    private T Wait<T>(ulong call, int callback, CancellationToken token, Action? progress = null) where T : unmanaged
    {
        if (call == 0) throw Error("WP_CallFailed");
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            token.ThrowIfCancellationRequested();
            bool complete = Pump<T>(call, callback, out var value);
            if (CurrentOwner() != Owner) throw Error("WP_AccountChanged");
            if (complete) return value;
            if (elapsed.Elapsed > (progress is null ? TimeSpan.FromMinutes(2) : TimeSpan.FromHours(12)))
                throw Error("WP_Unknown");
            progress?.Invoke();
            token.WaitHandle.WaitOne(200);
        }
    }

    private bool Pump<T>(ulong call, int callback, out T value) where T : unmanaged
    {
        ((delegate* unmanaged[Cdecl]<int, void>)Export("ManualDispatch_RunFrame"))(pipe);
        var next = (delegate* unmanaged[Cdecl]<int, CallbackMessage*, byte>)Export("ManualDispatch_GetNextCallback");
        var free = (delegate* unmanaged[Cdecl]<int, void>)Export("ManualDispatch_FreeLastCallback");
        var getResult = (delegate* unmanaged[Cdecl]<int, ulong, void*, int, int, byte*, byte>)Export("ManualDispatch_GetAPICallResult");
        CallbackMessage message;
        value = default;
        while (next(pipe, &message) != 0)
        {
            try
            {
                // SteamAPICallCompleted_t is 703. Steam owns the payload until FreeLastCallback.
                if (call == 0 || message.Id != 703 || message.Size != sizeof(CallCompleted) || message.Data == null) continue;
                var completed = *(CallCompleted*)message.Data;
                if (completed.Call != call) continue;
                T result = default;
                byte failed = 0;
                if (completed.Callback != callback || completed.Size != sizeof(T) ||
                    getResult(pipe, call, &result, sizeof(T), callback, &failed) == 0 || failed != 0) throw Error("WP_Unknown");
                value = result;
                return true;
            }
            finally { free(pipe); }
        }
        return false;
    }

    private static void CheckResult(int result)
    {
        if (result != 1) throw new SteamWorkshopRejected(result);
    }

    public List<WorkshopItem> Published(CancellationToken token)
    {
        var found = new Dictionary<ulong, WorkshopItem>();
        for (uint page = 1; ; page++)
        {
            token.ThrowIfCancellationRequested();
            CheckOwner();
            var query = (delegate* unmanaged[Cdecl]<nint, uint, int, int, int, uint, uint, uint, ulong>)
                Export("ISteamUGC_CreateQueryUserUGCRequest");
            ulong handle = query(ugc, (uint)Owner, 0, 0, 0, 0, App, page);
            var (items, total, returned) = ReadQuery(handle, token);
            foreach (var item in items) found[item.Id] = item;
            if (returned == 0 || (ulong)page * 50 >= total) break;
        }
        return found.Values.ToList();
    }

    public WorkshopItem VerifyItem(ulong id, CancellationToken token)
    {
        CheckOwner();
        var query = (delegate* unmanaged[Cdecl]<nint, ulong*, uint, ulong>)Export("ISteamUGC_CreateQueryUGCDetailsRequest");
        ulong requested = id;
        ulong handle = query(ugc, &requested, 1);
        return ReadQuery(handle, token).Items.SingleOrDefault(i => i.Id == id) ?? throw Error("WP_WrongItem");
    }

    private (List<WorkshopItem> Items, uint Total, uint Returned) ReadQuery(ulong handle, CancellationToken token)
    {
        if (handle == Invalid) throw Error("WP_CallFailed");
        try
        {
            if (((delegate* unmanaged[Cdecl]<nint, ulong, byte, byte>)Export("ISteamUGC_SetReturnLongDescription"))(ugc, handle, 1) == 0)
                throw Error("WP_CallFailed");
            ulong call = ((delegate* unmanaged[Cdecl]<nint, ulong, ulong>)Export("ISteamUGC_SendQueryUGCRequest"))(ugc, handle);
            var page = Wait<QueryResult>(call, 3401, token);
            CheckResult(page.Result);
            if (page.Handle != handle || page.Returned > 50) throw Error("WP_CallFailed");
            var items = new List<WorkshopItem>();
            var get = (delegate* unmanaged[Cdecl]<nint, ulong, uint, Details*, byte>)Export("ISteamUGC_GetQueryUGCResult");
            for (uint i = 0; i < page.Returned; i++)
            {
                Details data = default;
                if (get(ugc, handle, i, &data) == 0) throw Error("WP_CallFailed");
                if (data.Result != 1 || data.Type != 0 || data.Consumer != App || data.Owner != Owner || data.Id == 0) continue;
                items.Add(new(data.Id, data.Owner, ReadText(data.Title, 129), ReadText(data.Description, 8000),
                    ReadText(data.Tags, 1025), data.Visibility, data.Updated, data.Banned != 0));
            }
            return (items, page.Total, page.Returned);
        }
        finally { ((delegate* unmanaged[Cdecl]<nint, ulong, byte>)Export("ISteamUGC_ReleaseQueryUGCRequest"))(ugc, handle); }
    }

    private static string ReadText(byte* buffer, int length)
    {
        var bytes = new ReadOnlySpan<byte>(buffer, length);
        int nul = bytes.IndexOf((byte)0);
        return Encoding.UTF8.GetString(nul < 0 ? bytes : bytes[..nul]);
    }

    public (ulong Id, bool Agreement) Create(CancellationToken token)
    {
        CheckOwner();
        token.ThrowIfCancellationRequested();
        ulong call = ((delegate* unmanaged[Cdecl]<nint, uint, int, ulong>)Export("ISteamUGC_CreateItem"))(ugc, App, 0);
        var value = Wait<CreateResult>(call, 3403, token);
        CheckResult(value.Result);
        if (value.Id == 0 || value.Id == Invalid) throw Error("WP_Unknown");
        return (value.Id, value.Agreement != 0);
    }

    public bool Upload(WorkshopDraft draft, CancellationToken token, Action<int, ulong, ulong> progress)
    {
        CheckOwner();
        if (draft.Item == 0 || draft.Owner != Owner) throw Error("WP_WrongItem");
        ulong handle = ((delegate* unmanaged[Cdecl]<nint, uint, ulong, ulong>)Export("ISteamUGC_StartItemUpdate"))(ugc, App, draft.Item);
        if (handle == Invalid) throw Error("WP_CallFailed");
        var fields = draft.Fields;
        if (fields.HasFlag(WorkshopFields.Title)) SetText(handle, "SetItemTitle", draft.Title);
        if (fields.HasFlag(WorkshopFields.Description)) SetText(handle, "SetItemDescription", draft.Description);
        if (fields.HasFlag(WorkshopFields.Content)) SetText(handle, "SetItemContent", draft.Content);
        if (fields.HasFlag(WorkshopFields.Preview)) SetText(handle, "SetItemPreview", draft.Preview);
        if (fields.HasFlag(WorkshopFields.Tags)) SetTags(handle, draft.Tags);
        if (fields.HasFlag(WorkshopFields.Visibility) &&
            ((delegate* unmanaged[Cdecl]<nint, ulong, int, byte>)Export("ISteamUGC_SetItemVisibility"))(ugc, handle, draft.Visibility) == 0)
            throw Error("WP_CallFailed");
        token.ThrowIfCancellationRequested();
        CheckOwner();
        ulong call;
        fixed (byte* note = Utf8(draft.Note))
            call = ((delegate* unmanaged[Cdecl]<nint, ulong, byte*, ulong>)Export("ISteamUGC_SubmitItemUpdate"))(ugc, handle, note);
        var value = Wait<SubmitResult>(call, 3404, token, () =>
        {
            ulong done = 0, total = 0;
            int stage = ((delegate* unmanaged[Cdecl]<nint, ulong, ulong*, ulong*, int>)Export("ISteamUGC_GetItemUpdateProgress"))(
                ugc, handle, &done, &total);
            progress(stage, done, total);
        });
        if (value.Result != 1) throw new SteamWorkshopRejected(value.Result, value.Agreement != 0);
        if (value.Id != draft.Item) throw Error("WP_Unknown");
        return value.Agreement != 0;
    }

    private static byte[] Utf8(string text)
    {
        if (text.Contains('\0')) throw Error("WP_CallFailed");
        return Encoding.UTF8.GetBytes(text + '\0');
    }

    private void SetText(ulong handle, string setter, string text)
    {
        fixed (byte* utf8 = Utf8(text))
            if (((delegate* unmanaged[Cdecl]<nint, ulong, byte*, byte>)Export("ISteamUGC_" + setter))(ugc, handle, utf8) == 0)
                throw Error("WP_CallFailed");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TagArray { public nint* Strings; public int Count; }

    private void SetTags(ulong handle, string text)
    {
        string[] tags = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var pointers = new nint[tags.Length];
        try
        {
            for (int i = 0; i < tags.Length; i++) pointers[i] = Marshal.StringToCoTaskMemUTF8(tags[i]);
            fixed (nint* strings = pointers)
            {
                var array = new TagArray { Strings = strings, Count = pointers.Length };
                if (((delegate* unmanaged[Cdecl]<nint, ulong, TagArray*, byte>)Export("ISteamUGC_SetItemTags"))(ugc, handle, &array) == 0)
                    throw Error("WP_CallFailed");
            }
        }
        finally { foreach (var pointer in pointers) Marshal.FreeCoTaskMem(pointer); }
    }

    public void Dispose()
    {
        if (library == 0) return;
        if (initialized) ((delegate* unmanaged[Cdecl]<void>)Export("Shutdown"))();
        NativeLibrary.Free(library);
        library = 0;
    }
}

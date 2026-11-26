using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GOHShaderModdingSupportLauncher.WorkshopPublishing;

[Flags]
internal enum WorkshopFields { None = 0, Title = 1, Description = 2, Tags = 4, Visibility = 8, Content = 16, Preview = 32 }

internal sealed record WorkshopItem(ulong Id, ulong Owner, string Title, string Description, string Tags, int Visibility,
    uint Updated = 0, bool Banned = false)
{
    public override string ToString() => $"{Title} · {Id}";
}

internal sealed record WorkshopItemRow(WorkshopItem Item, string VisibilityText, string StatusText, string UpdatedText)
{
    internal static WorkshopItemRow From(WorkshopItem item, IEnumerable<WorkshopDraft> drafts)
    {
        string Text(string key) => LocalizedStrings.Instance.Get("WP_" + key);
        string visibility = item.Visibility switch
        { 0 => Text("Public"), 1 => Text("Friends"), 2 => Text("Private"), 3 => Text("Unlisted"), _ => "—" };
        var statuses = new List<string>();
        if (item.Banned) statuses.Add(Text("Banned"));
        if (drafts.Any(d => d.Agreement)) statuses.Add(Text("NeedsAgreement"));
        if (drafts.Any(d => d.Submitting)) statuses.Add(Text("NeedsVerification"));
        else if (drafts.Any(d => d.Fields != WorkshopFields.None || d.Note.Length != 0)) statuses.Add(Text("PendingChanges"));
        string updated = item.Updated == 0 ? "—" : DateTimeOffset.FromUnixTimeSeconds(item.Updated)
            .ToLocalTime().ToString("g", LocalizedStrings.Instance.Culture);
        return new(item, visibility, statuses.Count == 0 ? Text("PublishedItem") : string.Join(" · ", statuses), updated);
    }
}

internal sealed record WorkshopDraft
{
    internal const WorkshopFields NewFields = WorkshopFields.Title | WorkshopFields.Visibility | WorkshopFields.Content;
    public Guid Key { get; init; } = Guid.NewGuid();
    public long Revision { get; init; }
    public required string Game { get; init; }
    public ulong Owner { get; init; }
    public ulong Item { get; init; }
    public bool Creating { get; init; }
    public bool Submitting { get; init; }
    public bool Agreement { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LocalName { get; init; }
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public string Content { get; init; } = "";
    public string Preview { get; init; } = "";
    public string Tags { get; init; } = "";
    public int Visibility { get; init; } = 2;
    public string Note { get; init; } = "";
    public WorkshopFields Fields { get; init; } = NewFields;
    public DateTimeOffset? LastUploaded { get; init; }
    [JsonIgnore]
    public string DisplayName => !string.IsNullOrWhiteSpace(LocalName) ? LocalName :
        !string.IsNullOrWhiteSpace(Title) ? Title : $"{LocalizedStrings.Instance.Get("WP_Untitled")} · {Key.ToString("N")[..8]}";
    public override string ToString() => Item == 0 ? DisplayName : $"{DisplayName} · {Item}";

    // Only form inputs are transferable. The destination owns its identity and publication state.
    public WorkshopDraft WithContentFrom(WorkshopDraft source) => this with
    {
        Title = source.Title, Description = source.Description, Content = source.Content, Preview = source.Preview,
        Tags = source.Tags, Visibility = source.Visibility, Note = source.Note,
        Fields = Item == 0 ? NewFields : WorkshopFields.None
    };

    [JsonIgnore]
    public bool NeedsRecovery => Creating || Submitting || Agreement;

    [JsonIgnore]
    public WorkshopFields Changes => Item == 0 ? NewFields |
        (Description.Length > 0 ? WorkshopFields.Description : 0) |
        (Tags.Length > 0 ? WorkshopFields.Tags : 0) |
        (Preview.Length > 0 ? WorkshopFields.Preview : 0) : Fields;
}

[JsonSerializable(typeof(WorkshopDraft))]
internal partial class WorkshopJson : JsonSerializerContext { }

internal sealed class WorkshopDraftConflict(string messageKey = "WP_Stale") : IOException(LocalizedStrings.Instance.Get(messageKey));

internal sealed class WorkshopDraftStore(string directory, string conflictMessageKey = "WP_Stale")
{
    public List<WorkshopDraft> List(string game)
    {
        if (!Directory.Exists(directory)) return [];
        var result = new List<WorkshopDraft>();
        foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
        {
            try
            {
                var draft = Read(path);
                if (draft.Game.Equals(game, StringComparison.OrdinalIgnoreCase) &&
                    Path.GetFileNameWithoutExtension(path) == draft.Key.ToString("N")) result.Add(draft);
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or FileNotFoundException)
            { AppDiagnostics.Log("Skipping unreadable Workshop draft.", ex); }
        }
        return result.OrderBy(d => d.DisplayName, StringComparer.CurrentCultureIgnoreCase).ThenBy(d => d.Key).ToList();
    }

    private static WorkshopDraft Read(string path)
    {
        if (new FileInfo(path).Length > 1024 * 1024) throw new InvalidDataException("Workshop draft is too large.");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var draft = JsonSerializer.Deserialize(stream, WorkshopJson.Default.WorkshopDraft);
        if (draft is not { Game: not null, Title: not null, Description: not null, Tags: not null,
                Content: not null, Preview: not null, Note: not null, Visibility: >= 0 and <= 3 })
            throw new InvalidDataException("Invalid Workshop draft.");
        return draft;
    }

    internal FileStream Lock(Guid key)
    {
        Directory.CreateDirectory(directory);
        return new FileStream(Path.Combine(directory, key.ToString("N") + ".lock"), FileMode.OpenOrCreate, FileAccess.Write,
            FileShare.None, 1, FileOptions.DeleteOnClose);
    }

    public WorkshopDraft Save(WorkshopDraft draft)
    {
        using var writing = Lock(draft.Key);
        return SaveLocked(draft);
    }

    internal WorkshopDraft ImportLegacyRecovery(WorkshopDraft record)
    {
        string path = Path.Combine(directory, record.Key.ToString("N") + ".json");
        if (File.Exists(path)) return Read(path);
        using var writing = Lock(record.Key);
        return File.Exists(path) ? Read(path) : SaveLocked(record with { Revision = 0, LocalName = null });
    }

    public void Delete(WorkshopDraft draft)
    {
        using var writing = Lock(draft.Key);
        string path = Path.Combine(directory, draft.Key.ToString("N") + ".json");
        if (!File.Exists(path)) return;
        if (Read(path) != draft) throw new WorkshopDraftConflict(conflictMessageKey);
        File.Delete(path);
    }

    internal WorkshopDraft SaveLocked(WorkshopDraft draft)
    {
        string path = Path.Combine(directory, draft.Key.ToString("N") + ".json");
        if ((File.Exists(path) ? Read(path).Revision : 0) != draft.Revision)
            throw new WorkshopDraftConflict(conflictMessageKey);
        var saved = draft with { Revision = checked(draft.Revision + 1) };
        string json = JsonSerializer.Serialize(saved, WorkshopJson.Default.WorkshopDraft);
        if (Encoding.UTF8.GetByteCount(json) > 1024 * 1024) throw new InvalidDataException("Workshop draft is too large.");
        FileManager.WriteTextAtomically(path, json, overwrite: true);
        return saved;
    }
}

internal sealed record WorkshopReview(long Bytes, int Files, string[] Restricted)
{
    internal static ModMetadataReader.Metadata ReadMetadata(string directory)
    {
        var info = new FileInfo(Path.Combine(directory, "mod.info"));
        if (!info.Exists || info.Length > 1024 * 1024 || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException(LocalizedStrings.Instance.Get("WP_ModInfo"));
        var data = ModMetadataReader.Parse(ModMetadataReader.Decode(File.ReadAllBytes(info.FullName)), readDescription: true);
        if (!data.Valid) throw new InvalidDataException(LocalizedStrings.Instance.Get("WP_ModInfo"));
        return data;
    }

    internal static WorkshopReview Inspect(WorkshopDraft draft, CancellationToken token)
    {
        var fields = draft.Changes;
        if (fields == WorkshopFields.None) throw Error("WP_NoFields");
        if (fields.HasFlag(WorkshopFields.Title) && (string.IsNullOrWhiteSpace(draft.Title) || Encoding.UTF8.GetByteCount(draft.Title) > 128))
            throw Error("WP_InvalidTitle");
        if (fields.HasFlag(WorkshopFields.Description) && Encoding.UTF8.GetByteCount(draft.Description) >= 8000)
            throw Error("WP_InvalidDescription");
        if (fields.HasFlag(WorkshopFields.Preview) && (!Path.IsPathFullyQualified(draft.Preview) ||
            new FileInfo(draft.Preview) is not { Exists: true, Length: >= 16 and < 1048576 }))
            throw Error("WP_InvalidPreview");
        if (!fields.HasFlag(WorkshopFields.Content)) return new(0, 0, []);
        if (!Path.IsPathFullyQualified(draft.Content)) throw Error("WP_ModInfo");
        ReadMetadata(draft.Content);
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new(draft.Content));
        long bytes = 0;
        int files = 0;
        var restricted = new List<string>();
        while (pending.TryPop(out var folder))
        {
            token.ThrowIfCancellationRequested();
            if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw Error("WP_LinkPath");
            foreach (var entry in folder.EnumerateFileSystemInfos())
            {
                token.ThrowIfCancellationRequested();
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw Error("WP_LinkPath");
                if (entry is DirectoryInfo sub) { pending.Push(sub); continue; }
                files++;
                bytes = checked(bytes + ((FileInfo)entry).Length);
                if (restricted.Count < 8 && entry.Extension.ToLowerInvariant() is ".exe" or ".dll" or ".bat")
                    restricted.Add(Path.GetRelativePath(draft.Content, entry.FullName));
            }
        }
        return new(bytes, files, restricted.ToArray());
    }

    internal static InvalidOperationException Error(string key) => new(LocalizedStrings.Instance.Get(key));
}

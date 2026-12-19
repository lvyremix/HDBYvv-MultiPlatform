namespace HDBYvv.Windows.Models;

public sealed record LiveCategory(
    string Id,
    string Name,
    string Platform,
    string Param);

public sealed record LiveRoom(
    string Platform,
    string RoomId,
    string WebId,
    string Url,
    string Title,
    string Anchor,
    string Cover,
    string Viewers,
    string Category);

public sealed record StreamVariant(
    string Id,
    string Label,
    string Format, // "hls" or "flv"
    string Url);

public sealed record ResolvedRoom(
    LiveRoom Room,
    string InternalRoomId,
    bool IsLive,
    string PlayUrl,
    string Format,
    List<StreamVariant> Variants,
    string DanmakuRoomId,
    string Referer,
    string Cookie,
    string? Error = null);

public sealed record DanmakuMessage(
    string Id,
    string Type, // "chat", "status", "viewers"
    string User,
    string Text,
    int? Level = null,
    string? Color = null,
    long TimestampMs = 0);

public sealed record DanmakuPollResult(
    List<DanmakuMessage> Messages,
    string Cursor,
    string InternalExt,
    int FetchIntervalMs,
    string? Viewers = null,
    string? Status = null);

public sealed class AppSettings
{
    public bool DanmuEnabled { get; set; } = true;
    public int DanmuFontSize { get; set; } = 22;
    public int DanmuSpeedSeconds { get; set; } = 9;
    public double DanmuOpacity { get; set; } = 0.92;
    public int DanmuMaxLines { get; set; } = 8;
    public string DanmuStrokeColor { get; set; } = "#000000";
    public double DanmuStrokeWidth { get; set; } = 1.5;
    public bool DanmuForceWhite { get; set; } = false;
    public string DouyinCookie { get; set; } = "";
    public bool EnableAliDoh { get; set; } = true;
    public string CustomIptvUrl { get; set; } = "";
    public string PreferFormat { get; set; } = "hls";
}

public sealed class AppDataStore
{
    public AppSettings Settings { get; set; } = new();
    public List<LiveRoom> Favorites { get; set; } = new();
    public List<LiveRoom> History { get; set; } = new();
}

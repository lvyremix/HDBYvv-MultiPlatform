using System.Text.RegularExpressions;
using HDBYvv.Windows.Core;
using HDBYvv.Windows.Models;

namespace HDBYvv.Windows.Platforms;

public sealed class IptvProvider
{
    private static readonly Regex GroupRegex = new("group-title=\"([^\"]*)\"", RegexOptions.Compiled);
    private static readonly Regex LogoRegex = new("tvg-logo=\"([^\"]*)\"", RegexOptions.Compiled);

    public async Task<List<LiveRoom>> LoadPlaylistAsync(string playlistUrl, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(playlistUrl))
            return [];

        string text = await SmartDnsHttp.DirectClient.GetStringAsync(playlistUrl.Trim(), ct).ConfigureAwait(false);
        return ParseM3u(text);
    }

    public static List<LiveRoom> ParseM3u(string m3uContent)
    {
        var rooms = new List<LiveRoom>();
        var lines = m3uContent.Replace("\r\n", "\n").Split('\n');
        string? pendingTitle = null;
        string pendingGroup = "IPTV";
        string pendingLogo = "";

        foreach (var raw in lines)
        {
            string line = raw.Trim();
            if (string.IsNullOrEmpty(line)) continue;

            if (line.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase))
            {
                int comma = line.LastIndexOf(',');
                pendingTitle = comma >= 0 ? line[(comma + 1)..].Trim() : "未命名频道";
                var gm = GroupRegex.Match(line);
                pendingGroup = gm.Success ? gm.Groups[1].Value : "IPTV";
                var lm = LogoRegex.Match(line);
                pendingLogo = lm.Success ? lm.Groups[1].Value : "";
            }
            else if (!line.StartsWith('#'))
            {
                string title = string.IsNullOrWhiteSpace(pendingTitle) ? line : pendingTitle!;
                string id = Math.Abs(line.GetHashCode()).ToString();
                rooms.Add(new LiveRoom("iptv", id, id, line, title, pendingGroup, pendingLogo, "LIVE", pendingGroup));
                pendingTitle = null;
                pendingLogo = "";
            }
        }
        return rooms;
    }

    public static ResolvedRoom OpenDirect(string url, string title = "IPTV 频道")
    {
        string fmt = url.Contains(".flv", StringComparison.OrdinalIgnoreCase) ? "flv" : "hls";
        var room = new LiveRoom("iptv", url, url, url, title, "IPTV", "", "LIVE", "IPTV");
        return new ResolvedRoom(room, url, true, url, fmt, [new StreamVariant("direct", $"直连 ({fmt.ToUpperInvariant()})", fmt, url)], "", "", "");
    }
}

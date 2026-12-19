import com.hdbyvv.fix.DouyinFixHelper;

import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.net.HttpURLConnection;
import java.net.Inet4Address;
import java.net.InetAddress;
import java.net.URL;
import java.net.URLEncoder;
import java.nio.charset.StandardCharsets;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.regex.Matcher;
import java.util.regex.Pattern;
import java.util.zip.GZIPOutputStream;

public class DouyinFixLiveTest {
    private static long[] readVarint(byte[] b, int p) {
        long res = 0;
        int shift = 0;
        while (true) {
            int v = b[p++] & 0xFF;
            res |= (long) (v & 0x7F) << shift;
            if ((v & 0x80) == 0) {
                return new long[]{res, p};
            }
            shift += 7;
        }
    }

    private static int skipField(byte[] b, int p, int wt) {
        if (wt == 0) {
            return (int) readVarint(b, p)[1];
        } else if (wt == 1) {
            return p + 8;
        } else if (wt == 2) {
            long[] lv = readVarint(b, p);
            return (int) (lv[1] + lv[0]);
        } else if (wt == 5) {
            return p + 4;
        }
        throw new IllegalStateException("Bad wire type: " + wt);
    }

    private static byte[] readAll(InputStream in) throws Exception {
        ByteArrayOutputStream out = new ByteArrayOutputStream();
        byte[] buf = new byte[4096];
        int n;
        while ((n = in.read(buf)) != -1) {
            out.write(buf, 0, n);
        }
        return out.toByteArray();
    }

    public static void main(String[] args) throws Exception {
        // 1. DNS test
        List<InetAddress> addrs = DouyinFixHelper.resolveDns("live.douyin.com");
        if (addrs.isEmpty() || !(addrs.get(0) instanceof Inet4Address)) {
            throw new AssertionError("Expected IPv4-first DNS result, got: " + addrs);
        }
        System.out.println("[PASS] resolveDns(live.douyin.com) -> " + addrs.get(0).getHostAddress() + " (count=" + addrs.size() + ")");

        // 2. Gzip helper test
        ByteArrayOutputStream gzOut = new ByteArrayOutputStream();
        GZIPOutputStream gzos = new GZIPOutputStream(gzOut);
        gzos.write("hello-douyin".getBytes(StandardCharsets.UTF_8));
        gzos.close();
        byte[] unzipped = DouyinFixHelper.decompressIfGzip(gzOut.toByteArray());
        if (!"hello-douyin".equals(new String(unzipped, StandardCharsets.UTF_8))) {
            throw new AssertionError("Gzip decompression mismatch");
        }
        System.out.println("[PASS] decompressIfGzip");

        // 3. Fresh ttwid cookie test
        String freshCookie = DouyinFixHelper.ensureCookie("");
        if (!freshCookie.contains("ttwid=") || freshCookie.contains("-iarZDVk8_0yxzazJgJFLbFWyhMwSSenzGlHKjVJK7g")) {
            throw new AssertionError("Expected fresh ttwid, got: " + freshCookie);
        }
        System.out.println("[PASS] ensureCookie -> " + freshCookie.substring(0, Math.min(48, freshCookie.length())) + "...");

        // 4. Patch URL & headers test
        String rawUrl = "https://live.douyin.com/webcast/im/fetch/?room_id=123&need_persist_msg_count=15&fetch_rule=1&browser_platform=Android&browser_name=Netscape";
        String patchedUrl = DouyinFixHelper.patchImFetchUrl(rawUrl);
        if (!patchedUrl.contains("fetch_rule=2") || !patchedUrl.contains("browser_platform=Win32") || !patchedUrl.contains("browser_name=Mozilla") || !patchedUrl.contains("need_persist_msg_count=20")) {
            throw new AssertionError("patchImFetchUrl failed: " + patchedUrl);
        }
        Map<String, String> headers = new HashMap<String, String>();
        Map<String, String> extras = new HashMap<String, String>();
        extras.put("referer", "https://live.douyin.com/123456");
        extras.put("cookie", "");
        DouyinFixHelper.enrichImHeaders(headers, extras);
        if (!"https://live.douyin.com/123456".equals(headers.get("Referer")) || !headers.get("Cookie").contains("ttwid=")) {
            throw new AssertionError("enrichImHeaders failed: " + headers);
        }
        System.out.println("[PASS] patchImFetchUrl & enrichImHeaders");

        // 5. Live Douyin partition room discovery + 3-round im/fetch polling
        String partUrl = "https://live.douyin.com/webcast/web/partition/detail/room/v2/?aid=6383&app_name=douyin_web&live_id=1&count=15&offset=0&partition=720&partition_type=1&a_bogus=";
        HttpURLConnection c1 = (HttpURLConnection) new URL(partUrl).openConnection();
        c1.setConnectTimeout(8000);
        c1.setReadTimeout(8000);
        c1.setRequestProperty("User-Agent", "Mozilla/5.0 (Windows NT 6.1; WOW64) AppleWebKit/535.1 (KHTML, like Gecko) Chrome/14.0.835.163 Safari/535.1");
        c1.setRequestProperty("Cookie", freshCookie);
        String partJson = new String(readAll(c1.getInputStream()), StandardCharsets.UTF_8);
        c1.disconnect();

        Matcher m = Pattern.compile("\"id_str\"\\s*:\\s*\"(\\d{19})\"").matcher(partJson);
        String roomId = null;
        if (m.find()) {
            roomId = m.group(1);
        }
        if (roomId == null) {
            throw new AssertionError("No 19-digit roomId found in partition response");
        }
        System.out.println("[INFO] Testing live roomId=" + roomId);

        String cursor = "";
        String internalExt = "";
        int totalChats = 0;
        for (int round = 0; round < 3; round++) {
            String imUrl = DouyinFixHelper.patchImFetchUrl(
                    "https://live.douyin.com/webcast/im/fetch/?room_id=" + roomId
                            + "&identity=audience&need_persist_msg_count=15&version_code=180800&last_rtt=100"
                            + "&live_id=1&aid=6383&fetch_rule=1&cursor=" + URLEncoder.encode(cursor, "UTF-8")
                            + "&internal_ext=" + URLEncoder.encode(internalExt, "UTF-8")
                            + "&resp_content_type=protobuf&did_rule=3&app_name=douyin_web&endpoint=live_pc"
                            + "&support_wrds=1&user_unique_id=7350000000000000000&device_platform=web"
                            + "&cookie_enabled=true&browser_language=zh-CN&browser_platform=Android"
                            + "&browser_name=Netscape&browser_version=5.0&browser_online=true&tz_name=Asia/Shanghai"
            );
            HttpURLConnection c2 = (HttpURLConnection) new URL(imUrl).openConnection();
            c2.setConnectTimeout(10000);
            c2.setReadTimeout(10000);
            c2.setRequestProperty("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36 Edg/126.0.0.0");
            c2.setRequestProperty("Accept", "application/x-protobuf,*/*");
            c2.setRequestProperty("Origin", "https://live.douyin.com");
            c2.setRequestProperty("Referer", headers.get("Referer"));
            c2.setRequestProperty("Cookie", headers.get("Cookie"));
            int status = c2.getResponseCode();
            byte[] body = DouyinFixHelper.decompressIfGzip(readAll(c2.getInputStream()));
            c2.disconnect();
            if (status != 200 || body.length < 200) {
                throw new AssertionError("Round " + round + " failed: status=" + status + " len=" + body.length);
            }

            int p = 0;
            int roundChats = 0;
            while (p < body.length) {
                long[] tv = readVarint(body, p);
                int fn = (int) (tv[0] >> 3);
                int wt = (int) (tv[0] & 7);
                p = (int) tv[1];
                if (wt == 2) {
                    long[] lv = readVarint(body, p);
                    int len = (int) lv[0];
                    int start = (int) lv[1];
                    p = start + len;
                    if (fn == 1) {
                        int mp = start;
                        while (mp < p) {
                            long[] mtv = readVarint(body, mp);
                            int mfn = (int) (mtv[0] >> 3);
                            int mwt = (int) (mtv[0] & 7);
                            mp = (int) mtv[1];
                            if (mfn == 1 && mwt == 2) {
                                long[] mlv = readVarint(body, mp);
                                String method = new String(body, (int) mlv[1], (int) mlv[0], StandardCharsets.UTF_8);
                                mp = (int) (mlv[1] + mlv[0]);
                                if (method.contains("ChatMessage")) {
                                    roundChats++;
                                }
                            } else {
                                mp = skipField(body, mp, mwt);
                            }
                        }
                    } else if (fn == 2) {
                        cursor = new String(body, start, len, StandardCharsets.UTF_8);
                    } else if (fn == 5) {
                        internalExt = new String(body, start, len, StandardCharsets.UTF_8);
                    }
                } else {
                    p = skipField(body, p, wt);
                }
            }
            totalChats += roundChats;
            System.out.println("[PASS] Round " + round + ": status=" + status + " bytes=" + body.length + " chats=" + roundChats);
            Thread.sleep(900);
        }
        if (totalChats <= 0) {
            throw new AssertionError("Expected >0 decoded chat messages across 3 rounds");
        }
        System.out.println("[SUCCESS] Total live Douyin chat messages decoded: " + totalChats);
    }
}

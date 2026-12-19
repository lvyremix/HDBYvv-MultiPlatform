package com.hdbyvv.fix;

import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.Inet4Address;
import java.net.InetAddress;
import java.net.URL;
import java.net.URLEncoder;
import java.net.UnknownHostException;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Collections;
import java.util.Comparator;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.ConcurrentHashMap;
import java.util.regex.Matcher;
import java.util.regex.Pattern;
import java.util.zip.GZIPInputStream;

public final class DouyinFixHelper {
    private static final String EXPIRED_TTWID_MARKER = "-iarZDVk8_0yxzazJgJFLbFWyhMwSSenzGlHKjVJK7g";
    private static final String FALLBACK_COOKIE =
            "ttwid=1%7C-iarZDVk8_0yxzazJgJFLbFWyhMwSSenzGlHKjVJK7g%7C1768782434%7C162a803f2ac74f85289a0ec03c550384a62984695dea90c4e45de55145992bc6";
    private static final String DEFAULT_REFERER = "https://live.douyin.com/";
    private static final String DESKTOP_UA =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36 Edg/126.0.0.0";
    private static final String AC_NONCE_SUFFIX = "; __ac_nonce=067000000000000000001";
    private static final long DNS_CACHE_TTL_MS = 5L * 60L * 1000L;
    private static final long COOKIE_CACHE_TTL_MS = 30L * 60L * 1000L;
    private static final Pattern IPV4_JSON_PATTERN =
            Pattern.compile("\"data\"\\s*:\\s*\"(\\d{1,3}\\.\\d{1,3}\\.\\d{1,3}\\.\\d{1,3})\"");
    private static final Pattern TTWID_PATTERN = Pattern.compile("(ttwid=[^;\\s]+)");

    private static final ConcurrentHashMap<String, CacheEntry<List<InetAddress>>> DNS_CACHE =
            new ConcurrentHashMap<String, CacheEntry<List<InetAddress>>>();

    private static final Object COOKIE_LOCK = new Object();
    private static volatile String cachedCookie = null;
    private static volatile long cachedCookieExpiresAt = 0L;

    private DouyinFixHelper() {
    }

    private static final class CacheEntry<T> {
        final T value;
        final long expiresAt;

        CacheEntry(T value, long expiresAt) {
            this.value = value;
            this.expiresAt = expiresAt;
        }
    }

    public static boolean isFakeIp(InetAddress addr) {
        if (addr == null) {
            return false;
        }
        byte[] raw = addr.getAddress();
        if (raw.length != 4) {
            return false;
        }
        int b0 = raw[0] & 0xFF;
        int b1 = raw[1] & 0xFF;
        return b0 == 198 && (b1 & 0xFE) == 18;
    }

    private static boolean hasSystemProxyConfigured() {
        String httpHost = System.getProperty("http.proxyHost");
        String httpsHost = System.getProperty("https.proxyHost");
        String socksHost = System.getProperty("socksProxyHost");
        return isNotBlank(httpHost) || isNotBlank(httpsHost) || isNotBlank(socksHost);
    }

    private static boolean isUsableAddress(InetAddress addr) {
        return addr != null
                && !addr.isAnyLocalAddress()
                && !addr.isLoopbackAddress()
                && !addr.isLinkLocalAddress()
                && !addr.isMulticastAddress();
    }

    private static List<InetAddress> sortIpv4First(List<InetAddress> list) {
        List<InetAddress> copy = new ArrayList<InetAddress>(list);
        Collections.sort(copy, new Comparator<InetAddress>() {
            @Override
            public int compare(InetAddress a, InetAddress b) {
                boolean a4 = a instanceof Inet4Address;
                boolean b4 = b instanceof Inet4Address;
                if (a4 == b4) {
                    return 0;
                }
                return a4 ? -1 : 1;
            }
        });
        return copy;
    }

    public static List<InetAddress> resolveDns(String host) throws UnknownHostException {
        if (host == null || host.trim().isEmpty()) {
            throw new UnknownHostException("Empty host");
        }
        String cleanHost = host.trim();
        long now = System.currentTimeMillis();
        boolean hasProxy = hasSystemProxyConfigured();

        List<InetAddress> sysList = new ArrayList<InetAddress>();
        UnknownHostException sysErr = null;
        try {
            InetAddress[] arr = InetAddress.getAllByName(cleanHost);
            if (arr != null) {
                for (InetAddress a : arr) {
                    if (isUsableAddress(a)) {
                        sysList.add(a);
                    }
                }
            }
        } catch (UnknownHostException e) {
            sysErr = e;
        }

        boolean allFakeIp = !sysList.isEmpty();
        for (InetAddress a : sysList) {
            if (!isFakeIp(a)) {
                allFakeIp = false;
                break;
            }
        }

        if (!sysList.isEmpty() && (!allFakeIp || hasProxy)) {
            return sortIpv4First(sysList);
        }

        CacheEntry<List<InetAddress>> cached = DNS_CACHE.get(cleanHost);
        if (cached != null && cached.expiresAt > now && cached.value != null && !cached.value.isEmpty()) {
            return sortIpv4First(cached.value);
        }

        List<InetAddress> dohResult = queryPublicChineseDns(cleanHost);
        if (!dohResult.isEmpty()) {
            List<InetAddress> sorted = sortIpv4First(dohResult);
            DNS_CACHE.put(cleanHost, new CacheEntry<List<InetAddress>>(sorted, now + DNS_CACHE_TTL_MS));
            return sorted;
        }

        if (!sysList.isEmpty()) {
            return sortIpv4First(sysList);
        }
        if (sysErr != null) {
            throw sysErr;
        }
        throw new UnknownHostException("Unable to resolve host: " + cleanHost);
    }

    private static List<InetAddress> queryPublicChineseDns(String host) {
        Set<InetAddress> found = new LinkedHashSet<InetAddress>();
        try {
            String encoded = URLEncoder.encode(host, "UTF-8");
            String[] dohUrls = new String[]{
                    "https://223.5.5.5/resolve?name=" + encoded + "&type=1",
                    "https://223.6.6.6/resolve?name=" + encoded + "&type=1"
            };
            for (String urlStr : dohUrls) {
                try {
                    String json = httpGetText(urlStr, 2500);
                    if (json != null) {
                        Matcher m = IPV4_JSON_PATTERN.matcher(json);
                        while (m.find()) {
                            addIpv4(found, m.group(1));
                        }
                        if (!found.isEmpty()) {
                            return new ArrayList<InetAddress>(found);
                        }
                    }
                } catch (Throwable ignored) {
                }
            }
            try {
                String body = httpGetText("http://119.29.29.29/d?dn=" + encoded, 2500);
                if (body != null) {
                    String[] parts = body.trim().split(";");
                    for (String part : parts) {
                        addIpv4(found, part.trim());
                    }
                }
            } catch (Throwable ignored) {
            }
        } catch (Throwable ignored) {
        }
        return new ArrayList<InetAddress>(found);
    }

    private static void addIpv4(Set<InetAddress> target, String ip) {
        if (ip == null || ip.isEmpty()) {
            return;
        }
        String[] octets = ip.split("\\.");
        if (octets.length != 4) {
            return;
        }
        try {
            byte[] bytes = new byte[4];
            for (int i = 0; i < 4; i++) {
                int v = Integer.parseInt(octets[i]);
                if (v < 0 || v > 255) {
                    return;
                }
                bytes[i] = (byte) v;
            }
            InetAddress addr = InetAddress.getByAddress(bytes);
            if (isUsableAddress(addr) && !isFakeIp(addr)) {
                target.add(addr);
            }
        } catch (Throwable ignored) {
        }
    }

    private static String httpGetText(String urlStr, int timeoutMs) throws IOException {
        HttpURLConnection conn = null;
        try {
            URL url = new URL(urlStr);
            conn = (HttpURLConnection) url.openConnection();
            conn.setConnectTimeout(timeoutMs);
            conn.setReadTimeout(timeoutMs);
            conn.setRequestMethod("GET");
            conn.setRequestProperty("Accept", "application/json,text/plain,*/*");
            conn.setRequestProperty("User-Agent", DESKTOP_UA);
            int code = conn.getResponseCode();
            if (code < 200 || code >= 300) {
                return null;
            }
            InputStream in = conn.getInputStream();
            byte[] data = readAllBytes(in);
            return new String(data, StandardCharsets.UTF_8);
        } finally {
            if (conn != null) {
                conn.disconnect();
            }
        }
    }

    public static String ensureCookie(String rawCookie) {
        if (isNotBlank(rawCookie) && !rawCookie.contains(EXPIRED_TTWID_MARKER)) {
            return rawCookie;
        }
        long now = System.currentTimeMillis();
        String existing = cachedCookie;
        if (existing != null && cachedCookieExpiresAt > now) {
            return existing;
        }
        synchronized (COOKIE_LOCK) {
            now = System.currentTimeMillis();
            if (cachedCookie != null && cachedCookieExpiresAt > now) {
                return cachedCookie;
            }
            String fetched = fetchFreshTtwid();
            if (isNotBlank(fetched)) {
                String full = fetched.contains("__ac_nonce=") ? fetched : fetched + AC_NONCE_SUFFIX;
                cachedCookie = full;
                cachedCookieExpiresAt = now + COOKIE_CACHE_TTL_MS;
                return full;
            }
            return FALLBACK_COOKIE;
        }
    }

    private static String fetchFreshTtwid() {
        String fromHome = fetchTtwidFromDouyinHome();
        if (isNotBlank(fromHome)) {
            return fromHome;
        }
        return fetchTtwidFromUnionRegister();
    }

    private static String fetchTtwidFromDouyinHome() {
        HttpURLConnection conn = null;
        try {
            URL url = new URL("https://live.douyin.com/");
            conn = (HttpURLConnection) url.openConnection();
            conn.setInstanceFollowRedirects(false);
            conn.setConnectTimeout(4000);
            conn.setReadTimeout(4000);
            conn.setRequestMethod("GET");
            conn.setRequestProperty("User-Agent", DESKTOP_UA);
            conn.setRequestProperty("Accept", "text/html,application/xhtml+xml,*/*");
            conn.getResponseCode();
            return extractTtwidFromHeaders(conn);
        } catch (Throwable ignored) {
            return null;
        } finally {
            if (conn != null) {
                conn.disconnect();
            }
        }
    }

    private static String fetchTtwidFromUnionRegister() {
        HttpURLConnection conn = null;
        try {
            URL url = new URL("https://ttwid.bytedance.com/ttwid/union/register/");
            conn = (HttpURLConnection) url.openConnection();
            conn.setConnectTimeout(4000);
            conn.setReadTimeout(4000);
            conn.setRequestMethod("POST");
            conn.setDoOutput(true);
            conn.setRequestProperty("Content-Type", "application/json");
            conn.setRequestProperty("User-Agent", DESKTOP_UA);
            byte[] payload =
                    "{\"region\":\"cn\",\"aid\":1768,\"needFid\":false,\"service\":\"www.ixigua.com\",\"migrate_info\":{\"ticket\":\"\",\"source\":\"node\"},\"cbUrlProtocol\":\"https\",\"union\":true}"
                            .getBytes(StandardCharsets.UTF_8);
            OutputStream os = conn.getOutputStream();
            os.write(payload);
            os.flush();
            os.close();
            conn.getResponseCode();
            return extractTtwidFromHeaders(conn);
        } catch (Throwable ignored) {
            return null;
        } finally {
            if (conn != null) {
                conn.disconnect();
            }
        }
    }

    private static String extractTtwidFromHeaders(HttpURLConnection conn) {
        Map<String, List<String>> headers = conn.getHeaderFields();
        if (headers == null) {
            return null;
        }
        for (Map.Entry<String, List<String>> entry : headers.entrySet()) {
            String key = entry.getKey();
            if (key != null && key.equalsIgnoreCase("Set-Cookie") && entry.getValue() != null) {
                for (String value : entry.getValue()) {
                    if (value != null) {
                        Matcher m = TTWID_PATTERN.matcher(value);
                        if (m.find()) {
                            return m.group(1);
                        }
                    }
                }
            }
        }
        return null;
    }

    public static String patchImFetchUrl(String url) {
        if (url == null || url.isEmpty()) {
            return url;
        }
        String patched = url;
        patched = patched.replace("fetch_rule=1", "fetch_rule=2");
        patched = patched.replace("need_persist_msg_count=15", "need_persist_msg_count=20");
        patched = patched.replace("browser_platform=Android", "browser_platform=Win32");
        patched = patched.replace("browser_name=Netscape", "browser_name=Mozilla");
        return patched;
    }

    public static void enrichImHeaders(Map<String, String> headers, Map<String, String> extras) {
        if (headers == null) {
            return;
        }
        String referer = null;
        String cookie = null;
        if (extras != null) {
            referer = extras.get("referer");
            cookie = extras.get("cookie");
        }
        if (isNotBlank(referer)) {
            headers.put("Referer", referer.trim());
        } else {
            headers.put("Referer", DEFAULT_REFERER);
        }
        headers.put("Cookie", ensureCookie(cookie));
    }

    public static byte[] decompressIfGzip(byte[] data) {
        if (data == null || data.length < 2) {
            return data;
        }
        if ((data[0] & 0xFF) == 0x1F && (data[1] & 0xFF) == 0x8B) {
            try {
                GZIPInputStream gis = new GZIPInputStream(new ByteArrayInputStream(data));
                try {
                    return readAllBytes(gis);
                } finally {
                    gis.close();
                }
            } catch (Throwable ignored) {
                return data;
            }
        }
        return data;
    }

    private static byte[] readAllBytes(InputStream in) throws IOException {
        ByteArrayOutputStream out = new ByteArrayOutputStream();
        byte[] buf = new byte[4096];
        int n;
        while ((n = in.read(buf)) != -1) {
            out.write(buf, 0, n);
        }
        return out.toByteArray();
    }

    private static boolean isNotBlank(String s) {
        return s != null && !s.trim().isEmpty();
    }
}

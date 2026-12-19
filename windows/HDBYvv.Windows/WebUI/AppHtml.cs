namespace HDBYvv.Windows.WebUI;

public static class AppHtml
{
    public const string Html = """
<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="UTF-8" />
<meta name="viewport" content="width=device-width,initial-scale=1" />
<title>HDBYvv Windows · v1.0.4-fix1 (抖音弹幕修复版)</title>
<style>
  :root {
    --bg: #0c0f16;
    --panel: rgba(21, 27, 38, 0.88);
    --panel-2: #1a2232;
    --border: rgba(255,255,255,0.08);
    --accent: #3b82f6;
    --accent-2: #06b6d4;
    --text: #eef2f8;
    --muted: #90a0ba;
    --danger: #ef4444;
    --ok: #22c55e;
  }
  * { box-sizing: border-box; margin: 0; padding: 0; }
  body {
    font-family: "Segoe UI", "Microsoft YaHei UI", system-ui, sans-serif;
    background: radial-gradient(circle at top left, #17233a 0%, var(--bg) 52%);
    color: var(--text);
    height: 100vh;
    overflow: hidden;
    display: flex;
  }
  .sidebar {
    width: 196px;
    background: var(--panel);
    border-right: 1px solid var(--border);
    display: flex;
    flex-direction: column;
    padding: 16px 12px;
    gap: 6px;
    backdrop-filter: blur(12px);
  }
  .brand {
    display: flex; align-items: center; gap: 10px; padding: 4px 8px 16px;
    border-bottom: 1px solid var(--border); margin-bottom: 8px;
  }
  .brand-badge {
    width: 34px; height: 34px; border-radius: 10px;
    background: linear-gradient(135deg, var(--accent), var(--accent-2));
    display: grid; place-items: center; font-weight: 800; font-size: 14px;
  }
  .brand h1 { font-size: 15px; font-weight: 700; }
  .brand small { font-size: 10px; color: var(--muted); display: block; }
  .nav-btn {
    display: flex; align-items: center; gap: 10px; padding: 10px 12px;
    border-radius: 10px; border: 0; background: transparent; color: var(--muted);
    cursor: pointer; font-size: 13px; text-align: left; transition: all .15s;
  }
  .nav-btn:hover { background: rgba(255,255,255,0.06); color: var(--text); }
  .nav-btn.active { background: linear-gradient(135deg, rgba(59,130,246,.28), rgba(6,182,212,.18)); color: #fff; font-weight: 600; }
  .main { flex: 1; display: flex; flex-direction: column; overflow: hidden; }
  .topbar {
    height: 60px; padding: 0 20px; border-bottom: 1px solid var(--border);
    display: flex; align-items: center; gap: 12px; background: rgba(12,15,22,.6);
  }
  .search-box {
    flex: 1; max-width: 520px; display: flex; gap: 8px;
  }
  .search-box input {
    flex: 1; background: var(--panel-2); border: 1px solid var(--border);
    border-radius: 9px; color: var(--text); padding: 8px 12px; font-size: 13px; outline: none;
  }
  .btn {
    background: var(--accent); color: #fff; border: 0; border-radius: 9px;
    padding: 8px 14px; font-size: 13px; cursor: pointer; font-weight: 600;
  }
  .btn.ghost { background: var(--panel-2); border: 1px solid var(--border); color: var(--text); }
  .btn:hover { filter: brightness(1.08); }
  .cats {
    display: flex; gap: 8px; padding: 12px 20px 4px; flex-wrap: wrap;
  }
  .pill {
    padding: 5px 12px; border-radius: 999px; font-size: 12px; cursor: pointer;
    border: 1px solid var(--border); background: var(--panel-2); color: var(--muted);
  }
  .pill.active { background: var(--accent); color: #fff; border-color: transparent; }
  .content { flex: 1; overflow-y: auto; padding: 14px 20px 24px; }
  .grid {
    display: grid; grid-template-columns: repeat(auto-fill, minmax(220px, 1fr)); gap: 14px;
  }
  .card {
    background: var(--panel); border: 1px solid var(--border); border-radius: 12px;
    overflow: hidden; cursor: pointer; transition: transform .15s, border-color .15s;
  }
  .card:hover { transform: translateY(-2px); border-color: rgba(59,130,246,.55); }
  .thumb { position: relative; aspect-ratio: 16/9; background: #111622; overflow: hidden; }
  .thumb img { width: 100%; height: 100%; object-fit: cover; display: block; }
  .badge {
    position: absolute; bottom: 6px; right: 6px; background: rgba(0,0,0,.68);
    padding: 2px 7px; border-radius: 6px; font-size: 11px;
  }
  .card-body { padding: 10px 12px; }
  .card-title { font-size: 13px; font-weight: 600; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .card-meta { font-size: 11px; color: var(--muted); margin-top: 4px; display: flex; justify-content: space-between; }

  /* Player View */
  .player-view {
    display: none; position: fixed; inset: 0; background: #07090e; z-index: 40;
    grid-template-columns: 1fr 310px;
  }
  .player-view.open { display: grid; }
  .stage { position: relative; display: flex; flex-direction: column; background: #000; overflow: hidden; }
  .stage-header {
    position: absolute; top: 0; left: 0; right: 0; z-index: 15;
    padding: 12px 16px; background: linear-gradient(to bottom, rgba(0,0,0,.78), transparent);
    display: flex; align-items: center; gap: 12px;
  }
  .video-wrap { position: relative; flex: 1; display: flex; align-items: center; justify-content: center; background: #000; overflow: hidden; }
  video { width: 100%; height: 100%; object-fit: contain; background: #000; }
  #danmuLayer {
    position: absolute; inset: 0; pointer-events: none; overflow: hidden; z-index: 10;
  }
  .dm-item {
    position: absolute; white-space: nowrap; font-weight: 700; left: 100%;
    will-change: transform; line-height: 1.25;
  }
  .stage-footer {
    height: 54px; padding: 0 14px; background: rgba(13,17,25,.95);
    border-top: 1px solid var(--border); display: flex; align-items: center; gap: 10px; font-size: 12px;
  }
  select, input[type="range"], input[type="color"] {
    background: var(--panel-2); color: var(--text); border: 1px solid var(--border);
    border-radius: 7px; padding: 4px 8px; font-size: 12px;
  }
  .chat-pane {
    background: var(--panel); border-left: 1px solid var(--border);
    display: flex; flex-direction: column; overflow: hidden;
  }
  .chat-head {
    padding: 12px 14px; border-bottom: 1px solid var(--border); font-size: 13px;
    display: flex; justify-content: space-between; align-items: center;
  }
  .status-dot { display: inline-block; width: 8px; height: 8px; border-radius: 50%; background: var(--ok); margin-right: 6px; }
  #chatList { flex: 1; overflow-y: auto; padding: 10px 12px; display: flex; flex-direction: column; gap: 8px; font-size: 12px; }
  .chat-msg { background: rgba(255,255,255,0.04); padding: 6px 9px; border-radius: 8px; word-break: break-word; }
  .chat-user { color: #60a5fa; font-weight: 600; margin-right: 6px; }
  .settings-card {
    max-width: 680px; background: var(--panel); border: 1px solid var(--border);
    border-radius: 14px; padding: 20px; display: flex; flex-direction: column; gap: 14px;
  }
  .row { display: flex; justify-content: space-between; align-items: center; gap: 16px; font-size: 13px; }
  .row input[type="text"], .row textarea {
    flex: 1; max-width: 400px; background: var(--panel-2); border: 1px solid var(--border);
    border-radius: 8px; color: var(--text); padding: 7px 10px; font-size: 12px;
  }
</style>
</head>
<body>
  <aside class="sidebar">
    <div class="brand">
      <div class="brand-badge">HB</div>
      <div>
        <h1>HDBYvv</h1>
        <small>v1.0.4-fix1 · 弹幕修复</small>
      </div>
    </div>
    <button class="nav-btn active" data-p="douyin">🎵 抖音直播</button>
    <button class="nav-btn" data-p="bilibili">📺 B站直播</button>
    <button class="nav-btn" data-p="huya">🐯 虎牙直播</button>
    <button class="nav-btn" data-p="douyu">🦈 斗鱼直播</button>
    <button class="nav-btn" data-p="iptv">📡 IPTV / M3U</button>
    <div style="flex:1"></div>
    <button class="nav-btn" data-p="favorites">⭐ 收藏夹</button>
    <button class="nav-btn" data-p="history">🕒 观看历史</button>
    <button class="nav-btn" data-p="settings">⚙️ 弹幕与设置</button>
  </aside>

  <main class="main">
    <header class="topbar">
      <div class="search-box">
        <input id="directInput" placeholder="输入房间号 / live.douyin.com/... / m3u8 地址直接打开" />
        <button class="btn" onclick="openDirect()">打开</button>
      </div>
      <button class="btn ghost" onclick="loadRooms()">刷新</button>
      <span id="statusText" style="font-size:12px;color:var(--muted);margin-left:auto;">就绪</span>
    </header>
    <div id="catBar" class="cats"></div>
    <section id="content" class="content"></section>
  </main>

  <div id="playerView" class="player-view">
    <div class="stage">
      <div class="stage-header">
        <button class="btn ghost" onclick="closePlayer()">← 返回</button>
        <div>
          <div id="pTitle" style="font-size:14px;font-weight:700;"></div>
          <div id="pMeta" style="font-size:11px;color:var(--muted);"></div>
        </div>
        <div style="flex:1"></div>
        <button class="btn ghost" id="favBtn" onclick="toggleFavCurrent()">☆ 收藏</button>
      </div>
      <div class="video-wrap">
        <video id="video" controls autoplay playsinline></video>
        <div id="danmuLayer"></div>
      </div>
      <div class="stage-footer">
        <label><input type="checkbox" id="dmToggle" checked onchange="toggleDanmu(this.checked)" /> 弹幕</label>
        <select id="qualitySelect" onchange="switchVariant(this.value)"></select>
        <span id="playerMsg" style="color:var(--muted);margin-left:auto;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;"></span>
      </div>
    </div>
    <aside class="chat-pane">
      <div class="chat-head">
        <span><span class="status-dot" id="dmDot"></span><span id="dmStatus">等待连接弹幕</span></span>
        <span id="dmCount" style="color:var(--muted);font-size:11px;">0</span>
      </div>
      <div id="chatList"></div>
    </aside>
  </div>

<script src="/vendor/hls.min.js"></script>
<script src="/vendor/mpegts.js"></script>
<script>
let currentPlatform = 'douyin';
let currentCatParam = '';
let currentRoom = null;
let currentResolved = null;
let hlsPlayer = null;
let tsPlayer = null;
let dmSource = null;
let dmCount = 0;
let laneFreeAt = [];
let appSettings = {
  danmuEnabled: true, danmuFontSize: 22, danmuSpeedSeconds: 9,
  danmuOpacity: 0.92, danmuMaxLines: 8, danmuStrokeColor: '#000000',
  danmuStrokeWidth: 1.5, douyinCookie: '', enableAliDoh: true, customIptvUrl: ''
};

async function init() {
  try {
    appSettings = await (await fetch('/api/settings')).json();
    document.getElementById('dmToggle').checked = appSettings.danmuEnabled;
  } catch {}
  document.querySelectorAll('.nav-btn').forEach(btn => {
    btn.addEventListener('click', () => {
      document.querySelectorAll('.nav-btn').forEach(b => b.classList.remove('active'));
      btn.classList.add('active');
      currentPlatform = btn.dataset.p;
      currentCatParam = '';
      if (currentPlatform === 'settings') renderSettings();
      else { loadCategories(); loadRooms(); }
    });
  });
  await loadCategories();
  await loadRooms();
}

async function loadCategories() {
  const bar = document.getElementById('catBar');
  if (['favorites','history','iptv','settings'].includes(currentPlatform)) { bar.innerHTML = ''; return; }
  const cats = await (await fetch('/api/categories?platform=' + encodeURIComponent(currentPlatform))).json();
  if (cats.length && !currentCatParam) currentCatParam = cats[0].param;
  bar.innerHTML = cats.map((c, i) =>
    `<button class="pill ${c.param === currentCatParam ? 'active' : ''}" onclick="selectCat('${c.param.replace(/'/g,"\\'")}', this)">${c.name}</button>`
  ).join('');
}

function selectCat(param, el) {
  currentCatParam = param;
  document.querySelectorAll('#catBar .pill').forEach(p => p.classList.remove('active'));
  el.classList.add('active');
  loadRooms();
}

async function loadRooms() {
  const content = document.getElementById('content');
  const st = document.getElementById('statusText');
  if (currentPlatform === 'settings') { renderSettings(); return; }
  st.textContent = '加载中...';
  content.innerHTML = '<div style="color:var(--muted);padding:20px;">正在获取直播列表...</div>';
  try {
    const rooms = await (await fetch(`/api/rooms?platform=${encodeURIComponent(currentPlatform)}&param=${encodeURIComponent(currentCatParam)}&page=1`)).json();
    st.textContent = `已加载 ${rooms.length} 个直播间`;
    if (!rooms.length) {
      content.innerHTML = `<div style="color:var(--muted);padding:24px;">暂无内容${currentPlatform==='iptv'?'，请在设置中填写 M3U 订阅地址，或在顶部直接输入 m3u8 地址。':''}</div>`;
      return;
    }
    content.innerHTML = '<div class="grid">' + rooms.map((r, i) => `
      <div class="card" onclick='openRoom(${JSON.stringify(r).replace(/'/g,"&#39;")})'>
        <div class="thumb">
          ${r.cover ? `<img loading="lazy" src="${esc(r.cover)}" onerror="this.style.display='none'"/>` : ''}
          <span class="badge">${esc(r.viewers || 'LIVE')}</span>
        </div>
        <div class="card-body">
          <div class="card-title">${esc(r.title)}</div>
          <div class="card-meta"><span>${esc(r.anchor || r.platform)}</span><span>${esc(r.category)}</span></div>
        </div>
      </div>`).join('') + '</div>';
  } catch (e) {
    st.textContent = '加载失败';
    content.innerHTML = `<div style="color:var(--danger);padding:24px;">请求失败: ${esc(e.message)}</div>`;
  }
}

function openDirect() {
  const v = document.getElementById('directInput').value.trim();
  if (!v) return;
  let plat = currentPlatform;
  if (v.includes('douyin.com')) plat = 'douyin';
  else if (v.includes('bilibili.com')) plat = 'bilibili';
  else if (v.includes('huya.com')) plat = 'huya';
  else if (v.includes('douyu.com')) plat = 'douyu';
  else if (v.includes('.m3u8') || v.includes('.flv')) plat = 'iptv';
  openRoom({ platform: plat, roomId: v, webId: v, url: v, title: v, anchor: '', cover: '', viewers: '', category: plat });
}

async function openRoom(room) {
  currentRoom = room;
  document.getElementById('playerView').classList.add('open');
  document.getElementById('pTitle').textContent = room.title || room.roomId;
  document.getElementById('pMeta').textContent = `${room.platform.toUpperCase()} · ${room.anchor || ''}`;
  document.getElementById('chatList').innerHTML = '';
  document.getElementById('danmuLayer').innerHTML = '';
  document.getElementById('dmStatus').textContent = '正在解析直播间...';
  document.getElementById('playerMsg').textContent = '解析中...';
  dmCount = 0;
  document.getElementById('dmCount').textContent = '0';
  laneFreeAt = [];
  stopStreams();

  const target = room.url || room.webId || room.roomId;
  try {
    const res = await (await fetch(`/api/room/open?platform=${encodeURIComponent(room.platform)}&target=${encodeURIComponent(target)}`)).json();
    currentResolved = res;
    if (res.room) {
      currentRoom = res.room;
      document.getElementById('pTitle').textContent = res.room.title || room.title;
      document.getElementById('pMeta').textContent = `${res.room.platform.toUpperCase()} · ${res.room.anchor || ''} · 在线 ${res.room.viewers || '-'}`;
    }
    const sel = document.getElementById('qualitySelect');
    sel.innerHTML = (res.variants || []).map(v => `<option value="${esc(v.id)}">${esc(v.label)}</option>`).join('');
    if (res.playUrl) {
      playVariant(res.playUrl, res.format, res.room.platform);
      document.getElementById('playerMsg').textContent = '';
    } else {
      document.getElementById('playerMsg').textContent = res.error || '无可用播放流';
    }
    if (res.danmakuRoomId) startDanmaku(res.room.platform, res.danmakuRoomId, res.referer || '');
  } catch (e) {
    document.getElementById('playerMsg').textContent = '解析失败: ' + e.message;
  }
}

function switchVariant(id) {
  if (!currentResolved || !currentResolved.variants) return;
  const v = currentResolved.variants.find(x => x.id === id);
  if (v) playVariant(v.url, v.format, currentResolved.room.platform);
}

function playVariant(rawUrl, fmt, platform) {
  destroyPlayers();
  const video = document.getElementById('video');
  const proxied = `/api/proxy/stream?platform=${encodeURIComponent(platform)}&url=${encodeURIComponent(rawUrl)}`;
  if (fmt === 'hls' && window.Hls && Hls.isSupported()) {
    hlsPlayer = new Hls({ lowLatencyMode: true, maxBufferLength: 12 });
    hlsPlayer.loadSource(proxied);
    hlsPlayer.attachMedia(video);
    hlsPlayer.on(Hls.Events.MANIFEST_PARSED, () => video.play().catch(()=>{}));
  } else if (fmt === 'flv' && window.mpegts && mpegts.isSupported()) {
    tsPlayer = mpegts.createPlayer({ type: 'flv', isLive: true, url: proxied });
    tsPlayer.attachMediaElement(video);
    tsPlayer.load();
    tsPlayer.play().catch(()=>{});
  } else {
    video.src = proxied;
    video.play().catch(()=>{});
  }
}

function startDanmaku(platform, roomId, referer) {
  if (dmSource) { dmSource.close(); dmSource = null; }
  const url = `/api/danmaku/events?platform=${encodeURIComponent(platform)}&roomId=${encodeURIComponent(roomId)}&referer=${encodeURIComponent(referer)}`;
  dmSource = new EventSource(url);
  dmSource.onmessage = ev => {
    try {
      const m = JSON.parse(ev.data);
      if (m.type === 'status') {
        document.getElementById('dmStatus').textContent = m.text;
        return;
      }
      if (m.type === 'viewers') {
        if (currentRoom) document.getElementById('pMeta').textContent = `${currentRoom.platform.toUpperCase()} · ${currentRoom.anchor || ''} · 在线 ${m.text}`;
        return;
      }
      if (m.type === 'chat') {
        dmCount++;
        document.getElementById('dmCount').textContent = String(dmCount);
        appendChat(m);
        if (appSettings.danmuEnabled) spawnDanmu(m.text, m.color || '#FFFFFF');
      }
    } catch {}
  };
}

function appendChat(m) {
  const list = document.getElementById('chatList');
  const el = document.createElement('div');
  el.className = 'chat-msg';
  el.innerHTML = `<span class="chat-user">${esc(m.user)}:</span><span>${esc(m.text)}</span>`;
  list.appendChild(el);
  while (list.children.length > 200) list.removeChild(list.firstChild);
  list.scrollTop = list.scrollHeight;
}

function spawnDanmu(text, color) {
  const layer = document.getElementById('danmuLayer');
  const h = layer.clientHeight || 480;
  const w = layer.clientWidth || 800;
  const maxLines = Math.max(2, appSettings.danmuMaxLines || 8);
  const lineH = Math.max(appSettings.danmuFontSize + 10, 30);
  const now = performance.now();
  let lane = -1;
  for (let i = 0; i < maxLines; i++) {
    if ((laneFreeAt[i] || 0) <= now) { lane = i; break; }
  }
  if (lane < 0) lane = Math.floor(Math.random() * maxLines);

  const el = document.createElement('div');
  el.className = 'dm-item';
  el.textContent = text;
  const sw = appSettings.danmuStrokeWidth ?? 1.5;
  const sc = appSettings.danmuStrokeColor || '#000000';
  el.style.top = (12 + (lane * lineH) % Math.max(lineH, h - 80)) + 'px';
  el.style.fontSize = (appSettings.danmuFontSize || 22) + 'px';
  el.style.opacity = String(appSettings.danmuOpacity ?? 0.92);
  el.style.color = color;
  el.style.textShadow = `-${sw}px -${sw}px 0 ${sc}, ${sw}px -${sw}px 0 ${sc}, -${sw}px ${sw}px 0 ${sc}, ${sw}px ${sw}px 0 ${sc}`;
  layer.appendChild(el);

  const tw = el.offsetWidth || (text.length * 20);
  const durMs = Math.max(4, appSettings.danmuSpeedSeconds || 9) * 1000;
  laneFreeAt[lane] = now + (tw / (w + tw)) * durMs + 280;

  const anim = el.animate([
    { transform: `translateX(0px)` },
    { transform: `translateX(-${w + tw + 40}px)` }
  ], { duration: durMs, easing: 'linear' });
  anim.onfinish = () => el.remove();
}

function toggleDanmu(val) {
  appSettings.danmuEnabled = val;
  if (!val) document.getElementById('danmuLayer').innerHTML = '';
  saveSettingsQuiet();
}

function destroyPlayers() {
  if (hlsPlayer) { hlsPlayer.destroy(); hlsPlayer = null; }
  if (tsPlayer) { tsPlayer.destroy(); tsPlayer = null; }
  const v = document.getElementById('video');
  v.pause(); v.removeAttribute('src'); v.load();
}

function stopStreams() {
  destroyPlayers();
  if (dmSource) { dmSource.close(); dmSource = null; }
}

function closePlayer() {
  stopStreams();
  document.getElementById('playerView').classList.remove('open');
}

async function toggleFavCurrent() {
  if (!currentRoom) return;
  const r = await (await fetch('/api/favorites', { method: 'POST', headers: {'Content-Type':'application/json'}, body: JSON.stringify(currentRoom) })).json();
  document.getElementById('favBtn').textContent = r.added ? '★ 已收藏' : '☆ 收藏';
}

function renderSettings() {
  document.getElementById('catBar').innerHTML = '';
  document.getElementById('content').innerHTML = `
  <div class="settings-card">
    <h2 style="font-size:16px;">弹幕与网络设置 (HDBYvv v1.0.4-fix1)</h2>
    <div class="row"><span>启用弹幕</span><input type="checkbox" id="s_en" ${appSettings.danmuEnabled?'checked':''} /></div>
    <div class="row"><span>字体大小 (${appSettings.danmuFontSize}px)</span><input type="range" id="s_fs" min="14" max="36" value="${appSettings.danmuFontSize}" /></div>
    <div class="row"><span>弹幕速度 (秒/屏)</span><input type="range" id="s_sp" min="5" max="15" value="${appSettings.danmuSpeedSeconds}" /></div>
    <div class="row"><span>最大行数</span><input type="range" id="s_ml" min="2" max="16" value="${appSettings.danmuMaxLines}" /></div>
    <div class="row"><span>描边颜色 / 粗细</span><div><input type="color" id="s_sc" value="${appSettings.danmuStrokeColor}" /> <input type="range" id="s_sw" min="0" max="4" step="0.5" value="${appSettings.danmuStrokeWidth}" /></div></div>
    <div class="row"><span>启用阿里 DoH (223.5.5.5) 回退</span><input type="checkbox" id="s_doh" ${appSettings.enableAliDoh?'checked':''} /></div>
    <div class="row"><span>自定义抖音 Cookie (留空自动获取最新 ttwid)</span><input type="text" id="s_ck" value="${esc(appSettings.douyinCookie||'')}" placeholder="留空自动刷新" /></div>
    <div class="row"><span>IPTV M3U 订阅地址</span><input type="text" id="s_m3u" value="${esc(appSettings.customIptvUrl||'')}" placeholder="https://example.com/list.m3u" /></div>
    <div><button class="btn" onclick="saveSettingsForm()">保存设置</button> <span id="saveMsg" style="font-size:12px;color:var(--ok);margin-left:10px;"></span></div>
  </div>`;
}

async function saveSettingsForm() {
  appSettings.danmuEnabled = document.getElementById('s_en').checked;
  appSettings.danmuFontSize = Number(document.getElementById('s_fs').value);
  appSettings.danmuSpeedSeconds = Number(document.getElementById('s_sp').value);
  appSettings.danmuMaxLines = Number(document.getElementById('s_ml').value);
  appSettings.danmuStrokeColor = document.getElementById('s_sc').value;
  appSettings.danmuStrokeWidth = Number(document.getElementById('s_sw').value);
  appSettings.enableAliDoh = document.getElementById('s_doh').checked;
  appSettings.douyinCookie = document.getElementById('s_ck').value.trim();
  appSettings.customIptvUrl = document.getElementById('s_m3u').value.trim();
  document.getElementById('dmToggle').checked = appSettings.danmuEnabled;
  await saveSettingsQuiet();
  document.getElementById('saveMsg').textContent = '已保存';
}

async function saveSettingsQuiet() {
  await fetch('/api/settings', { method: 'POST', headers: {'Content-Type':'application/json'}, body: JSON.stringify(appSettings) });
}

function esc(s) {
  return String(s||'').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
}

init();
</script>
</body>
</html>
""";
}

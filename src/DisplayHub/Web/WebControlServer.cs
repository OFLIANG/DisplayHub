using System.IO;
using System.Text;
using CodexBridge.Bridge;
using CodexBridge.Modules.Maimemo;
using CodexBridge.Providers;
using CodexBridge.Scenes;
using CodexBridge.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace CodexBridge.Web;

public sealed class WebControlServer : IAsyncDisposable
{
    private readonly SceneStore _scenes;
    private readonly DiagnosticLogger _logger;
    private readonly DeviceSettingsStore? _settings;
    private readonly CredentialStore? _credentials;
    private readonly ScenePusher? _pusher;
    private readonly ClockSceneProvider? _clock;
    private readonly MaimemoWebHost? _maimemo;
    private readonly BleDeviceBridge? _ble;
    private readonly SerialDeviceBridge? _serial;
    private readonly int _port;
    private readonly bool _allowLan;
    private WebApplication? _app;

    public WebControlServer(
        SceneStore scenes,
        DiagnosticLogger logger,
        int port = 5090,
        bool allowLan = true,
        BleDeviceBridge? ble = null,
        SerialDeviceBridge? serial = null,
        DeviceSettingsStore? settings = null,
        CredentialStore? credentials = null,
        ScenePusher? pusher = null,
        ClockSceneProvider? clock = null,
        MaimemoWebHost? maimemo = null)
    {
        _scenes = scenes;
        _logger = logger;
        _port = port;
        _allowLan = allowLan;
        _ble = ble;
        _serial = serial;
        _settings = settings;
        _credentials = credentials;
        _pusher = pusher;
        _clock = clock;
        _maimemo = maimemo;
    }

    public int Port => _port;
    public bool IsRunning => _app is not null;
    public string LocalUrl => $"http://127.0.0.1:{_port}";
    public string LanUrl => NetworkAddressHelper.GetLanUrl(_port);

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_app is not null)
        {
            return;
        }

        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            ApplicationName = "DisplayHub"
        });

        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls(
            $"http://{(_allowLan ? "0.0.0.0" : "127.0.0.1")}:{_port}");

        var app = builder.Build();

        app.MapGet("/", () => Results.Content(Html, "text/html; charset=utf-8"));
        app.MapPost("/api/theme", async (HttpContext context) =>
        {
            if (_settings is null || _pusher is null)
            {
                return Results.Json(new { ok = false, error = "settings_unavailable" });
            }

            var theme = string.Equals(
                context.Request.Query["value"],
                "black",
                StringComparison.OrdinalIgnoreCase)
                ? "black"
                : "light";
            var updated = _settings.Current with { Theme = theme };
            _settings.Save(updated);
            await _pusher.PushThemeAsync(updated, context.RequestAborted)
                .ConfigureAwait(false);
            return Results.Json(new { ok = true, state = BuildState() });
        });
        app.MapPost("/api/clockmode", async (HttpContext context) =>
        {
            if (_settings is null || _clock is null)
            {
                return Results.Json(new { ok = false, error = "settings_unavailable" });
            }

            var mode = context.Request.Query["mode"].ToString() switch
            {
                "flip" => "flip",
                "analog" => "analog",
                _ => "tech"
            };
            var updated = _settings.Current with { ClockMode = mode };
            _settings.Save(updated);
            _clock.Update();
            await Task.CompletedTask;
            return Results.Json(new { ok = true, state = BuildState() });
        });
        app.MapGet("/api/health", () => Results.Json(new { ok = true }));
        app.MapGet("/api/state", () => Results.Json(BuildState()));

        app.MapPost("/api/maimemo/start", async (HttpContext context) =>
        {
            if (_maimemo is null)
            {
                return Results.Json(new { ok = false, error = "maimemo_unavailable" });
            }

            await _maimemo.StartAsync(context.RequestAborted).ConfigureAwait(false);
            return Results.Json(new
            {
                ok = true,
                running = _maimemo.IsRunning,
                visible = _maimemo.IsVisible,
                url = _maimemo.LastUrl,
                title = _maimemo.LastTitle
            });
        });
        app.MapPost("/api/maimemo/show", () =>
        {
            _maimemo?.ShowLoginWindow();
            return Results.Json(new { ok = _maimemo is not null, visible = _maimemo?.IsVisible == true });
        });
        app.MapPost("/api/maimemo/hide", () =>
        {
            _maimemo?.HideToBackground();
            return Results.Json(new { ok = _maimemo is not null, visible = _maimemo?.IsVisible == true });
        });
        app.MapPost("/api/maimemo/stop", async () =>
        {
            if (_maimemo is not null)
            {
                await _maimemo.StopAsync().ConfigureAwait(false);
            }

            return Results.Json(new { ok = true, running = _maimemo?.IsRunning == true });
        });
        app.MapGet("/api/maimemo/status", () => Results.Json(new
        {
            running = _maimemo?.IsRunning == true,
            visible = _maimemo?.IsVisible == true,
            url = _maimemo?.LastUrl,
            title = _maimemo?.LastTitle
        }));
        app.MapGet("/api/maimemo/debug", async () =>
        {
            if (_maimemo is null)
            {
                return Results.Json(new { ok = false, error = "maimemo_unavailable" });
            }

            var snapshot = await _maimemo.GetDebugSnapshotAsync().ConfigureAwait(false);
            return Results.Content(snapshot, "application/json; charset=utf-8");
        });
        app.MapPost("/api/maimemo/eval", async (HttpContext context) =>
        {
            if (_maimemo is null)
            {
                return Results.Json(new { ok = false, error = "maimemo_unavailable" });
            }

            using var reader = new StreamReader(context.Request.Body);
            var script = await reader.ReadToEndAsync().ConfigureAwait(false);
            var result = await _maimemo.ExecuteScriptAsync(script).ConfigureAwait(false);
            return Results.Content(result, "application/json; charset=utf-8");
        });
        app.MapGet("/api/maimemo/card", async () =>
        {
            if (_maimemo is null)
            {
                return Results.Json(new { ok = false, error = "maimemo_unavailable" });
            }

            var card = await _maimemo.GetStudyCardAsync().ConfigureAwait(false);
            return Results.Content(card, "application/json; charset=utf-8");
        });
        app.MapPost("/api/maimemo/action/{action}", async (string action) =>
        {
            if (_maimemo is null)
            {
                return Results.Json(new { ok = false, error = "maimemo_unavailable" });
            }

            var result = await _maimemo.PerformStudyActionAsync(action).ConfigureAwait(false);
            return Results.Content(result, "application/json; charset=utf-8");
        });
        app.MapPost("/api/select/{id}", (string id) =>
        {
            if (string.Equals(id, "clock", StringComparison.OrdinalIgnoreCase))
            {
                _clock?.Update();
            }

            var changed = _scenes.Activate(id);
            return Results.Json(new
            {
                ok = changed || string.Equals(_scenes.ActiveId, id, StringComparison.OrdinalIgnoreCase),
                active = _scenes.ActiveId,
                state = BuildState()
            });
        });
        app.MapPost("/api/display", async (HttpContext context) =>
        {            if (_settings is null || _pusher is null)
            {
                return Results.Json(new { ok = false, error = "settings_unavailable" });
            }

            var current = _settings.Current;
            var rotation = int.TryParse(context.Request.Query["rotation"], out var requestedRotation)
                ? Math.Clamp(requestedRotation, 0, 3)
                : current.Rotation;
            var mirrorX = bool.TryParse(context.Request.Query["mirrorX"], out var requestedX)
                ? requestedX
                : current.MirrorX;
            var mirrorY = bool.TryParse(context.Request.Query["mirrorY"], out var requestedY)
                ? requestedY
                : current.MirrorY;

            var updated = current with
            {
                Rotation = rotation,
                MirrorX = mirrorX,
                MirrorY = mirrorY
            };
            _settings.Save(updated);
            await _pusher.PushDisplayAsync(updated, context.RequestAborted)
                .ConfigureAwait(false);
            return Results.Json(new { ok = true, state = BuildState() });
        });

        await app.StartAsync(cancellationToken).ConfigureAwait(false);
        _app = app;
    }

    private object BuildState() => new
    {
        active = _scenes.ActiveId,
        lan = _allowLan,
        port = _port,
        device = new
        {
            ble = _ble?.State.ToString().ToLowerInvariant() ?? "disabled",
            connected = _ble?.State == BleConnectionState.Connected,
            serial = _serial?.PortName,
            serialConnected = _serial?.IsOpen == true
        },
        display = new
        {
            rotation = _settings?.Current.Rotation ?? 3,
            mirrorX = _settings?.Current.MirrorX ?? false,
            mirrorY = _settings?.Current.MirrorY ?? false,
            theme = _settings?.Current.Theme ?? "light",
            clockMode = _settings?.Current.ClockMode ?? "tech"
        },
        deepSeek = new
        {
            configured = _credentials?.HasDeepSeekKey == true,
            source = _credentials?.DeepSeekSource ?? "none",
            peak = _scenes.Get("deepseek")?.Peak == true,
            peakText = _scenes.Get("deepseek")?.PeakText ?? string.Empty
        },
        scenes = SceneCatalog.All.Select(scene =>
        {
            var packet = _scenes.Get(scene.Id);
            return new
            {
                id = scene.Id,
                title = scene.Title,
                shortcut = scene.Shortcut,
                primary = packet?.Primary,
                unit = packet?.Unit,
                m1 = packet?.Metric1,
                m2 = packet?.Metric2,
                m3 = packet?.Metric3,
                status = packet?.Status ?? "waiting"
            };
        })
    };

    public async ValueTask DisposeAsync()
    {
        if (_app is null)
        {
            return;
        }

        try
        {
            await _app.StopAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger.Error(
                "web_server_failed",
                new Dictionary<string, string?>
                {
                    ["exceptionType"] = exception.GetType().Name
                });
        }

        await _app.DisposeAsync().ConfigureAwait(false);
        _app = null;
    }

    private const string Html = """
<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>DisplayHub 屏幕控制</title>
<style>
:root{--bg:#0b1220;--card:#111c33;--line:#22314f;--ink:#e8f0ff;--muted:#8ba0c4;--blue:#3b82f6;--green:#10b981}
*{box-sizing:border-box}body{margin:0;min-height:100vh;background:radial-gradient(900px 500px at 10% 0,#12305a,transparent 60%),var(--bg);color:var(--ink);font-family:"Segoe UI","Microsoft YaHei UI",system-ui,sans-serif}
main{max-width:860px;margin:0 auto;padding:28px 18px 44px}
h1{font-size:24px;margin:0 0 6px}p.sub{color:var(--muted);margin:0 0 22px;font-size:14px}
.grid{display:grid;grid-template-columns:1fr 1fr;gap:12px}
.display-panel{margin-top:18px;padding:14px;border:1px solid var(--line);background:var(--card);border-radius:16px}
.panel-title{font-size:14px;font-weight:700;margin-bottom:10px}
.rot-row{display:flex;gap:8px;flex-wrap:wrap}
.rot-row button{flex:1;min-width:64px;height:38px;border:1px solid var(--line);background:#0b1424;color:var(--ink);border-radius:10px;font-family:inherit;font-size:14px;cursor:pointer}
.rot-row button.active{border-color:var(--green);color:var(--green);font-weight:700}
.mirror-row{display:flex;gap:18px;margin-top:12px;color:var(--muted);font-size:13px}
.mirror-row label{display:flex;align-items:center;gap:6px;cursor:pointer}
.mirror-row input{width:16px;height:16px;accent-color:var(--green)}
.theme-row{display:flex;gap:8px;margin-top:12px}
.theme-row button{flex:1;height:34px;border:1px solid var(--line);background:#0b1424;color:var(--ink);border-radius:10px;font-family:inherit;font-size:13px;cursor:pointer}
.theme-row button.active{border-color:var(--green);color:var(--green);font-weight:700}
.mode-row{display:flex;align-items:center;gap:8px;margin-top:12px;color:var(--muted);font-size:13px}
.mode-row select{flex:1;height:32px;background:#0b1424;color:var(--ink);border:1px solid var(--line);border-radius:8px;padding:0 8px;font-family:inherit}
button.scene{text-align:left;border:1px solid var(--line);background:var(--card);color:var(--ink);border-radius:16px;padding:16px;cursor:pointer;min-height:112px;font-family:inherit}
button.scene:hover{border-color:#3b82f6}button.scene.active{border-color:var(--green);box-shadow:0 0 0 2px rgba(16,185,129,.25)}
.name{font-weight:700;font-size:15px}.hint{color:var(--muted);font-size:12px;margin-top:4px}
.value{font-size:28px;font-weight:800;margin-top:10px;font-variant-numeric:tabular-nums}.unit{font-size:12px;color:var(--muted);margin-left:4px}
.meta{color:var(--muted);font-size:12px;margin-top:4px}
.footer{color:var(--muted);font-size:12px;margin-top:24px;line-height:1.7}
@media(max-width:560px){.grid{grid-template-columns:1fr}}
</style>
</head>
<body><main>
<h1>DisplayHub 屏幕控制</h1>
<p class="sub">点卡片切换 ESP32 上显示的内容。手机与电脑需在同一局域网。</p>
<div class="grid" id="grid"></div>
<div class="display-panel">
  <div class="panel-title">显示方向 / 镜像</div>
  <div class="rot-row" id="rot"></div>
  <div class="theme-row" id="theme"></div>
  <div class="mirror-row">
    <label><input type="checkbox" id="mirrorX"> 水平镜像</label>
    <label><input type="checkbox" id="mirrorY"> 垂直镜像</label>
  </div>
  <div class="mode-row">
    <span>时钟</span>
    <select id="clockMode">
      <option value="tech">科技数字（含秒）</option>
      <option value="flip">翻牌时钟（时/分）</option>
      <option value="analog">机械表盘（指针）</option>
    </select>
  </div>
</div>
<div class="footer" id="footer">连接中…</div>
<script>
const grid=document.getElementById('grid'),footer=document.getElementById('footer');
const rot=document.getElementById('rot'),theme=document.getElementById('theme'),mirrorX=document.getElementById('mirrorX'),mirrorY=document.getElementById('mirrorY'),clockMode=document.getElementById('clockMode');
let active='',display={rotation:3,mirrorX:false,mirrorY:false,theme:'light',clockMode:'tech'};
for(const [value,label] of [[0,'0°'],[1,'90°'],[2,'180°'],[3,'270°']]){
  const b=document.createElement('button');b.textContent=label;b.dataset.rot=value;
  b.onclick=()=>setDisplay(Number(value),mirrorX.checked,mirrorY.checked);
  rot.appendChild(b);
}
for(const [value,label] of [['light','浅色'],['black','纯黑']]){
  const b=document.createElement('button');b.textContent=label;b.dataset.theme=value;
  b.onclick=()=>setTheme(value);
  theme.appendChild(b);
}
mirrorX.onchange=()=>setDisplay(display.rotation,mirrorX.checked,mirrorY.checked);
mirrorY.onchange=()=>setDisplay(display.rotation,mirrorX.checked,mirrorY.checked);
clockMode.onchange=()=>setClockMode(clockMode.value);
function renderDisplay(){
  for(const b of rot.children){b.classList.toggle('active',Number(b.dataset.rot)===display.rotation);}
  for(const b of theme.children){b.classList.toggle('active',b.dataset.theme===display.theme);}
  mirrorX.checked=display.mirrorX;mirrorY.checked=display.mirrorY;
  clockMode.value=display.clockMode||'tech';
}
async function setTheme(value){
  await fetch('/api/theme?value='+value,{method:'POST'});
  await refresh();
}
async function setClockMode(value){
  await fetch('/api/clockmode?mode='+value,{method:'POST'});
  await refresh();
}
async function setDisplay(rotation,mx,my){
  await fetch('/api/display?rotation='+rotation+'&mirrorX='+mx+'&mirrorY='+my,{method:'POST'});
  await refresh();
}
async function refresh(){
  try{
    const r=await fetch('/api/state',{cache:'no-store'});const s=await r.json();
    active=s.active;display=s.display||display;renderDisplay();
    grid.innerHTML='';
    for(const sc of s.scenes){
      const b=document.createElement('button');
      b.className='scene'+(sc.id===active?' active':'');
      b.onclick=()=>select(sc.id);
      const name=document.createElement('div');name.className='name';name.textContent=sc.title;
      const value=document.createElement('div');value.className='value';value.textContent=sc.primary??'—';
      if(sc.unit){const u=document.createElement('span');u.className='unit';u.textContent=sc.unit;value.appendChild(u);}
      const meta=document.createElement('div');meta.className='meta';
      if(sc.id==='deepseek'){
        meta.textContent='今日 ¥'+(sc.m1||'--')+'  ·  累计 ¥'+(sc.m2||'--')+(s.deepSeek?.peakText?('  ·  '+(s.deepSeek.peak?'PEAK ':'OFF ')+s.deepSeek.peakText):'');
      }else if(sc.id==='clock'){
        meta.textContent=(sc.m1||'')+'  ·  '+(sc.m2||'')+(sc.m3?('  ·  '+sc.m3+'s'):'');
      }else if(sc.id==='system'){
        meta.textContent='RAM '+(sc.m1||'--')+'%  ·  NET '+(sc.m2||'--');
      }else if(sc.id==='codex'){
        meta.textContent='5H 剩余 '+(sc.primary||'--')+'%  ·  周 '+(sc.m1||'--')+'%'+(sc.m2?('  ·  '+sc.m2):'');
      }else{
        meta.textContent=(sc.m1||'')+(sc.m2?('  ·  '+sc.m2):'');
      }
      const hint=document.createElement('div');hint.className='hint';hint.textContent=sc.shortcut;
      b.append(name,value,meta,hint);grid.appendChild(b);
    }
    footer.textContent='当前：'+active+'  ·  风格：'+(display.theme==='black'?'纯黑':'浅色')+'  ·  旋转：'+(display.rotation*90)+'°  ·  设备：'+(s.device?.serialConnected?('串口 '+(s.device.serial||'已连接')):('BLE '+(s.device?.ble||'unknown')))+(s.lan?'  ·  局域网已开放':'  ·  仅本机');
  }catch(e){footer.textContent='无法连接 DisplayHub：'+e;}
}
async function select(id){
  await fetch('/api/select/'+encodeURIComponent(id),{method:'POST'});
  await refresh();
}
refresh();setInterval(refresh,1000);
</script>
</main></body></html>
""";
}

using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PigaibangPatcher;

/// <summary>
/// 给批改邦桌面端（Electron）打补丁：在**主进程**的 shout-popup:show 处理器里把喊话转发到本地端口，
/// 让 ClassIsland 的「批改邦喊话」插件也能显示。
/// 用法：PigaibangPatcher.exe [app.asar 路径] [端口]
/// </summary>
internal static class Program
{
    /// <summary>批改邦的喊话逻辑在主进程里，改这里才拦得住（preload 是 sandbox 的，发不了请求）。</summary>
    private const string TargetEntry = "out/main/index.js";

    private const string Marker = "__PGB_BRIDGE__";

    /// <summary>主进程里 shout-popup:show 处理器的开头，用它定位注入点。</summary>
    private const string HandlerAnchor =
        "  ipcMain2.handle(\"shout-popup:show\", (event, payload) => {\n" +
        "    authorize(event);\n";

    /// <summary>真实喊话走的是页面自己的 WebSocket，必须在窗口创建前装好页面钩子。</summary>
    private const string ReadyAnchor =
        "  app.whenReady().then(async () => {\n" +
        "    writeStartupLog(\"Electron app is ready.\");\n";

    private const string StrictAnchor = "\"use strict\";";

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        var asarPath = args.Length > 0 ? args[0] : @"D:\pigaibang\resources\app.asar";
        var port = args.Length > 1 && int.TryParse(args[1], out var p) ? p : 52100;

        if (!File.Exists(asarPath))
        {
            Console.WriteLine("找不到 app.asar：" + asarPath);
            return 1;
        }

        if (IsRunning("pigaibang"))
        {
            Console.WriteLine("检测到批改邦正在运行。请先完全退出批改邦（任务栏托盘图标 → 退出），再运行本工具。");
            return 2;
        }

        try
        {
            var archive = File.ReadAllBytes(asarPath);
            var (root, baseOffset) = ReadHeader(archive);

            var entry = FindEntry(root, TargetEntry)
                        ?? throw new InvalidOperationException($"asar 里找不到 {TargetEntry}");

            var original = Encoding.UTF8.GetString(archive,
                (int)(baseOffset + OffsetOf(entry)), (int)SizeOf(entry));
            if (original.Contains(Marker, StringComparison.Ordinal))
            {
                Console.WriteLine("已经是打过补丁的状态，无需重复处理。");
                return 0;
            }

            var patched = PatchMainProcess(original, port);
            Backup(asarPath);
            WriteArchive(asarPath, root, archive, baseOffset, patched);

            Console.WriteLine("补丁完成：" + asarPath);
            Console.WriteLine($"喊话会转发到 http://127.0.0.1:{port}/shout");
            Console.WriteLine("现在可以重新打开批改邦了（原文件已备份为 app.asar.bak）。");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("补丁失败：" + ex);
            return 3;
        }
    }

    private static string PatchMainProcess(string source, int port)
    {
        if (!source.Contains(HandlerAnchor, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("main/index.js 结构与预期不一致（批改邦可能改了版本），需要重新适配。");
        }

        if (!source.Contains(ReadyAnchor, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("main/index.js 里找不到 app.whenReady 段落，无法安装页面钩子。");
        }

        var strictIndex = source.IndexOf(StrictAnchor, StringComparison.Ordinal);
        if (strictIndex < 0)
        {
            throw new InvalidOperationException("main/index.js 里找不到 \"use strict\"，无法定位注入点。");
        }

        var insertAt = strictIndex + StrictAnchor.Length;

        var helper = $$"""

// __PGB_BRIDGE__ 本段由 ClassIsland「批改邦喊话」插件补丁注入，整段删除即可恢复原样。
const __PGB_BRIDGE_PORT__ = {{port}};
function __pgbForwardShout(payload) {
  return new Promise(function (resolve) {
    try {
      const body = JSON.stringify({
        id: String((payload && payload.id) || ""),
        message: String((payload && payload.message) || ""),
        senderName: String((payload && payload.senderName) || ""),
        imageUrl: String((payload && payload.imageUrl) || ""),
        durationMs: Number((payload && payload.durationMs) || 0)
      });
      const http = require("node:http");
      const req = http.request({
        host: "127.0.0.1",
        port: __PGB_BRIDGE_PORT__,
        path: "/shout",
        method: "POST",
        timeout: 1200,
        headers: { "Content-Type": "application/json", "Content-Length": Buffer.byteLength(body) }
      }, function (res) {
        let data = "";
        res.on("data", function (chunk) { data += chunk; });
        res.on("end", function () { try { resolve(JSON.parse(data)); } catch (e) { resolve(null); } });
      });
      req.on("error", function () { resolve(null); });
      req.on("timeout", function () { req.destroy(); resolve(null); });
      req.write(body);
      req.end();
    } catch (e) { resolve(null); }
  });
}

// 页面钩子：真实喊话由业务页通过 WebSocket 收到并自行播放，不经过 IPC，
// 所以要在页面主世界拦 WebSocket 消息，再转给本地端口。
const __PGB_PAGE_HOOK__ = `
(function () {
  try {
    if (window.__pgbWsHook) { return; }
    window.__pgbWsHook = true;
    var PORT = ${__PGB_BRIDGE_PORT__};
    var NativeWS = window.WebSocket;
    if (!NativeWS) { return; }
    function post(payload) {
      try {
        fetch("http://127.0.0.1:" + PORT + "/shout", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify(payload)
        })["catch"](function () {});
      } catch (e) {}
    }
    function handle(raw) {
      try {
        if (!raw) { return; }
        if (typeof raw !== "string") {
          if (typeof raw.text === "function") { raw.text().then(handle)["catch"](function () {}); return; }
          if (raw instanceof ArrayBuffer) { raw = new TextDecoder().decode(raw); }
          else { return; }
        }
        var outer = JSON.parse(raw);
        if (!outer) { return; }
        var node = outer;
        if (outer.action !== "announcement") {
          if (outer.data && outer.data.action === "announcement") { node = outer.data; }
          else { return; }
        }
        var inner = node.message;
        if (typeof inner === "string") {
          try { inner = JSON.parse(inner); } catch (e) { inner = null; }
        }
        if (!inner || typeof inner !== "object") { return; }
        var type = String(inner.type || "");
        var text = String(inner.text || inner.content || "").replace(/\\s+/g, " ").trim();
        if (!text) { return; }
        if (type && !/shout/i.test(type)) { return; }
        var duration = Number(inner.displayDurationMs) || 30000;
        if (!isFinite(duration) || duration <= 0) { duration = 30000; }
        if (duration > 300000) { duration = 300000; }
        post({
          id: String(node.announcement_id || outer.announcement_id || ("ws-" + text.length + "-" + Math.floor(Date.now() / 20000))),
          message: text,
          senderName: String(node.sender_name || outer.sender_name || ""),
          durationMs: duration
        });
      } catch (e) {}
    }
    function tap(ws) {
      try {
        if (!ws || ws.__pgbTapped) { return; }
        ws.__pgbTapped = true;
        ws.addEventListener("message", function (ev) { try { handle(ev.data); } catch (e) {} });
      } catch (e) {}
    }
    function PatchedWS(url, protocols) {
      var ws = (protocols === undefined) ? new NativeWS(url) : new NativeWS(url, protocols);
      tap(ws);
      return ws;
    }
    PatchedWS.prototype = NativeWS.prototype;
    try {
      PatchedWS.CONNECTING = 0; PatchedWS.OPEN = 1; PatchedWS.CLOSING = 2; PatchedWS.CLOSED = 3;
    } catch (e) {}
    window.WebSocket = PatchedWS;
  } catch (e) {}
})();
`;

function __pgbInstallPageHook() {
  try {
    const fs = require("node:fs");
    const path = require("node:path");
    const electron = require("electron");
    const file = path.join(electron.app.getPath("userData"), "pgb-ws-hook.js");
    const body = 'try{require("electron").webFrame.executeJavaScript(' + JSON.stringify(__PGB_PAGE_HOOK__) + ');}catch(e){}';
    fs.writeFileSync(file, body, "utf8");
    const ses = electron.session.defaultSession;
    const list = ses.getPreloads();
    if (list.indexOf(file) < 0) { ses.setPreloads(list.concat([file])); }
    try { writeStartupLog("pgb page hook installed: " + file); } catch (e) {}
  } catch (e) {
    try { writeStartupLog("pgb page hook install failed.", e); } catch (e2) {}
  }
}

""";

        source = source[..insertAt] + helper + source[insertAt..];

        source = source.Replace(ReadyAnchor,
            ReadyAnchor +
            "    try { __pgbInstallPageHook(); } catch (e) { try { writeStartupLog(\"pgb page hook install failed.\", e); } catch (e2) {} }\n",
            StringComparison.Ordinal);

        var replacement =
            "  ipcMain2.handle(\"shout-popup:show\", async (event, payload) => {\n" +
            "    authorize(event);\n" +
            "    try {\n" +
            "      const __pgbReply = await __pgbForwardShout(payload);\n" +
            "      if (__pgbReply && __pgbReply.suppress) {\n" +
            "        try { log(\"Shout popup: forwarded to ClassIsland.\"); } catch (e) {}\n" +
            "        return { shown: true, forwarded: \"classisland\" };\n" +
            "      }\n" +
            "    } catch (e) {}\n";

        return source.Replace(HandlerAnchor, replacement, StringComparison.Ordinal);
    }

    private static (JsonNode Root, long BaseOffset) ReadHeader(byte[] archive)
    {
        var first = BinaryPrimitives.ReadUInt32LittleEndian(archive.AsSpan(0, 4));
        if (first != 4)
        {
            throw new InvalidOperationException("asar 头部格式异常。");
        }

        var stringLength = BinaryPrimitives.ReadUInt32LittleEndian(archive.AsSpan(12, 4));
        var json = Encoding.UTF8.GetString(archive, 16, (int)stringLength);
        var root = JsonNode.Parse(json) ?? throw new InvalidOperationException("asar 头部解析失败。");

        // 头部 JSON 后面会补 0 对齐到 4 字节，文件数据从对齐后的位置开始。
        // 1.3.2 的 JSON 长度是 140222（不是 4 的倍数），这里少算 2 字节会让所有文件读错位、整包写坏。
        var padded = (int)((stringLength + 3) / 4 * 4);
        return (root, 16 + padded);
    }

    private static long OffsetOf(JsonNode node) => long.Parse(node["offset"]!.GetValue<string>());

    private static long SizeOf(JsonNode node) => node["size"]!.GetValue<long>();

    private static JsonNode? FindEntry(JsonNode root, string path)
    {
        JsonNode? current = root;
        foreach (var part in path.Split('/'))
        {
            current = current?["files"]?[part];
            if (current == null)
            {
                return null;
            }
        }

        return current;
    }

    private static void Backup(string asarPath)
    {
        var backup = asarPath + ".bak";
        if (!File.Exists(backup))
        {
            File.Copy(asarPath, backup);
        }

        var stamped = asarPath + "." + DateTime.Now.ToString("yyyyMMddHHmmss") + ".bak";
        File.Copy(asarPath, stamped, overwrite: true);
    }

    private static void WriteArchive(string path, JsonNode root, byte[] archive, long baseOffset,
        string patchedContent)
    {
        var entries = new List<AsarEntry>();
        Collect(root, "", archive, baseOffset, entries);

        var patchedBytes = Encoding.UTF8.GetBytes(patchedContent);
        var ordered = entries.OrderBy(e => e.Offset).ToList();

        using var body = new MemoryStream();
        foreach (var entry in ordered)
        {
            var data = entry.Path == TargetEntry ? patchedBytes : entry.Bytes(archive, baseOffset);
            while (body.Length % 4 != 0)
            {
                body.WriteByte(0);
            }

            var newOffset = body.Length;
            body.Write(data, 0, data.Length);
            entry.Node["offset"] = newOffset.ToString();
            entry.Node["size"] = data.Length;

            // 1.3.2 的 asar 头部带 integrity（sha256），改过的文件不重算就会和内容对不上。
            if (entry.Node["integrity"] != null)
            {
                entry.Node["integrity"] = "sha256-" +
                                          Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(data));
            }
        }

        var json = root.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
        var jsonBytes = Encoding.UTF8.GetBytes(json);
        var padded = (jsonBytes.Length + 3) / 4 * 4;

        using var output = new MemoryStream();
        var head = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(0, 4), 4);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(4, 4), (uint)(padded + 8));
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(8, 4), (uint)(padded + 4));
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(12, 4), (uint)jsonBytes.Length);
        output.Write(head, 0, head.Length);
        output.Write(jsonBytes, 0, jsonBytes.Length);
        for (var i = jsonBytes.Length; i < padded; i++)
        {
            output.WriteByte(0);
        }

        body.Position = 0;
        body.CopyTo(output);

        // 先写临时文件并自检，全部通过才替换原 asar（原来直接覆盖，一旦算错就把批改邦写坏）。
        var temp = path + ".patching.tmp";
        File.WriteAllBytes(temp, output.ToArray());

        var check = File.ReadAllBytes(temp);
        var (checkRoot, checkBase) = ReadHeader(check);
        foreach (var entry in entries)
        {
            var expected = entry.Path == TargetEntry ? patchedBytes : entry.Bytes(archive, baseOffset);
            var node2 = FindEntry(checkRoot, entry.Path)
                        ?? throw new InvalidOperationException("写回校验失败：缺少 " + entry.Path);
            var size2 = SizeOf(node2);
            if (size2 != expected.Length ||
                !SliceEquals(check, checkBase + OffsetOf(node2), expected))
            {
                File.Delete(temp);
                throw new InvalidOperationException("写回校验失败：" + entry.Path +
                                                    " 与原文件不一致，已放弃写入，批改邦保持原样。");
            }
        }

        var entry2 = FindEntry(checkRoot, TargetEntry)
                     ?? throw new InvalidOperationException("写回校验失败：找不到入口文件。");
        var text = Encoding.UTF8.GetString(check, (int)(checkBase + OffsetOf(entry2)), (int)SizeOf(entry2));
        if (!text.Contains(Marker, StringComparison.Ordinal))
        {
            File.Delete(temp);
            throw new InvalidOperationException("写回校验失败：补丁内容未生效，已放弃写入。");
        }

        File.Move(temp, path, overwrite: true);
    }

    private static bool SliceEquals(byte[] source, long offset, byte[] expected)
    {
        if (offset < 0 || offset + expected.Length > source.Length)
        {
            return false;
        }

        for (var i = 0; i < expected.Length; i++)
        {
            if (source[offset + i] != expected[i])
            {
                return false;
            }
        }

        return true;
    }

    private sealed class AsarEntry
    {
        public required JsonNode Node { get; init; }
        public required string Path { get; init; }
        public required long Offset { get; init; }
        public required long Size { get; init; }
        private byte[]? _bytes;

        public byte[] Bytes(byte[] archive, long baseOffset)
        {
            return _bytes ??= Slice(archive, baseOffset + Offset, Size);
        }

        private static byte[] Slice(byte[] source, long offset, long size)
        {
            var buffer = new byte[size];
            Array.Copy(source, offset, buffer, 0, size);
            return buffer;
        }
    }

    private static void Collect(JsonNode node, string prefix, byte[] archive, long baseOffset,
        List<AsarEntry> output)
    {
        if (node["files"] is JsonObject dir)
        {
            foreach (var kv in dir)
            {
                Collect(kv.Value!, prefix.Length == 0 ? kv.Key : prefix + "/" + kv.Key, archive, baseOffset, output);
            }

            return;
        }

        if (node["offset"] == null || node["size"] == null)
        {
            Console.WriteLine("跳过无法识别的条目：" + prefix);
            return;
        }

        output.Add(new AsarEntry
        {
            Node = node,
            Path = prefix,
            Offset = OffsetOf(node),
            Size = SizeOf(node)
        });
    }

    private static bool IsRunning(string processName)
    {
        try
        {
            return System.Diagnostics.Process.GetProcesses()
                .Any(p => p.ProcessName.Equals(processName, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }
}

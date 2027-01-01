using System;
using System.Collections.Generic;
using System.Reflection;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Archipelago.MultiClient.Net;
using Archipelago.MultiClient.Net.Converters;
using Archipelago.MultiClient.Net.Helpers;
using Newtonsoft.Json;
using WebSocketSharp;

namespace ChronoArkAP.AP
{
    internal static class SocketTransportInjector
    {
        internal static void DisablePerMessageDeflate(object socketHelper)
        {
            try
            {
                if (socketHelper == null) return;
                Type helperType = socketHelper.GetType();
                const BindingFlags pflags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                object pws = null;
                foreach (FieldInfo pf in helperType.GetFields(pflags))
                {
                    if (typeof(System.Net.WebSockets.ClientWebSocket).IsAssignableFrom(pf.FieldType))
                    {
                        pws = pf.GetValue(socketHelper);
                        if (pws != null) break;
                    }
                }
                if (pws == null)
                {
                    foreach (PropertyInfo pp in helperType.GetProperties(pflags))
                    {
                        if (pp.PropertyType == typeof(System.Net.WebSockets.ClientWebSocket))
                        {
                            pws = pp.GetValue(socketHelper, null);
                            if (pws != null) break;
                        }
                    }
                }
                if (pws == null) return;
                PropertyInfo pddo = pws.GetType().GetProperty("DangerousDeflateOptions");
                if (pddo == null || !pddo.CanWrite) return;
                pddo.SetValue(pws, null, null);
            }
            catch (Exception ex)
            {
                Plugin.Log($"permessage-deflate disable failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        internal static void InjectWebSocketSharpTransport(ArchipelagoSession session, string host, int port) =>
            InjectWebSocketSharpTransport(session, host, port, !IsLocalHost(host));

        internal static void InjectWebSocketSharpTransport(ArchipelagoSession session, string host, int port, bool useSsl)
        {
            if (session == null) return;
            try
            {
                string scheme = useSsl ? "wss" : "ws";
                var uri = new Uri($"{scheme}://{host}:{port}");
                var helper = new WebSocketSharpSocketHelper(uri);
                object oldHelper = session.Socket;
                if (oldHelper == null)
                {
                    Plugin.Log("transport inject: no default socket helper instance found, keeping default transport");
                    return;
                }
                int replaced = ReplaceSocketReferences(session, oldHelper, helper);
                int mirrored = MirrorSocketEvents(oldHelper, helper);
                Plugin.Log($"transport inject: WebSocketSharp transport installed for {scheme}://{host}:{port} replaced={replaced} mirroredEvents={mirrored}");
            }
            catch (Exception ex)
            {
                Plugin.Log($"transport inject failed, keeping default transport: {ex}");
            }
        }

        internal static bool IsLocalHost(string host)
        {
            if (string.IsNullOrEmpty(host)) return true;
            return host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                || host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
                || host.Equals("::1", StringComparison.OrdinalIgnoreCase);
        }

        private static int ReplaceSocketReferences(object root, object oldValue, object newValue)
        {
            var queue = new Queue<object>();
            var seen = new HashSet<object>();
            queue.Enqueue(root);
            int replaced = 0;
            while (queue.Count > 0)
            {
                object current = queue.Dequeue();
                if (current == null || !seen.Add(current)) continue;
                var fields = new List<FieldInfo>();
                CollectAmcnInstanceFields(current.GetType(), fields);
                foreach (FieldInfo field in fields)
                {
                    object value;
                    try { value = field.GetValue(current); }
                    catch { continue; }
                    if (ReferenceEquals(value, oldValue))
                    {
                        try { field.SetValue(current, newValue); replaced++; }
                        catch { }
                        continue;
                    }
                    if (value != null && ShouldWalk(value.GetType())) queue.Enqueue(value);
                }
            }
            return replaced;
        }

        private static void CollectAmcnInstanceFields(Type type, List<FieldInfo> sink)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            Type currentType = type;
            while (currentType != null && currentType.Namespace != null && currentType.Namespace.StartsWith("Archipelago"))
            {
                try
                {
                    foreach (FieldInfo field in currentType.GetFields(flags)) sink.Add(field);
                }
                catch { }
                currentType = currentType.BaseType;
            }
        }

        private static bool ShouldWalk(Type type) =>
            type != null && type.IsClass && type.Namespace != null && type.Namespace.StartsWith("Archipelago");

        private static int MirrorSocketEvents(object oldHelper, WebSocketSharpSocketHelper newHelper)
        {
            string[] names = { "PacketReceived", "PacketsSent", "ErrorReceived", "SocketClosed", "SocketOpened" };
            int count = 0;
            foreach (string name in names)
            {
                List<Delegate> handlers = CollectEventHandlers(oldHelper, name);
                if (handlers.Count == 0) continue;
                var evt = typeof(IArchipelagoSocketHelper).GetEvent(name);
                if (evt == null) continue;
                MethodInfo addMethod = evt.GetAddMethod(false);
                if (addMethod == null) continue;
                foreach (Delegate handler in handlers)
                {
                    if (handler == null) continue;
                    try { addMethod.Invoke(newHelper, new object[] { handler }); count++; }
                    catch (Exception ex) { Plugin.Log($"event mirror failed for {name}: {ex.GetType().Name}"); }
                }
            }
            return count;
        }

        private static List<Delegate> CollectEventHandlers(object instance, string eventName)
        {
            var result = new List<Delegate>();
            if (instance == null) return result;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            Type type = instance.GetType();
            while (type != null)
            {
                try
                {
                    foreach (FieldInfo field in type.GetFields(flags))
                    {
                        if (!typeof(Delegate).IsAssignableFrom(field.FieldType)) continue;
                        if (field.Name.IndexOf(eventName, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        object value;
                        try { value = field.GetValue(instance); }
                        catch { continue; }
                        if (!(value is Delegate handler)) continue;
                        foreach (Delegate single in FlattenHandlers(handler)) result.Add(single);
                    }
                }
                catch { }
                type = type.BaseType;
            }
            return result;
        }

        private static Delegate[] FlattenHandlers(Delegate handler) =>
            handler is MulticastDelegate multi ? multi.GetInvocationList() : new[] { handler };
    }

    internal sealed class WebSocketSharpSocketHelper : IArchipelagoSocketHelper
    {
        private static readonly JsonConverter[] ConverterArray =
        {
            (JsonConverter)(object)new ArchipelagoPacketConverter(),
        };

        private readonly WebSocket _ws;
        private TaskCompletionSource<bool> _connectTcs;

        public WebSocketSharpSocketHelper(Uri uri)
        {
            Uri = new Uri(uri.ToString());
            _ws = new WebSocket(uri.ToString()) { Compression = CompressionMethod.None };
            EnableTls12(_ws);
            _ws.OnOpen += HandleOpen;
            _ws.OnMessage += HandleMessage;
            _ws.OnError += HandleError;
            _ws.OnClose += HandleClose;
        }

        public Uri Uri { get; private set; }

        private static void EnableTls12(WebSocket ws)
        {
            try
            {
                if (ws == null || !ws.IsSecure) return;
                var ssl = ws.SslConfiguration;
                if (ssl == null) return;
                ssl.EnabledSslProtocols = SslProtocols.Tls12;
            }
            catch (Exception ex)
            {
                Plugin.Log($"tls 1.2 opt-in failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        public event ArchipelagoSocketHelperDelagates.PacketReceivedHandler PacketReceived;
        public event ArchipelagoSocketHelperDelagates.PacketsSentHandler PacketsSent;
        public event ArchipelagoSocketHelperDelagates.ErrorReceivedHandler ErrorReceived;
        public event ArchipelagoSocketHelperDelagates.SocketClosedHandler SocketClosed;
        public event ArchipelagoSocketHelperDelagates.SocketOpenedHandler SocketOpened;

        public bool Connected
        {
            get
            {
                try
                {
                    var state = _ws.ReadyState;
                    return state == WebSocketState.Open || state == WebSocketState.Closing;
                }
                catch { return false; }
            }
        }

        public Task ConnectAsync()
        {
            var tcs = new TaskCompletionSource<bool>();
            _connectTcs = tcs;
            try { _ws.ConnectAsync(); }
            catch (Exception ex) { tcs.TrySetException(ex); }
            return tcs.Task;
        }

        public Task DisconnectAsync()
        {
            try { _ws.Close(); }
            catch (Exception ex) { ReportError(ex); }
            return Task.CompletedTask;
        }

        public void SendPacket(ArchipelagoPacketBase packet) =>
            SendMultiplePackets(new List<ArchipelagoPacketBase> { packet });

        public void SendMultiplePackets(List<ArchipelagoPacketBase> packets)
        {
            var payload = JsonConvert.SerializeObject((object)packets);
            _ws.Send(payload);
            RaisePacketsSent(packets);
        }

        public void SendMultiplePackets(params ArchipelagoPacketBase[] packets) =>
            SendMultiplePackets(new List<ArchipelagoPacketBase>(packets ?? Array.Empty<ArchipelagoPacketBase>()));

        public Task SendPacketAsync(ArchipelagoPacketBase packet)
        {
            SendPacket(packet);
            return Task.CompletedTask;
        }

        public Task SendMultiplePacketsAsync(List<ArchipelagoPacketBase> packets)
        {
            SendMultiplePackets(packets);
            return Task.CompletedTask;
        }

        public Task SendMultiplePacketsAsync(params ArchipelagoPacketBase[] packets)
        {
            SendMultiplePackets(packets);
            return Task.CompletedTask;
        }

        private void HandleOpen(object sender, EventArgs e)
        {
            Interlocked.Exchange(ref _connectTcs, null)?.TrySetResult(true);
            SocketOpened?.Invoke();
        }

        private void HandleMessage(object sender, MessageEventArgs e)
        {
            try
            {
                var handler = PacketReceived;
                if (handler == null || e == null) return;
                string message = e.RawData != null && e.RawData.Length > 0
                    ? Encoding.UTF8.GetString(e.RawData)
                    : e.Data;
                if (string.IsNullOrEmpty(message)) return;
                var packets = JsonConvert.DeserializeObject<List<ArchipelagoPacketBase>>(message, ConverterArray);
                if (packets == null) return;
                foreach (var packet in packets)
                {
                    if (packet != null) handler(packet);
                }
            }
            catch (Exception ex) { ReportError(ex); }
        }

        private void HandleError(object sender, ErrorEventArgs e)
        {
            Exception ex = null;
            if (e != null)
            {
                ex = e.Exception ?? new Exception(e.Message);
            }
            ReportError(ex);
        }

        private void HandleClose(object sender, CloseEventArgs e)
        {
            Interlocked.Exchange(ref _connectTcs, null)?.TrySetCanceled();
            var handler = SocketClosed;
            if (handler == null) return;
            string reason = "closed";
            try
            {
                if (e != null) reason = $"code={e.Code} clean={e.WasClean} reason={e.Reason ?? ""}";
            }
            catch { }
            handler(reason);
        }

        private void RaisePacketsSent(List<ArchipelagoPacketBase> packets)
        {
            if (packets != null) PacketsSent?.Invoke(packets.ToArray());
        }

        private void ReportError(Exception ex)
        {
            try { ErrorReceived?.Invoke(ex, ex?.Message ?? ""); }
            catch { }
        }
    }
}

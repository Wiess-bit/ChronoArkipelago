using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using Archipelago.MultiClient.Net;
using Archipelago.MultiClient.Net.Enums;
using Archipelago.MultiClient.Net.Packets;
using ChronoArkAP.Bridge;
using Newtonsoft.Json.Linq;

namespace ChronoArkAP.AP
{
    internal sealed class APConnection : IDisposable
    {
        internal const string DefaultUrl = "ws://localhost:38281";

        private static readonly Version ApVersion = new Version(0, 6, 9);
        private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(5);

        private Thread _thread;
        private volatile bool _running;
        private volatile bool _paused;
        private volatile bool _closingByUser;
        private volatile ArchipelagoSession _session;
        private volatile bool _storeReady;
        private readonly AutoResetEvent _reconnectSignal = new AutoResetEvent(false);
        private readonly AutoResetEvent _connectionLost = new AutoResetEvent(false);
        private bool _lastFailed;
        private int _consecutiveFailures;
        private const int MaxConsecutiveFailures = 3;
        private const string GiveUpMessage = "Connection timed out after 3 attempts. Reconnect manually.";

        public string Url { get; set; } = DefaultUrl;
        public string SlotName { get; set; } = "Player";
        public string Password { get; set; } = "";
        public string Seed { get; set; } = "";
        public string GameName { get; set; } = "Chrono Ark";
        public bool IsConnected { get; private set; }

        public string AuthenticatedSlotName => string.IsNullOrEmpty(_authenticatedSlotName) ? SlotName : _authenticatedSlotName;
        private string _authenticatedSlotName;

        public event Action<string> OnPrint;
        public event Action<ReceivedItemsMessage> OnItems;

        private static APConnection _current;
        private static readonly Dictionary<long, int> _scoutOwner = new Dictionary<long, int>();
        private static readonly Dictionary<int, string> _slotNames = new Dictionary<int, string>();
        private static readonly Dictionary<long, int> _scoutItemFlags = new Dictionary<long, int>();
        private static readonly Dictionary<long, string> _scoutItemNames = new Dictionary<long, string>();
        private static readonly object _staticLock = new object();
        private static int _ownSlotId = -1;

        internal static APConnection Current => _current;
        internal static int OwnSlotId => _ownSlotId;

        internal static bool TryGetScoutOwner(long locationId, out int slot)
        {
            lock (_staticLock) return _scoutOwner.TryGetValue(locationId, out slot);
        }

        internal static string GetSlotName(int slot)
        {
            lock (_staticLock)
            {
                return slot >= 0 && _slotNames.TryGetValue(slot, out var name) ? name : null;
            }
        }

        private static void RegisterScoutResult(long locationId, int ownerSlot, string ownerName, string itemName, int itemFlags)
        {
            lock (_staticLock)
            {
                _scoutOwner[locationId] = ownerSlot;
                if (ownerSlot >= 0 && !string.IsNullOrEmpty(ownerName)) _slotNames[ownerSlot] = ownerName;
                if (!string.IsNullOrEmpty(itemName)) _scoutItemNames[locationId] = itemName;
                _scoutItemFlags[locationId] = itemFlags;
            }
        }

        internal static bool TryGetScoutItemInfo(long locationId, out string itemName, out int itemFlags)
        {
            lock (_staticLock)
            {
                _scoutItemNames.TryGetValue(locationId, out itemName);
                itemFlags = _scoutItemFlags.TryGetValue(locationId, out int flags) ? flags : 0;
                return !string.IsNullOrEmpty(itemName) || flags != 0;
            }
        }

        private static void ResetScoutState(int ownSlot, string ownName)
        {
            lock (_staticLock)
            {
                _scoutOwner.Clear();
                _slotNames.Clear();
                _scoutItemFlags.Clear();
                _scoutItemNames.Clear();
                if (ownSlot >= 0 && !string.IsNullOrEmpty(ownName)) _slotNames[ownSlot] = ownName;
            }
        }

        public event Action<bool, string> OnConnectionStatus;

        private void ReportSuccess(string message)
        {
            _lastFailed = false;
            _consecutiveFailures = 0;
            try { OnConnectionStatus?.Invoke(true, message); } catch { }
        }

        private void ReportFailure(string message)
        {
            if (_lastFailed) return;
            _lastFailed = true;
            try { OnConnectionStatus?.Invoke(false, message); } catch { }
        }

        public void Start()
        {
            if (_thread != null && _thread.IsAlive)
            {
                _consecutiveFailures = 0;
                _lastFailed = false;
                _paused = false;
                _closingByUser = true;
                _reconnectSignal.Set();
                DisconnectCurrentSession();
                return;
            }
            _consecutiveFailures = 0;
            _lastFailed = false;
            _paused = false;
            _running = true;
            _thread = new Thread(RunLoop) { IsBackground = true, Name = "APConnection" };
            _thread.Start();
        }

        public void Stop()
        {
            _paused = true;
            _closingByUser = true;
            IsConnected = false;
            _reconnectSignal.Set();
            DisconnectCurrentSession();
        }

        private void DisconnectCurrentSession()
        {
            var session = _session;
            if (session == null) return;
            try { session.Socket.DisconnectAsync(); } catch { }
        }

        private void RunLoop()
        {
            while (_running)
            {
                if (_paused)
                {
                    _reconnectSignal.WaitOne(ReconnectDelay);
                    continue;
                }
                if (_consecutiveFailures >= MaxConsecutiveFailures)
                {
                    Plugin.Log($"{_consecutiveFailures} consecutive connection failures; reconnect manually");
                    _paused = true;
                    IsConnected = false;
                    try { OnConnectionStatus?.Invoke(false, GiveUpMessage); } catch { }
                    continue;
                }
                try
                {
                    ConnectAndListen();
                }
                catch (Exception ex)
                {
                    if (!Plugin.IsQuitting)
                    {
                        Plugin.Log($"connection error: {ex}");
                        bool expected = _closingByUser;
                        _closingByUser = false;
                        if (!expected)
                        {
                            string suffix = string.IsNullOrEmpty(ex.Message) ? "" : $": {ex.Message}";
                            ReportFailure($"Connection failed: {ex.GetType().Name}{suffix}");
                        }
                        _consecutiveFailures++;
                        if (_consecutiveFailures >= MaxConsecutiveFailures)
                        {
                            Plugin.Log($"{_consecutiveFailures} consecutive connection failures; reconnect manually");
                            _paused = true;
                            IsConnected = false;
                            try { OnConnectionStatus?.Invoke(false, GiveUpMessage); } catch { }
                        }
                    }
                    else
                    {
                        _connectionLost.Set();
                    }
                }
                IsConnected = false;
                if (!_running) break;
                _reconnectSignal.WaitOne(ReconnectDelay);
            }
        }

        private enum ConnectOutcome
        {
            Connected,
            RetryAsPlaintext,
            Fatal
        }

        private void ConnectAndListen()
        {
            ParseUrl(Url, out string host, out int port, out bool useSsl, out bool sslForced);

            var outcome = TryEstablishConnection(host, port, useSsl);
            if (outcome == ConnectOutcome.RetryAsPlaintext && useSsl && !sslForced)
            {
                Plugin.Log($"tls transport failed for {host}:{port}; retrying with plaintext ws://");
                useSsl = false;
                outcome = TryEstablishConnection(host, port, useSsl);
            }
            if (outcome != ConnectOutcome.Connected) return;
        }

        private ConnectOutcome TryEstablishConnection(string host, int port, bool useSsl)
        {
            string scheme = useSsl ? "wss://" : "ws://";
            Plugin.Log($"connecting to {scheme}{host}:{port} as {SlotName}");
            var session = ArchipelagoSessionFactory.CreateSession(host, port);
            SocketTransportInjector.InjectWebSocketSharpTransport(session, host, port, useSsl);
            SocketTransportInjector.DisablePerMessageDeflate(session.Socket);
            _session = session;
            _connectionLost.Reset();
            _storeReady = false;

            session.Socket.SocketClosed += reason =>
            {
                if (!Plugin.IsQuitting) Plugin.Log($"socket closed: {reason}");
                _connectionLost.Set();
            };
            session.Socket.ErrorReceived += (ex, message) =>
            {
                if (!Plugin.IsQuitting)
                    Plugin.Log($"socket error: {ex?.GetType().Name}: {message}");
            };
            session.Items.ItemReceived += helper => { if (_storeReady) EmitReceivedItems(); };
            session.MessageLog.OnMessageReceived += lm =>
            {
                if (lm == null) return;
                try { OnPrint?.Invoke(lm.ToString()); } catch { }
            };

            LoginResult result;
            try
            {
                result = session.TryConnectAndLogin(GameName, SlotName, ItemsHandlingFlags.AllItems,
                    ApVersion, null, Guid.NewGuid().ToString(),
                    string.IsNullOrEmpty(Password) ? null : Password, true);
            }
            catch (Exception ex)
            {
                result = new LoginFailure(ex.Message);
            }

            if (!result.Successful)
            {
                var failure = result as LoginFailure;
                string detail = failure != null && failure.Errors != null && failure.Errors.Length > 0
                    ? string.Join("; ", failure.Errors) : "login refused";
                Plugin.Log($"login failed: {detail}");
                _session = null;
                bool expected = _closingByUser;
                _closingByUser = false;
                if (!expected) ReportFailure($"Login refused: {detail}");
                _consecutiveFailures++;
                bool fatal = false;
                if (failure?.ErrorCodes != null)
                {
                    foreach (var code in failure.ErrorCodes)
                    {
                        if (code == ConnectionRefusedError.InvalidSlot || code == ConnectionRefusedError.InvalidPassword)
                        {
                            _consecutiveFailures = MaxConsecutiveFailures;
                            fatal = true;
                            break;
                        }
                    }
                }
                if (_consecutiveFailures >= MaxConsecutiveFailures)
                {
                    Plugin.Log($"{_consecutiveFailures} consecutive login failures; reconnect manually");
                    _paused = true;
                    IsConnected = false;
                    try { OnConnectionStatus?.Invoke(false, fatal ? $"Login refused: {detail}" : GiveUpMessage); } catch { }
                }
                return _consecutiveFailures >= MaxConsecutiveFailures ? ConnectOutcome.Fatal : ConnectOutcome.RetryAsPlaintext;
            }

            var success = (LoginSuccessful)result;
            _authenticatedSlotName = SlotName;
            try
            {
                var me = session.Players.ActivePlayer;
                if (me != null && !string.IsNullOrEmpty(me.Name)) _authenticatedSlotName = me.Name;
            }
            catch { }

            IsConnected = true;

            string serverSeed = "";
            try { serverSeed = session.RoomState?.Seed ?? ""; }
            catch (Exception ex) { Plugin.Log($"could not read room seed: {ex.Message}"); }
            if (!string.IsNullOrEmpty(serverSeed)) Seed = serverSeed.Trim();

            string seedText = string.IsNullOrEmpty(Seed) ? "(none)" : Seed;
            string seedOrigin = string.IsNullOrEmpty(serverSeed) ? "" : " (server-provided)";
            Plugin.Log($"authenticated: slot={_authenticatedSlotName} team={success.Team} seed={seedText}{seedOrigin}");

            SaveStore.OnConnected(Url, AuthenticatedSlotName, Seed);

            _storeReady = true;
            EmitReceivedItems();

            _current = this;
            try { _ownSlotId = session.ConnectionInfo.Slot; } catch { _ownSlotId = -1; }
            ResetScoutState(_ownSlotId, AuthenticatedSlotName);
            APTables.SetCheckShuffleSeed(Seed, AuthenticatedSlotName);
            RegisterPoolSlotIds(ToJToken(success.SlotData));
            PrescoutLocations(session);

            FriendshipTracker.ConfigureFromSlotData(ToJToken(success.SlotData));
            try
            {
                var names = new List<string>();
                if (success.SlotData != null && success.SlotData.TryGetValue("starting_investigators", out var startListRaw) &&
                    startListRaw is IEnumerable enumerable && !(startListRaw is string))
                {
                    foreach (object entry in enumerable)
                    {
                        string name = Convert.ToString(entry);
                        if (!string.IsNullOrEmpty(name)) names.Add(name);
                    }
                }
                if (names.Count == 0 && success.SlotData != null &&
                    success.SlotData.TryGetValue("starting_investigator", out var startRaw))
                {
                    string single = Convert.ToString(startRaw);
                    if (!string.IsNullOrEmpty(single)) names.Add(single);
                }
                ItemBridge.ArmStartingInvestigatorFallbacks(names);
            }
            catch (Exception ex) { Plugin.Log($"could not read starting investigator(s) from slot_data: {ex.Message}"); }
            ReportSuccess($"Connected to Archipelago as {_authenticatedSlotName}");

            _connectionLost.WaitOne(Timeout.Infinite);
            return ConnectOutcome.Connected;
        }

        private void PrescoutLocations(ArchipelagoSession session)
        {
            try
            {
                var ids = new List<int>();
                APTables.AddAllLocationIds(ids);
                if (ids.Count == 0)
                {
                    Plugin.Log("pre-scout: no AP location ids known; placeholder fallback stays active");
                    return;
                }
                var longs = ids.ConvertAll(i => (long)i).ToArray();
                var task = session.Locations.ScoutLocationsAsync(longs);
                if (!task.Wait(TimeSpan.FromSeconds(15)))
                {
                    Plugin.Log("pre-scout: timed out after 15s; placeholder fallback stays active");
                    return;
                }
                var info = task.Result;
                int resolved = 0;
                foreach (var kv in info)
                {
                    var scouted = kv.Value;
                    int ownerSlot = scouted?.Player?.Slot ?? -1;
                    string ownerName = scouted?.Player?.Name;
                    string itemName = !string.IsNullOrEmpty(scouted?.ItemDisplayName) ? scouted.ItemDisplayName : null;
                    int itemFlags = scouted != null ? (int)scouted.Flags : 0;
                    RegisterScoutResult(kv.Key, ownerSlot, ownerName, itemName, itemFlags);
                    resolved++;
                }
                Plugin.Log($"pre-scout: {resolved}/{ids.Count} locations resolved; own slot={_ownSlotId}");
            }
            catch (Exception ex)
            {
                Plugin.Log($"pre-scout failed: {ex.Message}; placeholder fallback stays active");
            }
        }

        private static void RegisterPoolSlotIds(JToken slotData)
        {
            try
            {
                if (slotData != null) WorldFlagManager.ConfigureFromSlotData(slotData);
                WorldFlagManager.SyncNowData();
            }
            catch (Exception ex)
            {
                Plugin.Log($"[world flags] ConfigureFromSlotData failed: {ex.Message}");
            }

            try
            {
                if (slotData == null) return;
                var token = slotData["item_pool_slot_ids"] ?? slotData["pool_slot_ids"];
                if (token == null)
                {
                    Plugin.Log("[pool slots] slot_data has no pool slot ids; pool slot checks disabled");
                    return;
                }
                var arr = token as JArray;
                if (arr == null)
                {
                    try { arr = JArray.Parse(token.ToString()); }
                    catch { arr = null; }
                }
                if (arr == null)
                {
                    Plugin.Log("[pool slots] could not parse pool slot ids");
                    return;
                }
                var ids = new List<int>();
                foreach (var t in arr)
                {
                    try { ids.Add(t.Value<int>()); } catch { }
                }
                APTables.SetPoolSlotIds(ids);
            }
            catch (Exception ex)
            {
                Plugin.Log($"[pool slots] registration failed: {ex.Message}");
            }

            try
            {
                var picks = slotData?["starting_storage_picks"];
                if (picks != null && int.TryParse(picks.ToString(), out var cap) && cap > 0)
                {
                    StartStorage.ConfigurePicksCap(cap);
                    Plugin.Log($"[storage] per-run claim cap from slot_data: {cap}");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log($"[storage] starting_storage_picks parse failed: {ex.Message}");
            }

            try
            {
                var shopToken = slotData?["shop_checks"];
                if (shopToken != null)
                {
                    if (bool.TryParse(shopToken.ToString(), out var enabled))
                    {
                        APTables.SetShopChecksEnabled(enabled);
                        Plugin.Log($"[shop checks] slot_data shop_checks = {enabled}");
                    }
                    else
                    {
                        Plugin.Log($"[shop checks] unrecognized shop_checks value: {shopToken}");
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log($"[shop checks] slot_data parse failed: {ex.Message}");
            }

            try
            {
                if (slotData != null)
                {
                    var keys = ParseStringList(slotData["lab_skill_keys"]);
                    if (keys == null)
                    {
                        APTables.SetLabSkillKeys(null, null);
                        Plugin.Log("[lab skills] slot_data has no usable lab_skill_keys; shuffle disabled");
                    }
                    else
                    {
                        var lucy = ParseStringList(slotData["lab_skill_keys_lucy"]);
                        var pub = ParseStringList(slotData["lab_skill_keys_public"]);
                        if (lucy == null || pub == null)
                        {
                            Plugin.Log($"[lab skills] routing split missing; all keys route to LucySkillKey");
                        }
                        APTables.SetLabSkillKeys(keys, pub);
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log($"[lab skills] slot_data parse failed: {ex.Message}");
            }

            try
            {
                ItemBridge.ReevaluateGoalOnConnect();
            }
            catch (Exception ex)
            {
                Plugin.Log($"[goal] connect-time goal re-evaluation failed: {ex.Message}");
            }
        }

        private static List<string> ParseStringList(JToken token)
        {
            if (token == null) return null;
            var arr = token as JArray;
            if (arr == null)
            {
                try { arr = JArray.Parse(token.ToString()); }
                catch { return null; }
            }
            if (arr == null) return null;
            var result = new List<string>();
            foreach (var t in arr)
            {
                var s = t.Value<string>();
                if (!string.IsNullOrEmpty(s)) result.Add(s);
            }
            return result;
        }

        private static void ParseUrl(string url, out string host, out int port, out bool useSsl, out bool sslForced)
        {
            host = "localhost";
            port = 38281;
            useSsl = false;
            sslForced = false;
            if (string.IsNullOrEmpty(url)) return;

            string s = url.Trim();
            string scheme = null;
            int sep = s.IndexOf("://", StringComparison.Ordinal);
            if (sep >= 0)
            {
                scheme = s.Substring(0, sep).Trim().ToLowerInvariant();
                s = s.Substring(sep + 3);
            }
            int slash = s.IndexOf('/');
            if (slash >= 0) s = s.Substring(0, slash);
            int colon = s.LastIndexOf(':');
            if (colon >= 0)
            {
                if (int.TryParse(s.Substring(colon + 1), out var p) && p > 0 && p < 65536) port = p;
                s = s.Substring(0, colon);
            }
            if (s.Length > 0) host = s;

            if (scheme == "wss")
            {
                useSsl = true;
                sslForced = true;
            }
            else if (scheme == "ws")
            {
                useSsl = false;
                sslForced = true;
            }
            else
            {
                useSsl = !SocketTransportInjector.IsLocalHost(host);
            }
        }

        private static JToken ToJToken(Dictionary<string, object> data)
        {
            if (data == null) return null;
            var obj = new JObject();
            foreach (var kv in data)
            {
                JToken token;
                if (kv.Value is JToken jt) token = jt;
                else
                {
                    try { token = kv.Value == null ? JValue.CreateNull() : new JValue(kv.Value); }
                    catch { token = JValue.CreateNull(); }
                }
                obj[kv.Key] = token;
            }
            return obj;
        }

        private void EmitReceivedItems()
        {
            var session = _session;
            if (session == null) return;
            var items = new List<int>();
            var senders = new List<int>();
            try
            {
                while (session.Items.Any())
                {
                    var info = session.Items.DequeueItem();
                    if (info == null) break;
                    items.Add(checked((int)info.ItemId));
                    senders.Add(info.Player?.Slot ?? -1);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log($"item drain failed: {ex.Message}");
            }
            if (items.Count > 0)
            {
                int totalReceived = session.Items.AllItemsReceived.Count;
                int batchIndex = Math.Max(0, totalReceived - items.Count);
                Plugin.Log($"received {items.Count} item(s), batch index {batchIndex}");
                try { OnItems?.Invoke(new ReceivedItemsMessage { Index = batchIndex, Items = items, Senders = senders }); }
                catch (Exception ex) { Plugin.Log($"OnItems listener failed: {ex.Message}"); }
            }
        }

        // sends [{"cmd":"StatusUpdate","status":30}] so the server marks the slot's goal as reached
        public void SendGoalAchieved()
        {
            var session = _session;
            if (session == null || !session.Socket.Connected) return;
            try
            {
                session.Socket.SendPacket(new StatusUpdatePacket { Status = ArchipelagoClientState.ClientGoal });
                Plugin.Log("goal achieved: sent StatusUpdate CLIENT_GOAL");
            }
            catch (Exception ex)
            {
                Plugin.Log($"goal status send failed: {ex.Message}");
            }
        }

        public bool SendLocationChecks(IList<int> locationIds)
        {
            if (locationIds == null || locationIds.Count == 0) return true;
            var session = _session;
            if (session == null || !session.Socket.Connected) return false;
            var ids = new long[locationIds.Count];
            for (int i = 0; i < locationIds.Count; i++) ids[i] = locationIds[i];
            try
            {
                session.Locations.CompleteLocationChecks(ids);
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log($"location check send failed: {ex}");
                return false;
            }
        }

        public void Dispose() => Stop();
    }
}

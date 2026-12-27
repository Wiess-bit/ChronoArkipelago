using System.Collections.Generic;
using Newtonsoft.Json;

namespace ChronoArkAP.AP
{
    internal sealed class ReceivedItemsMessage
    {
        [JsonProperty("index")] public int Index { get; set; }
        [JsonProperty("items")] public List<int> Items { get; set; }

        [JsonProperty("senders")] public List<int> Senders { get; set; }
    }
}

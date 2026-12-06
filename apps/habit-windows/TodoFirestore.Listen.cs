using System.IO;
using System.Net.Http;
using System.Text.Json;
using Google.Cloud.Firestore.V1;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;

namespace ProPig.Habits;

internal sealed partial class TodoFirestore
{
    internal sealed class WatchState : FirestoreCollectionWatch.Cursor
    {
        internal WatchState() : base(new(Tasks, 1, Descending: true), new(Categories, 2, Descending: false)) { }
    }

    internal Task WatchAsync(WatchState state, Func<List<QuickTodo>, List<QuickTodoCategory>, DateTimeOffset, bool> receive,
        Action heartbeat, CancellationToken cancel) =>
        WatchAsync(state, (tasks, categories, time) => Task.FromResult(receive(tasks, categories, time)), heartbeat, cancel);

    internal Task WatchAsync(WatchState state, Func<List<QuickTodo>, List<QuickTodoCategory>, DateTimeOffset, Task<bool>> receive,
        Action heartbeat, CancellationToken cancel) => WithTokenAsync(async bearer =>
        {
            await FirestoreCollectionWatch.ListenAsync(origin, database, UserName, bearer, listenHandler, state, Check,
                (collections, read) => receive(ReadCollection(collections[1], (id, fields) => ReadTask(id, fields)),
                    ReadCollection(collections[2], ReadCategory), read), heartbeat, cancel);
            return true;
        }, cancel);

    private static List<T> ReadCollection<T>(IReadOnlyDictionary<string, Document> documents,
        Func<string, JsonElement, T?> parse) where T : class
    {
        var result = new List<T>();
        foreach (var (id, doc) in documents)
        {
            using var json = JsonDocument.Parse(JsonFormatter.Default.Format(doc));
            if (parse(id, Field(json.RootElement, "fields")) is { } item) result.Add(item);
        }
        return result;
    }
}

internal static class FirestoreCollectionWatch
{
    internal sealed record TargetSpec(string Collection, int Id, bool Descending);

    internal sealed class WatchTarget(TargetSpec spec)
    {
        internal string Collection => spec.Collection;
        internal int Id => spec.Id;
        internal bool Descending => spec.Descending;
        internal Dictionary<string, Document> Docs { get; set; } = new(StringComparer.Ordinal);
        internal ByteString Token { get; set; } = ByteString.Empty;
        internal Timestamp? Time { get; set; }
        internal void Reset() { Docs.Clear(); Token = ByteString.Empty; Time = null; }
    }

    internal class Cursor(params TargetSpec[] specs)
    {
        internal WatchTarget[] Targets { get; } = specs.Select(spec => new WatchTarget(spec)).ToArray();
        internal void Reset() { foreach (var target in Targets) target.Reset(); }
    }

    private sealed class StreamTarget(WatchTarget cursor)
    {
        internal Dictionary<string, Document> Docs { get; } = new(cursor.Docs, StringComparer.Ordinal);
        internal ByteString Token { get; set; } = cursor.Token;
        internal bool Current { get; set; }
    }

    internal static async Task ListenAsync(string origin, string database, string userName, string bearer,
        Func<HttpMessageHandler>? listenHandler, Cursor state, Action<CancellationToken> check,
        Func<Dictionary<int, IReadOnlyDictionary<string, Document>>, DateTimeOffset, Task<bool>> receive,
        Action heartbeat, CancellationToken cancel)
    {
        check(cancel);
        using var channel = FirestoreWatch.Channel(origin, listenHandler);
        using var call = FirestoreWatch.Listen(channel, database, bearer, cancel);
        var streams = state.Targets.ToDictionary(cursor => cursor.Id, cursor => new StreamTarget(cursor));
        foreach (var cursor in state.Targets)
        {
            var target = new Target
            {
                TargetId = cursor.Id,
                Query = new Target.Types.QueryTarget { Parent = userName, StructuredQuery = new StructuredQuery
                {
                    From = { new StructuredQuery.Types.CollectionSelector { CollectionId = cursor.Collection } },
                    OrderBy = { new StructuredQuery.Types.Order { Field = new StructuredQuery.Types.FieldReference { FieldPath = "createdAt" },
                        Direction = cursor.Descending ? StructuredQuery.Types.Direction.Descending : StructuredQuery.Types.Direction.Ascending } }
                } }
            };
            if (cursor.Time != null)
            {
                if (cursor.Token.IsEmpty) target.ReadTime = cursor.Time;
                else target.ResumeToken = cursor.Token;
                target.ExpectedCount = cursor.Docs.Count;
            }
            await call.RequestStream.WriteAsync(new ListenRequest { Database = database, AddTarget = target });
        }
        var publish = true;
        while (await call.ResponseStream.MoveNext(cancel))
        {
            check(cancel);
            var response = call.ResponseStream.Current;
            if (response.DocumentChange is { } change)
            {
                foreach (var id in change.TargetIds.Where(streams.ContainsKey))
                {
                    streams[id].Docs[change.Document.Name] = change.Document;
                    publish = true;
                }
                foreach (var id in change.RemovedTargetIds.Where(streams.ContainsKey))
                    publish |= streams[id].Docs.Remove(change.Document.Name);
            }
            else if (response.DocumentDelete is { } deletion)
            {
                foreach (var id in deletion.RemovedTargetIds.Where(streams.ContainsKey))
                    publish |= streams[id].Docs.Remove(deletion.Document);
            }
            else if (response.DocumentRemove is { } removal)
            {
                foreach (var id in removal.RemovedTargetIds.Where(streams.ContainsKey))
                    publish |= streams[id].Docs.Remove(removal.Document);
            }
            else if (response.Filter is { } filter && streams.TryGetValue(filter.TargetId, out var stream) && filter.Count != stream.Docs.Count)
            {
                state.Targets.Single(cursor => cursor.Id == filter.TargetId).Reset();
                throw new InvalidDataException("Firestore watch requires a fresh target.");
            }
            else if (response.TargetChange is { } status)
            {
                var ids = status.TargetIds.Count == 0 ? streams.Keys.AsEnumerable() : status.TargetIds.Where(streams.ContainsKey);
                foreach (var id in ids)
                {
                    var item = streams[id];
                    if (status.TargetChangeType == TargetChange.Types.TargetChangeType.Remove)
                    {
                        var code = status.Cause?.Code ?? 0;
                        throw new RpcException(new Status(code == 0 ? StatusCode.Unavailable : (StatusCode)code, "Firestore watch ended."));
                    }
                    if (status.TargetChangeType == TargetChange.Types.TargetChangeType.Reset)
                    {
                        item.Current = false;
                        item.Docs.Clear();
                        item.Token = ByteString.Empty;
                        state.Targets.Single(cursor => cursor.Id == id).Reset();
                        publish = true;
                    }
                    if (status.TargetChangeType == TargetChange.Types.TargetChangeType.Current) item.Current = true;
                    if (!status.ResumeToken.IsEmpty) item.Token = status.ResumeToken;
                }

                // The watch sends a global read time when all active targets describe one server snapshot.
                if (status.TargetIds.Count != 0 || status.ReadTime == null || streams.Values.Any(item => !item.Current)) continue;
                var read = new DateTimeOffset(status.ReadTime.ToDateTime());
                if (publish)
                {
                    var collections = state.Targets.ToDictionary(cursor => cursor.Id,
                        cursor => ReadCollection(userName, cursor, streams[cursor.Id]));
                    if (!await receive(collections, read)) continue;
                    check(cancel);
                }
                heartbeat();
                foreach (var cursor in state.Targets)
                {
                    var item = streams[cursor.Id];
                    if (publish) cursor.Docs = new(item.Docs, StringComparer.Ordinal);
                    cursor.Token = item.Token;
                    cursor.Time = status.ReadTime;
                }
                publish = false;
            }
        }
        check(cancel);
        throw new RpcException(new Status(StatusCode.Unavailable, "Firestore watch closed."));
    }

    private static IReadOnlyDictionary<string, Document> ReadCollection(string userName, WatchTarget cursor, StreamTarget stream)
    {
        var prefix = $"{userName}/{cursor.Collection}/";
        var result = new Dictionary<string, Document>(StringComparer.Ordinal);
        foreach (var doc in stream.Docs.Values)
        {
            if (!doc.Name.StartsWith(prefix, StringComparison.Ordinal) || !TodoFirestore.ValidId(doc.Name[prefix.Length..]))
                throw new InvalidDataException("Unexpected Firestore watch document.");
            result.Add(doc.Name[prefix.Length..], doc);
        }
        return result;
    }
}

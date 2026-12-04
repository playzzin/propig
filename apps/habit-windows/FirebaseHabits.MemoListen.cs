using System.IO;
using System.Net.Http;
using System.Text.Json;
using Google.Cloud.Firestore.V1;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Grpc.Net.Client;

namespace ProPig.Habits;

internal sealed partial class MemoFirestore
{
    internal sealed class Cursor
    {
        internal Dictionary<string, LocalMemo?> Notes { get; set; } = new(StringComparer.Ordinal);
        internal ByteString Token { get; set; } = ByteString.Empty;
        internal Timestamp? ReadTime { get; set; }

        internal void Reset()
        {
            Notes.Clear();
            Token = ByteString.Empty;
            ReadTime = null;
        }
    }

    internal Task ListenAsync(Cursor cursor, Action<IReadOnlyDictionary<string, LocalMemo?>?, DateTimeOffset> receive,
        CancellationToken cancel) => ListenAsync(cursor, (notes, time) =>
        {
            receive(notes, time);
            return Task.CompletedTask;
        }, cancel);

    internal Task ListenAsync(Cursor cursor, Func<IReadOnlyDictionary<string, LocalMemo?>?, DateTimeOffset, Task> receive,
        CancellationToken cancel) => ListenChangesAsync(cursor, (notes, _, time) => receive(notes, time), cancel);

    internal async Task ListenChangesAsync(Cursor cursor,
        Func<IReadOnlyDictionary<string, LocalMemo?>?, IReadOnlySet<string>?, DateTimeOffset, Task> receive,
        CancellationToken cancel)
    {
        void Check()
        {
            cancel.ThrowIfCancellationRequested();
            checkAccount();
        }

        Check();
        var bearer = await token(cancel);
        Check();
        using var channel = FirestoreWatch.Channel(origin, listenHandler);
        using var call = FirestoreWatch.Listen(channel, database, bearer, cancel);
        const int targetId = 1;
        var target = new Target
        {
            TargetId = targetId,
            Query = new Target.Types.QueryTarget
            {
                Parent = UserName,
                StructuredQuery = new StructuredQuery { From = { new StructuredQuery.Types.CollectionSelector { CollectionId = "stickyNotes" } } }
            }
        };
        if (cursor.ReadTime != null)
        {
            if (cursor.Token.IsEmpty) target.ReadTime = cursor.ReadTime;
            else target.ResumeToken = cursor.Token;
            target.ExpectedCount = cursor.Notes.Count;
        }
        await call.RequestStream.WriteAsync(new ListenRequest { Database = database, AddTarget = target });
        var documents = new Dictionary<string, LocalMemo?>(cursor.Notes, StringComparer.Ordinal);
        var current = false;
        var changed = new HashSet<string>(StringComparer.Ordinal);
        var initial = true;
        while (await call.ResponseStream.MoveNext(cancel))
        {
            Check();
            var response = call.ResponseStream.Current;
            if (response.DocumentChange is { } edit && edit.TargetIds.Contains(targetId))
            {
                var id = ReadId(edit.Document.Name);
                using var json = JsonDocument.Parse(JsonFormatter.Default.Format(edit.Document));
                documents[id] = MemoWindowTarget.IsValidId(id) ? ParseNote(json.RootElement, id) : null;
                changed.Add(id);
            }
            else if ((response.DocumentDelete is { } deletion && deletion.RemovedTargetIds.Contains(targetId) ? deletion.Document :
                response.DocumentRemove is { } remove && remove.RemovedTargetIds.Contains(targetId) ? remove.Document :
                response.DocumentChange is { } change && change.RemovedTargetIds.Contains(targetId) ? change.Document.Name : null) is { } removed)
            {
                var id = ReadId(removed);
                if (documents.Remove(id)) changed.Add(id);
            }
            else if (response.Filter is { TargetId: targetId } filter && filter.Count != documents.Count)
            {
                // A target existence mismatch means its resumed cache is no longer authoritative.
                cursor.Reset();
                throw new InvalidDataException("Cloud memo watch requires a fresh snapshot.");
            }
            else if (response.TargetChange is { } state && (state.TargetIds.Count == 0 || state.TargetIds.Contains(targetId)))
            {
                switch (state.TargetChangeType)
                {
                    case TargetChange.Types.TargetChangeType.Remove:
                        var code = state.Cause?.Code ?? 0;
                        throw new RpcException(new Status(code == 0 ? StatusCode.Unavailable : (StatusCode)code, "Cloud memo watch ended."));
                    case TargetChange.Types.TargetChangeType.Reset:
                        cursor.Reset();
                        documents.Clear();
                        current = false;
                        initial = true;
                        break;
                    case TargetChange.Types.TargetChangeType.Current:
                        current = true;
                        break;
                }
                if (!current || state.ReadTime == null) continue;

                // Only publish at a consistent snapshot. The cursor reflects exactly what was saved.
                await receive(initial || changed.Count != 0 ? documents : null, initial ? null : changed,
                    new DateTimeOffset(state.ReadTime.ToDateTime()));
                Check();
                if (initial) cursor.Notes = new(documents, StringComparer.Ordinal);
                else
                {
                    foreach (var id in changed)
                    {
                        if (documents.TryGetValue(id, out var note)) cursor.Notes[id] = note;
                        else cursor.Notes.Remove(id);
                    }
                }
                cursor.Token = state.ResumeToken;
                cursor.ReadTime = state.ReadTime;
                initial = false;
                changed.Clear();
            }
        }
        Check();
        throw new RpcException(new Status(StatusCode.Unavailable, "Cloud memo watch closed."));
    }
}

internal static class FirestoreWatch
{
    internal static GrpcChannel Channel(string origin, Func<HttpMessageHandler>? handler) => GrpcChannel.ForAddress(origin,
        new GrpcChannelOptions { HttpHandler = handler?.Invoke(), DisposeHttpClient = true });

    internal static AsyncDuplexStreamingCall<ListenRequest, ListenResponse> Listen(GrpcChannel channel, string database,
        string bearer, CancellationToken cancel) => new Firestore.FirestoreClient(channel).Listen(new Metadata
    {
        { "authorization", "Bearer " + bearer },
        { "google-cloud-resource-prefix", database },
        { "x-goog-request-params", "database=" + Uri.EscapeDataString(database) }
    }, cancellationToken: cancel);
}

using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Ordering;
using ReunionLiterary.Core.Text;
using ReunionLiterary.Core.Time;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>
/// Writes a whole universe with its history in one transaction (W-07, Appendix B): the universe and
/// its configuration, every node revision, document revision, label and reference lifetime, at the
/// times the import gives rather than the clock's. The importing user owns the universe and is
/// recorded as the editor of every row (B.4 step 8).
/// </summary>
/// <remarks>
/// The other services can only make history by acting at the current time, so an import goes
/// through here instead. It keeps their rules: rows are only inserted, chains are contiguous (each
/// row's <c>ValidTo</c> is the next row's <c>ValidFrom</c>), document HTML is cleaned and counted
/// like a save, content goes through <see cref="Core.Protection.IContentProtector"/>, and the final
/// state obeys the structure's child rules and reference rules. History before the final state is
/// checked only for what the queries rely on (parents exist and are allowed; Q-02 lets a past
/// snapshot break child counts).
/// </remarks>
public sealed class ImportService(DataServiceDependencies deps, UniverseService universes) : DataServiceBase(deps)
{
    /// <summary>
    /// Creates the universe described by <paramref name="import"/>. Nothing is written if any check fails.
    /// Server administrators only (W-07): the legacy files belong to the one person who has them, so
    /// importing is a server-level capability, not something every account gets.
    /// </summary>
    /// <exception cref="UniverseAccessDeniedException">The current user isn't a server administrator.</exception>
    public async Task<ImportResult> ImportAsync(HistoryImport import, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(import);
        if (!Deps.User.IsServerAdmin)
        {
            throw new UniverseAccessDeniedException("Only a server administrator can import a file.");
        }

        UniverseService.EnsureValid(import.Structure);
        CheckTimes(import);

        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        var created = universes.AddUniverse(db, import.Name, import.Structure, import.Description, import.TemplateId, fromUniverseId: null, import.CreatedAt);
        var universeId = created.Summary.Id;
        await LockAsync(db, universeId, ct).ConfigureAwait(false);

        var writer = new Writer(this, db, created, import);
        writer.AddNodes();
        writer.CheckFinalState();
        writer.AddReferences();

        await SaveAsync(db, ct).ConfigureAwait(false);
        var changes = await Deps.AccessIndex.RecomputeUniversesAsync(db, [universeId], ct).ConfigureAwait(false);
        await FlushSearchAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        Deps.AccessEvents.Raise(changes);
        return new ImportResult(created.Summary, writer.NodeIds);
    }

    private static DataException Invalid(string message) => new(DataErrorCode.Invalid, message);

    /// <summary>Every time is UTC and truncated, and each chain strictly increases.</summary>
    private static void CheckTimes(HistoryImport import)
    {
        CheckTime(import.CreatedAt, "the universe");
        foreach (var node in import.Nodes)
        {
            if (node.Revisions.Count == 0)
            {
                throw Invalid($"Node {node.Key} has no revisions.");
            }

            CheckChain(node.Revisions.Select(r => r.ValidFrom), $"node {node.Key}");
            CheckChain(node.Documents.Select(d => d.ValidFrom), $"the document of {node.Key}");
            foreach (var document in node.Documents)
            {
                CheckChain(document.Labels.Select(l => l.At), $"the labels of {node.Key}");
                if (document.Labels.Count > 0 && document.Labels[0].At < document.ValidFrom)
                {
                    throw Invalid($"A label of {node.Key} is older than its document revision.");
                }
            }

            if (node.Revisions[0].ValidFrom < import.CreatedAt)
            {
                throw Invalid($"Node {node.Key} is older than the universe.");
            }

            if (node.Documents.Count > 0 && node.Documents[0].ValidFrom < node.Revisions[0].ValidFrom)
            {
                throw Invalid($"The document of {node.Key} is older than its node.");
            }
        }

        foreach (var reference in import.References)
        {
            CheckTime(reference.ValidFrom, "a reference");
            if (reference.ValidTo is { } end)
            {
                CheckTime(end, "a reference");
                if (end <= reference.ValidFrom)
                {
                    throw Invalid($"A reference from {reference.SourceKey} to {reference.TargetKey} ends before it starts.");
                }
            }
        }
    }

    private static void CheckChain(IEnumerable<DateTime> times, string what)
    {
        DateTime? previous = null;
        foreach (var time in times)
        {
            CheckTime(time, what);
            if (previous is { } p && time <= p)
            {
                throw Invalid($"The times of {what} don't strictly increase.");
            }

            previous = time;
        }
    }

    private static void CheckTime(DateTime time, string what)
    {
        UtcTime.EnsureUtc(time);
        if (UtcTime.Truncate(time) != time)
        {
            throw Invalid($"A time of {what} isn't truncated to microseconds.");
        }
    }

    /// <summary>One import's state while its rows are added.</summary>
    private sealed class Writer(ImportService service, ReunionDbContext db, CreatedUniverse created, HistoryImport import)
    {
        private readonly Guid _universeId = created.Summary.Id;
        private readonly Dictionary<string, Guid> _ids = new(StringComparer.Ordinal);
        private readonly Dictionary<string, NodeType> _types = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ImportedNode> _nodes = new(StringComparer.Ordinal);

        public IReadOnlyDictionary<string, Guid> NodeIds => _ids;

        public void AddNodes()
        {
            var typesByKey = created.Rows.NodeTypes.Where(t => t.SystemKey is not null).ToDictionary(t => t.SystemKey!, StringComparer.Ordinal);
            foreach (var node in import.Nodes)
            {
                if (!_nodes.TryAdd(node.Key, node))
                {
                    throw Invalid($"The key {node.Key} is used twice.");
                }

                if (!typesByKey.TryGetValue(node.TypeSystemKey, out var type) || type.Id == created.Rows.RootType.Id)
                {
                    throw Invalid($"Node {node.Key} has an unknown type {node.TypeSystemKey}.");
                }

                if (type.IsArchived)
                {
                    throw Invalid($"Node {node.Key} has an archived type {node.TypeSystemKey}.");
                }

                if (!SortKey.IsValid(node.Sort))
                {
                    throw Invalid($"Node {node.Key} has an invalid sort key.");
                }

                if (node.Documents.Count > 0 && !type.HasDocument)
                {
                    throw Invalid($"Node {node.Key} has a document, but its type has none.");
                }

                _types[node.Key] = type;
                _ids[node.Key] = service.NewId();
            }

            foreach (var node in import.Nodes)
            {
                AddNode(node);
            }
        }

        private void AddNode(ImportedNode node)
        {
            var id = _ids[node.Key];
            var type = _types[node.Key];
            var createdAt = node.Revisions[0].ValidFrom;
            var userId = service.UserId;
            db.Nodes.Add(new Node { Id = id, UniverseId = _universeId, NodeTypeId = type.Id, CreatedAt = createdAt, CreatedBy = userId });

            for (var i = 0; i < node.Revisions.Count; i++)
            {
                var revision = node.Revisions[i];
                var parentId = ParentAt(node, revision);
                var added = new NodeRevision
                {
                    Id = service.NewId(),
                    NodeId = id,
                    UniverseId = _universeId,
                    ParentNodeId = parentId,
                    Name = service.Protect(_universeId, revision.Name),
                    Description = service.Protect(_universeId, revision.Description),
                    TagShape = (int)revision.Tag.Shape,
                    TagFill = revision.Tag.Fill,
                    TagStroke = revision.Tag.Stroke,
                    TagBackground = revision.Tag.Background,
                    Sort = node.Sort,
                    IsDeleted = revision.IsDeleted,
                    ValidFrom = revision.ValidFrom,
                    ValidTo = i + 1 < node.Revisions.Count ? node.Revisions[i + 1].ValidFrom : null,
                    EditedBy = userId,
                };
                db.NodeRevisions.Add(added);
                if (i == 0 || revision.Name != node.Revisions[i - 1].Name || revision.Description != node.Revisions[i - 1].Description)
                {
                    ImportService.QueueSearch(db, added, revision.Name, revision.Description); // only a change of text is a version (A.8)
                }
            }

            if (!type.HasDocument)
            {
                return;
            }

            var documents = node.Documents.Count > 0
                ? node.Documents
                : [new ImportedDocumentRevision(createdAt, "", [])];
            for (var i = 0; i < documents.Count; i++)
            {
                AddDocumentRevision(id, documents[i], i + 1 < documents.Count ? documents[i + 1].ValidFrom : null);
            }
        }

        /// <summary>The parent's node ID; the parent must exist by then and allow this node's type.</summary>
        private Guid ParentAt(ImportedNode node, ImportedNodeRevision revision)
        {
            if (revision.ParentKey is null)
            {
                created.Rules.RequireRule(created.Rows.RootType.Id, _types[node.Key].Id);
                return created.Summary.RootNodeId;
            }

            if (!_nodes.TryGetValue(revision.ParentKey, out var parent))
            {
                throw Invalid($"Node {node.Key} has an unknown parent {revision.ParentKey}.");
            }

            if (parent.Revisions[0].ValidFrom > revision.ValidFrom)
            {
                throw Invalid($"Node {node.Key} is placed under {revision.ParentKey} before that node exists.");
            }

            created.Rules.RequireRule(_types[parent.Key].Id, _types[node.Key].Id);
            return _ids[parent.Key];
        }

        private void AddDocumentRevision(Guid nodeId, ImportedDocumentRevision document, DateTime? validTo)
        {
            var clean = service.Deps.HtmlCleaner.Clean(document.Html);
            var plainText = HtmlText.ToPlainText(clean);
            var revision = new DocumentRevision
            {
                Id = service.NewId(),
                NodeId = nodeId,
                UniverseId = _universeId,
                ContentHtml = service.Protect(_universeId, clean),
                PlainText = service.Protect(_universeId, plainText),
                WordCount = WordCounter.Count(plainText),
                ValidFrom = document.ValidFrom,
                ValidTo = validTo,
                EditedBy = service.UserId,
            };
            db.DocumentRevisions.Add(revision);
            ImportService.QueueSearch(db, revision, plainText);

            // Each label change closes the label before it; a removal only closes.
            DocumentVersionTag? open = null;
            foreach (var change in document.Labels)
            {
                open?.ValidTo = change.At;
                open = null;
                if (change.Text is { } text)
                {
                    open = new DocumentVersionTag
                    {
                        Id = service.NewId(),
                        DocumentRevisionId = revision.Id,
                        UniverseId = _universeId,
                        Text = service.Protect(_universeId, text),
                        ValidFrom = change.At,
                        EditedBy = service.UserId,
                    };
                    db.DocumentVersionTags.Add(open);
                }
            }
        }

        /// <summary>
        /// The current state must be one the services could have produced: live nodes have live
        /// parents, and child counts fit the rules (A.4 "Create node", "Delete node").
        /// </summary>
        public void CheckFinalState()
        {
            var final = _nodes.Values.ToDictionary(n => n.Key, n => n.Revisions[^1], StringComparer.Ordinal);
            foreach (var key in final.Keys)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal) { key };
                for (var parent = final[key].ParentKey; parent is not null; parent = final[parent].ParentKey)
                {
                    if (!seen.Add(parent))
                    {
                        throw new DataException(DataErrorCode.Cycle, $"Node {key} is inside itself.");
                    }
                }
            }

            var liveChildren = new Dictionary<(string? Parent, Guid Type), int>();
            foreach (var (key, revision) in final)
            {
                if (revision.IsDeleted)
                {
                    continue;
                }

                if (revision.ParentKey is { } parentKey && final[parentKey].IsDeleted)
                {
                    throw new DataException(DataErrorCode.Deleted, $"Node {key} is live under the deleted node {parentKey}.");
                }

                var slot = (revision.ParentKey, _types[key].Id);
                liveChildren[slot] = liveChildren.GetValueOrDefault(slot) + 1;
            }

            var liveParents = final.Where(f => !f.Value.IsDeleted).Select(f => (Key: (string?)f.Key, Type: _types[f.Key]))
                .Append((Key: null, Type: created.Rows.RootType));
            foreach (var (parentKey, parentType) in liveParents)
            {
                foreach (var rule in created.Rows.ChildRules.Where(r => r.ParentNodeTypeId == parentType.Id))
                {
                    var count = liveChildren.GetValueOrDefault((parentKey, rule.ChildNodeTypeId));
                    var childType = created.Rules.Type(rule.ChildNodeTypeId);
                    var where = parentKey ?? "the universe root";
                    if (rule.MaxChildren is { } max && count > max)
                    {
                        throw new DataException(DataErrorCode.TooManyChildren, $"{where} has {count} live {childType.PluralName}; at most {max} are allowed.");
                    }

                    if (count < rule.MinChildren)
                    {
                        throw new DataException(DataErrorCode.TooFewChildren, $"{where} has {count} live {childType.PluralName}; at least {rule.MinChildren} are needed.");
                    }
                }
            }
        }

        public void AddReferences()
        {
            var typesByKey = created.Rows.ReferenceTypes.Where(t => t.SystemKey is not null).ToDictionary(t => t.SystemKey!, StringComparer.Ordinal);
            foreach (var group in import.References.GroupBy(r => (r.SourceKey, r.TargetKey, r.ReferenceTypeSystemKey)))
            {
                var (sourceKey, targetKey, typeKey) = group.Key;
                if (!_nodes.TryGetValue(sourceKey, out var source) || !_nodes.TryGetValue(targetKey, out var target))
                {
                    throw Invalid($"A reference from {sourceKey} to {targetKey} names an unknown node.");
                }

                if (!typesByKey.TryGetValue(typeKey, out var type) || type.IsArchived)
                {
                    throw Invalid($"A reference from {sourceKey} to {targetKey} has an unknown or archived type {typeKey}.");
                }

                var rules = created.Rows.ReferenceRules.Where(r => r.ReferenceTypeId == type.Id).ToList();
                var sourceType = _types[sourceKey].Id;
                var targetType = _types[targetKey].Id;
                if (rules.Count > 0 && !rules.Any(r =>
                        (r.SourceNodeTypeId is null || r.SourceNodeTypeId == sourceType)
                        && (r.TargetNodeTypeId is null || r.TargetNodeTypeId == targetType)))
                {
                    throw new DataException(DataErrorCode.ReferenceNotAllowed, $"A {type.Name} reference from {sourceKey} to {targetKey} isn't allowed.");
                }

                var createdAt = new[] { source.Revisions[0].ValidFrom, target.Revisions[0].ValidFrom }.Max();
                DateTime? previousEnd = DateTime.MinValue;
                foreach (var lifetime in group.OrderBy(r => r.ValidFrom))
                {
                    if (lifetime.ValidFrom < createdAt)
                    {
                        throw Invalid($"A reference from {sourceKey} to {targetKey} is older than one of its nodes.");
                    }

                    if (previousEnd is not { } end || lifetime.ValidFrom < end)
                    {
                        throw new DataException(DataErrorCode.DuplicateReference, $"Two lifetimes of the reference from {sourceKey} to {targetKey} overlap.");
                    }

                    previousEnd = lifetime.ValidTo;
                    if (lifetime.ValidTo is null && (source.Revisions[^1].IsDeleted || target.Revisions[^1].IsDeleted))
                    {
                        throw new DataException(DataErrorCode.Deleted, $"The live reference from {sourceKey} to {targetKey} links a deleted node.");
                    }

                    db.NodeReferences.Add(new NodeReference
                    {
                        Id = service.NewId(),
                        UniverseId = _universeId,
                        SourceNodeId = _ids[sourceKey],
                        TargetNodeId = _ids[targetKey],
                        ReferenceTypeId = type.Id,
                        ValidFrom = lifetime.ValidFrom,
                        ValidTo = lifetime.ValidTo,
                        CreatedBy = service.UserId,
                        EndedBy = lifetime.ValidTo is null ? null : service.UserId,
                    });
                }
            }
        }
    }
}

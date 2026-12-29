using System.Text;
using System.Text.Json;
namespace Kanban.Application;

public sealed class BoardApplication(IBoardStore store, MutationPipeline pipeline,DoneVisibilityPolicy? visibility=null) {
    readonly DoneVisibilityPolicy hiding=Checked(visibility??new());
    static DoneVisibilityPolicy Checked(DoneVisibilityPolicy value){value.Validate();return value;}
    public async Task<CommandResult> ExecuteAsync(IAuthenticatedActor actor, BoardMutation request, CancellationToken ct = default) {
        try {
            var mutation = Normalize(request);
            // Fixed record-property ordering, normalized sets, no credentials/envelope/nonce.
            var canonical = JsonSerializer.Serialize(mutation with { OperationContext = "", OperationNonce = "" }, mutation.GetType());
            return await pipeline.ExecuteAsync(actor, request.OperationContext, request.OperationNonce, OperationName(mutation), canonical,
                tx => Authorize(tx, actor, mutation), tx => Apply(tx, actor, mutation), ct);
        } catch (ArgumentException) { return MutationPipeline.Failure(Outcome.InvalidInput); }
    }
    internal Task<CommandResult> ExecuteResolvedAsync(IAuthenticatedActor authenticated,BoardMutation request,
        Func<IBoardTransaction,IAuthenticatedActor,ActorResolution> resolve,
        Func<IBoardTransaction,IAuthenticatedActor,Outcome> freshGuard,CancellationToken ct) {
        try {
            var mutation=Normalize(request);
            var canonical=JsonSerializer.Serialize(mutation with { OperationContext="",OperationNonce="" },mutation.GetType());
            return pipeline.ExecuteResolvedAsync(authenticated,request.OperationContext,request.OperationNonce,OperationName(mutation),canonical,
                resolve,(tx,actor)=>Authorize(tx,actor,mutation),(tx,actor)=> {
                    var guard=freshGuard(tx,actor);
                    return guard==Outcome.Success?Apply(tx,actor,mutation):new(guard);
                },null,false,ct);
        } catch(ArgumentException) { return Task.FromResult(MutationPipeline.Failure(Outcome.InvalidInput)); }
    }
    static string OperationName(BoardMutation mutation) => mutation switch {
        SetBehaviorMutation => "behavior.set.v1",
        ReorderStateMutation => "state.reorder.v1",
        AddStatesMutation => "states.add.v1", RemoveStateMutation => "state.remove.v1",
        CreateStateMutation => "state.create.v1", RenameStateMutation => "state.rename.v1",
        DeleteCardMutation => "card.delete.v1", RestoreCardMutation => "card.restore.v1",
        SetupBoardMutation => "owner.setup.v1", MoveCardMutation => "card.move.v1",
        RenameBoardMutation => "board.rename.v1", CreateBoardMutation => "board.create.v1", CreateCardMutation => "card.create.v1",
        EditCardMutation => "card.edit.v1", TagCardMutation => "card.tags.v1",
        SetHumanStatusMutation => "human.status.v1",
        RemoveMemberMutation => "board.member.remove.v1",
        RankCardMutation => "card.rank.v1", GrantBoardMutation => "board.grant.v1",
        _ => throw new ArgumentException("Unknown operation")
    };
    static BoardMutation Normalize(BoardMutation mutation) => mutation switch {
        SetBehaviorMutation m when (m.BoardId is null || m.BoardId is {Length:>0 and <=128}) &&
            (m.Mode=="value" && m.Hours is {} hours && double.IsFinite(hours) && hours>0 && hours<=87600 ||
             (m.Mode is "inherit" or "disabled") && m.Hours is null) => m,
        AddStatesMutation m when m.Names is {Length: >0 and <=198} => m with {Names=m.Names.Select(n=>Text(n,200).Trim()).ToArray()},
        ReorderStateMutation or RemoveStateMutation => mutation,
        CreateStateMutation m => m with {Name=Text(m.Name,200).Trim()},
        RenameStateMutation m => m with {Name=Text(m.Name,200).Trim()},
        SetupBoardMutation m => m with { Name = Text(m.Name, 200) },
        DeleteCardMutation or RestoreCardMutation => mutation,
        MoveCardMutation m => m,
        RenameBoardMutation m => m with { Name = Text(m.Name,200).Trim() },
        CreateBoardMutation m => m with { Name = Text(m.Name, 200) },
        CreateCardMutation m => m with { Title = Text(m.Title, 200), Description = Description(m.Description),
            Tags = m.Tags is {Length: >0} ? RoutingTags.Normalize(m.Tags) : null },
        EditCardMutation m => m with { Title = Text(m.Title, 200), Description = Description(m.Description),
            OverrideReason = m.OverrideReason is null ? null : Text(m.OverrideReason, 10000) },
        TagCardMutation m when m.Tags is { Length: <= 50 } => m with {
            Tags = RoutingTags.Normalize(m.Tags) },
        RankCardMutation m => m,
        SetHumanStatusMutation m when !string.IsNullOrWhiteSpace(m.PrincipalId)=>m,
        RemoveMemberMutation m when !string.IsNullOrWhiteSpace(m.BoardId)&&!string.IsNullOrWhiteSpace(m.PrincipalId)=>m,
        GrantBoardMutation m when m.Role is BoardRole.Reader or BoardRole.Contributor && m.Columns is null => m with { ClaimSources=Selection(m.ClaimSources), MoveDestinations=Selection(m.MoveDestinations) },
        _ => throw new ArgumentException("Invalid mutation")
    };
    static ColumnSelection? Selection(ColumnSelection? selection) {
        if(selection is null) return null;
        if(selection.Columns is not {Length:0} || !selection.All) throw new ArgumentException("State restrictions are not supported");
        return selection;
    }
    static string Text(string text, int maximum) {
        ArgumentNullException.ThrowIfNull(text);
        var normalized = text.Normalize(NormalizationForm.FormC);
        if (string.IsNullOrWhiteSpace(normalized) || normalized.Length > maximum) throw new ArgumentException("Text outside bounds");
        return normalized;
    }
    static string? Description(string? text) {
        var normalized = text?.Normalize(NormalizationForm.FormC);
        if (normalized?.Length > 10000) throw new ArgumentException("Description outside bounds");
        return normalized;
    }
    static bool CanChangeList(IBoardTransaction tx, IAuthenticatedActor actor, string boardId) =>
        actor.IsDirectHuman && actor.Authorization is null && tx.CanAccess(actor,new(boardId),BoardRole.Contributor)
        && (tx.IsHumanAdministrator(actor) || tx.ReadGrant(actor.PrincipalId,boardId) is { Columns: null });

    static Outcome Authorize(IBoardTransaction tx, IAuthenticatedActor actor, BoardMutation request) {
        if(request is SetBehaviorMutation behavior)
            return behavior.BoardId is null
                ? tx.IsHumanAdministrator(actor)?Outcome.Success:Outcome.PermissionDenied
                : actor.IsDirectHuman && actor.Authorization is null && tx.CanAccess(actor,new(behavior.BoardId),BoardRole.Contributor)
                    ?Outcome.Success:Outcome.PermissionDenied;
        if (request is DeleteCardMutation or RestoreCardMutation or RenameBoardMutation or CreateBoardMutation or SetupBoardMutation or GrantBoardMutation or RemoveMemberMutation or SetHumanStatusMutation)
            return tx.IsHumanAdministrator(actor) ? Outcome.Success : Outcome.PermissionDenied;
        var listBoard = request switch {
            ReorderStateMutation reorder => reorder.BoardId,
            AddStatesMutation batch => batch.BoardId,
            CreateStateMutation single => single.BoardId,
            RemoveStateMutation removal => removal.BoardId,
            _ => null
        };
        if (listBoard is not null)
            return CanChangeList(tx, actor, listBoard) ? Outcome.Success : Outcome.PermissionDenied;
        if (request is ReorderStateMutation or AddStatesMutation or CreateStateMutation or RemoveStateMutation) return Outcome.InvalidInput;
        if(request is RenameStateMutation rename) {
            var state=tx.ReadColumn(rename.ColumnId);
            return actor.IsDirectHuman && actor.Authorization is null && state is not null && tx.CanAccess(actor,new(state.BoardId,state.Id),BoardRole.Contributor)?Outcome.Success:Outcome.PermissionDenied;
        }
        if (request is CreateCardMutation create) {
            var column = tx.ReadColumn(create.ColumnId);
            return column is not null && column.BoardId == create.BoardId && tx.CanAccess(actor, new(create.BoardId, create.ColumnId), BoardRole.Contributor, ColumnCapability.MoveDestination)
                ? Outcome.Success : Outcome.PermissionDenied;
        }
        var id = request switch { EditCardMutation m => m.CardId, TagCardMutation m => m.CardId, RankCardMutation m => m.CardId, MoveCardMutation m => m.CardId, _ => "" };
        var card = tx.ReadCard(id)?.Card;
        if (card is null) return Outcome.NotFound;
        return tx.CanAccess(actor, new(card.BoardId, card.ColumnId, card.Id), BoardRole.Contributor) ? Outcome.Success : Outcome.PermissionDenied;
    }
    static MutationEffect ChangeDeletion(IBoardTransaction tx,string cardId,bool deleting,string? destination,
        Revision? content,Revision? metadata,Revision? order) {
        var card=tx.ReadCard(cardId)?.Card;
        if(card is null || card.Deleted==deleting)return new(Outcome.NotFound);
        if(content is null || metadata is null || order is null)return new(Outcome.MissingPrecondition);
        if(card.ContentState!=content || card.Metadata!=metadata)return new(Outcome.StalePrecondition);
        if(tx.ReadLiveClaim(cardId) is not null)return new(Outcome.OwnershipLost);
        if(!deleting && (string.IsNullOrWhiteSpace(destination) ||
            (destination!=card.ColumnId && !tx.FormerStateRemoved(cardId))))return new(Outcome.InvalidInput);
        var column=tx.ReadColumn(deleting?card.ColumnId:destination!);
        if(column is null || column.BoardId!=card.BoardId)return new(Outcome.InvalidInput);
        if(column.Order!=order || !tx.SetDeleted(card,deleting,column))return new(Outcome.StalePrecondition);
        return new(Outcome.Success,new(Card:tx.ReadCard(cardId)!.Card,Columns:[tx.ReadColumn(column.Id)!]),
            true,[deleting?"card.deleted":"card.restored"],[new(card.BoardId,column.Id,cardId)]);
    }
    static MutationEffect Apply(IBoardTransaction tx, IAuthenticatedActor actor, BoardMutation request) {
        if(request is SetBehaviorMutation behavior) {
            var existing=tx.ReadBehavior(behavior.BoardId);
            if(behavior.ExpectedAdministration is null)return new(Outcome.MissingPrecondition);
            if(behavior.ExpectedAdministration!=existing.Revision)return new(Outcome.StalePrecondition);
            var changed=existing.Mode!=behavior.Mode || existing.Hours!=behavior.Hours;
            var result=changed?tx.WriteBehavior(behavior.BoardId,behavior.Mode,behavior.Hours):existing;
            return new(Outcome.Success,new(Behavior:result),changed,changed?["behavior.changed"]:[],
                behavior.BoardId is null?[]:[new(behavior.BoardId)],
                JsonSerializer.Serialize(new{behavior.BoardId,behavior.Mode,behavior.Hours}),AuditOnly:true);
        }
        if(request is DeleteCardMutation deletion)
            return ChangeDeletion(tx,deletion.CardId,true,null,deletion.ExpectedContent,deletion.ExpectedMetadata,deletion.ExpectedOrder);
        if(request is RestoreCardMutation restore)
            return ChangeDeletion(tx,restore.CardId,false,restore.DestinationColumnId,restore.ExpectedContent,restore.ExpectedMetadata,restore.ExpectedOrder);
        if(request is ReorderStateMutation reorder) {
            var board=tx.ReadBoard(reorder.BoardId)!;
            if(reorder.ExpectedAdministration is null)return new(Outcome.MissingPrecondition);
            if(reorder.ExpectedAdministration!=board.Administration)return new(Outcome.StalePrecondition);
            var columns=tx.ListColumns(board.Id).ToList();
            int from=columns.FindIndex(c=>c.Id==reorder.ColumnId && c.Kind=="Intermediate");
            if(from<0)return new(Outcome.InvalidInput);
            var moving=columns[from];
            columns.RemoveAt(from);
            int anchor=columns.FindIndex(c=>c.Id==reorder.AnchorId && c.Kind=="Intermediate");
            if(anchor<0)return new(Outcome.InvalidInput);
            int to=anchor+(reorder.Before?0:1);
            columns.Insert(to,moving);
            if(from!=to)tx.OrderStates(board.Id,columns.Where(c=>c.Kind=="Intermediate").Select(c=>c.Id).ToArray());
            return new(Outcome.Success,new(Board:tx.ReadBoard(board.Id),Columns:columns.ToArray()),from!=to,
                from==to?[]:["state.reordered"],[new(board.Id),..columns.Select(c=>new ResourceAccess(board.Id,c.Id))]);
        }
        if(request is AddStatesMutation batch) {
            var board=tx.ReadBoard(batch.BoardId)!;
            if(batch.ExpectedAdministration is null)return new(Outcome.MissingPrecondition);
            if(board.Administration!=batch.ExpectedAdministration)return new(Outcome.StalePrecondition);
            var existing=tx.ListColumns(board.Id);
            var names=existing.Select(c=>c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if(existing.Count+batch.Names.Length>200 || batch.Names.Any(n=>n.Any(char.IsControl)||!names.Add(n)))
                return new(Outcome.InvalidInput);
            var added=batch.Names.Select(n=>tx.CreateState(board.Id,n)).ToArray();
            return new(Outcome.Success,new(Board:tx.ReadBoard(board.Id),Columns:added),true,["states.added"],
                [new(board.Id),..added.Select(c=>new ResourceAccess(board.Id,c.Id))]);
        }
        if(request is RemoveStateMutation remove) {
            var source=tx.ReadColumn(remove.ColumnId);
            var target=tx.ReadColumn(remove.DestinationId);
            if(source is null || target is null || source.BoardId!=remove.BoardId || target.BoardId!=remove.BoardId ||
                source.Id==target.Id || source.Kind!="Intermediate")return new(Outcome.InvalidInput);
            if(remove.ExpectedAdministration is null || remove.ExpectedSourceOrder is null || remove.ExpectedDestinationOrder is null)
                return new(Outcome.MissingPrecondition);
            if(tx.ReadBoard(remove.BoardId)!.Administration!=remove.ExpectedAdministration ||
                source.Order!=remove.ExpectedSourceOrder || target.Order!=remove.ExpectedDestinationOrder)
                return new(Outcome.StalePrecondition);
            if(!tx.RemoveState(source,target,actor.PrincipalId))return new(Outcome.AlreadyProcessing);
            return new(Outcome.Success,new(Board:tx.ReadBoard(remove.BoardId),Columns:[tx.ReadColumn(target.Id)!]),
                true,["state.removed"],[new(remove.BoardId),new(remove.BoardId,target.Id)]);
        }
        if(request is CreateStateMutation add) {
            var board=tx.ReadBoard(add.BoardId)!;
            if(add.ExpectedAdministration is null)return new(Outcome.MissingPrecondition);
            if(add.ExpectedAdministration!=board.Administration)return new(Outcome.StalePrecondition);
            if(tx.ListColumns(board.Id).Count>=200 || tx.ListColumns(board.Id).Any(c=>c.Name.Equals(add.Name,StringComparison.OrdinalIgnoreCase)))return new(Outcome.InvalidInput);
            var state=tx.CreateState(board.Id,add.Name);
            return new(Outcome.Success,new(Board:tx.ReadBoard(board.Id),Columns:[state]),true,["state.created"],[new(board.Id),new(board.Id,state.Id)]);
        }
        if(request is RenameStateMutation rename) {
            var state=tx.ReadColumn(rename.ColumnId)!;
            if(state.Kind!="Intermediate")return new(Outcome.InvalidInput);
            if(rename.ExpectedAdministration is null)return new(Outcome.MissingPrecondition);
            if(rename.ExpectedAdministration!=state.Administration)return new(Outcome.StalePrecondition);
            if(tx.ListColumns(state.BoardId).Any(c=>c.Id!=state.Id && c.Name.Equals(rename.Name,StringComparison.OrdinalIgnoreCase)))return new(Outcome.InvalidInput);
            if(state.Name==rename.Name)return new(Outcome.Success,new(Board:tx.ReadBoard(state.BoardId),Columns:[state]),Access:[new(state.BoardId,state.Id)]);
            var saved=tx.RenameState(state.Id,rename.Name);
            return new(Outcome.Success,new(Board:tx.ReadBoard(state.BoardId),Columns:[saved]),true,["state.renamed"],[new(state.BoardId),new(state.BoardId,state.Id)]);
        }
        if (request is SetupBoardMutation setup) {
            var existing=tx.ReadInitialBoard();
            if(existing is not null) return new(Outcome.Success,new(Board:existing),Access:[new(existing.Id)]);
            var initial=tx.CreateBoard(setup.Name);
            var initialColumns=tx.CreateInitialColumns(initial.Id);
            tx.SetInitialBoard(initial.Id);
            return new(Outcome.Success,new(Board:initial,Columns:initialColumns),true,["owner.setup","board.created","columns.initialized"],[new(initial.Id),..initialColumns.Select(c=>new ResourceAccess(initial.Id,c.Id))]);
        }
        if (request is RenameBoardMutation change) {
            var board=tx.ReadBoard(change.BoardId);
            if(board is null)return new(Outcome.NotFound);
            if(change.ExpectedAdministration is null)return new(Outcome.MissingPrecondition);
            if(board.Administration!=change.ExpectedAdministration)return new(Outcome.StalePrecondition);
            if(board.Name==change.Name)return new(Outcome.Success,new(Board:board),Access:[new(board.Id)]);
            var updated=tx.RenameBoard(board.Id,change.Name);
            return new(Outcome.Success,new(Board:updated),true,["board.renamed"],[new(board.Id)]);
        }
        if (request is CreateBoardMutation createBoard) {
            var board = tx.CreateBoard(createBoard.Name);
            var columns = tx.CreateInitialColumns(board.Id);
            return new(Outcome.Success, new(Board: board, Columns: columns), true, ["board.created", "columns.initialized"], new ResourceAccess[]{new(board.Id)}.Concat(columns.Select(c=>new ResourceAccess(board.Id,c.Id))).ToArray());
        }
        if (request is CreateCardMutation create) {
            if (tx.ReadColumn(create.ColumnId)?.BoardId != create.BoardId) return new(Outcome.InvalidInput);
            var card = tx.CreateCard(create.BoardId, create.ColumnId, create.Title, create.Description);
            if(create.Tags is {} tagsToApply) {
                if(!tx.WriteTags(card,tagsToApply,card.Metadata))return new(Outcome.StalePrecondition);
                card=tx.ReadCard(card.Id)!.Card;
            }
            return new(Outcome.Success, new(Card: card, Columns: [tx.ReadColumn(card.ColumnId)!]), true, ["card.created"], [new(card.BoardId, card.ColumnId, card.Id),new(card.BoardId,card.ColumnId)]);
        }
        if(request is SetHumanStatusMutation status) {
            if(status.ExpectedAdministration is null)return new(Outcome.MissingPrecondition);
            var account=tx.ReadHuman(status.PrincipalId);
            if(account is null)return new(Outcome.NotFound);
            if(account.Administrator)return new(Outcome.PermissionDenied);
            if(account.Administration!=status.ExpectedAdministration)return new(Outcome.StalePrecondition);
            if(account.Enabled==status.Enabled)return new(Outcome.Success,new());
            tx.SetHumanStatus(account,status.Enabled);
            return new(Outcome.Success,new(),true,[status.Enabled?"human.enabled":"human.disabled"],Reason:account.PrincipalId);
        }
        if(request is RemoveMemberMutation removal) {
            if(removal.ExpectedAdministration is null)return new(Outcome.MissingPrecondition);
            var membership=tx.ReadGrant(removal.PrincipalId,removal.BoardId);
            if(membership is null||membership.Administration!=removal.ExpectedAdministration)return new(Outcome.StalePrecondition);
            if(tx.RemoveHumanGrant(membership) is not long weight)return new(Outcome.InvalidInput);
            var receipt=JsonSerializer.Serialize(new{membership.BoardId,membership.PrincipalId,membership.Administration.Counter,weight});
            return new(Outcome.Success,new(),true,["member.removed"],Reason:receipt);
        }
        if (request is GrantBoardMutation grant) {
            if(tx.IsPrivateAgent(grant.PrincipalId))return new(Outcome.PermissionDenied);
            if (tx.ReadBoard(grant.BoardId) is null || !tx.IsEnabled(grant.PrincipalId)) return new(Outcome.InvalidInput);
            var old = tx.ReadGrant(grant.PrincipalId, grant.BoardId);
            if (old is not null) {
                if (grant.ExpectedAdministration is null) return new(Outcome.MissingPrecondition);
                if (grant.ExpectedAdministration != old.Administration) return new(Outcome.StalePrecondition);
            } else if (grant.ExpectedAdministration is not null) return new(Outcome.StalePrecondition);
            if (old is not null && old.Role == grant.Role)
                return new(Outcome.Success, new(Grant: old), Access: [new(grant.BoardId)]);
            var saved = tx.WriteGrant(grant.PrincipalId, grant.BoardId, grant.Role, null, null, null, old);
            return new(Outcome.Success, new(Grant: saved), true, ["grant.changed"], [new(grant.BoardId)]);
        }
        var id = request switch { EditCardMutation m => m.CardId, TagCardMutation m => m.CardId, RankCardMutation m => m.CardId, MoveCardMutation m => m.CardId, _ => "" };
        var current = tx.ReadCard(id)?.Card;
        if (current is null || current.Deleted) return new(Outcome.NotFound);
        ResourceAccess[] access = [new(current.BoardId, current.ColumnId, current.Id)];
        if (request is MoveCardMutation move) {
            var destination=tx.ReadColumn(move.DestinationColumnId);
            if(destination is null || destination.BoardId!=current.BoardId || !tx.CanAccess(actor,new(current.BoardId,destination.Id),BoardRole.Contributor,ColumnCapability.MoveDestination)) return new(Outcome.PermissionDenied);
            // Direct-human unclaimed movement is a distinct trusted path. Workers finish their live claim atomically.
            if(!actor.IsDirectHuman) return new(Outcome.PermissionDenied);
            if(tx.ReadLiveClaim(current.Id) is not null) return new(Outcome.OwnershipLost);
            if(move.ExpectedContent is null || move.ExpectedSourceOrder is null || move.ExpectedDestinationOrder is null) return new(Outcome.MissingPrecondition);
            var source=tx.ReadColumn(current.ColumnId)!;
            if(current.ContentState!=move.ExpectedContent || source.Order!=move.ExpectedSourceOrder || destination.Order!=move.ExpectedDestinationOrder) return new(Outcome.StalePrecondition);
            if(source.Id==destination.Id) return new(Outcome.Success,new(Card:current,Columns:[source]),Access:[..access,new(current.BoardId,source.Id)]);
            if(!tx.MoveCard(current,destination.Id,move.ExpectedContent,move.ExpectedSourceOrder,move.ExpectedDestinationOrder)) return new(Outcome.StalePrecondition);
            return new(Outcome.Success,new(Card:tx.ReadCard(id)!.Card,Columns:[tx.ReadColumn(source.Id)!,tx.ReadColumn(destination.Id)!]),true,["card.moved"],[new(current.BoardId,destination.Id,current.Id),new(current.BoardId,source.Id),new(current.BoardId,destination.Id)]);
        }
        if (request is EditCardMutation edit) {
            if (edit.ExpectedContent is null) return new(Outcome.MissingPrecondition);
            if (edit.ExpectedContent != current.ContentState) return new(Outcome.StalePrecondition);
            var claim = tx.ReadLiveClaim(current.Id);
            var overrideClaim = edit.OverrideReason is not null;
            if (overrideClaim && !tx.IsHumanAdministrator(actor)) return new(Outcome.PermissionDenied);
            if (overrideClaim && claim is null && edit.ExpectedLease is not null) return new(Outcome.StalePrecondition);
            if (claim is not null) {
                if (overrideClaim) {
                    if (edit.ExpectedLease is null) return new(Outcome.MissingPrecondition);
                    if (edit.ExpectedLease != claim.Lease) return new(Outcome.StalePrecondition);
                } else if (actor.Worker != claim.Owner || !tx.IsOriginalSessionActive(claim.Owner)) return new(Outcome.OwnershipLost);
            } else if (!actor.IsDirectHuman) return new(Outcome.OwnershipLost);
            if (edit.Title == current.Title && edit.Description == current.Description && !(overrideClaim && claim is not null))
                return new(Outcome.Success, new(Card: current), Access: access);
            if (!tx.WriteContent(current, edit.Title, edit.Description, edit.ExpectedContent)) return new(Outcome.StalePrecondition);
            if (overrideClaim && claim is not null) tx.ClearClaim(claim);
            return new(Outcome.Success, new(Card: tx.ReadCard(id)!.Card), true,
                overrideClaim && claim is not null ? ["claim.overridden", "card.content_changed"] : ["card.content_changed"], access, edit.OverrideReason, overrideClaim?claim?.Owner:null);
        }
        if (request is TagCardMutation tags) {
            if (tags.ExpectedMetadata is null) return new(Outcome.MissingPrecondition);
            if (tags.ExpectedMetadata != current.Metadata) return new(Outcome.StalePrecondition);
            if (tags.Tags.SequenceEqual(current.Tags)) return new(Outcome.Success, new(Card: current), Access: access);
            if (!tx.WriteTags(current, tags.Tags, tags.ExpectedMetadata)) return new(Outcome.StalePrecondition);
            return new(Outcome.Success, new(Card: tx.ReadCard(id)!.Card), true, ["card.tags_changed"], access);
        }
        if (request is RankCardMutation rank) {
            if (rank.ExpectedMetadata is null || rank.ExpectedOrder is null) return new(Outcome.MissingPrecondition);
            var column = tx.ReadColumn(current.ColumnId)!;
            if (rank.ExpectedMetadata != current.Metadata || rank.ExpectedOrder != column.Order) return new(Outcome.StalePrecondition);
            var anchor = tx.ReadCard(rank.AnchorId)?.Card;
            if (anchor is null || anchor.Deleted || anchor.Id == current.Id || anchor.ColumnId != current.ColumnId || anchor.BoardId != current.BoardId)
                return new(Outcome.InvalidInput);
            var changed = tx.Rerank(current, anchor.Id, rank.Before, rank.ExpectedMetadata, rank.ExpectedOrder);
            return new(Outcome.Success, new(Card: tx.ReadCard(id)!.Card, Columns: [tx.ReadColumn(current.ColumnId)!]), changed,
                changed ? ["card.reranked"] : [], [..access,new(current.BoardId,current.ColumnId)]);
        }
        return new(Outcome.InvalidInput);
    }
    public Task<BoardPage> ListBoardsAsync(IAuthenticatedActor actor,int limit=50,string? cursor=null,CancellationToken ct=default) => store.TransactAsync(tx => {
        if(limit is <1 or >200) return new BoardPage(Outcome.InvalidInput,[],null);
        BoardCursor? position=null;
        if(cursor is not null) {
            try { position=JsonSerializer.Deserialize<BoardCursor>(Convert.FromBase64String(cursor)); }
            catch(Exception e) when(e is JsonException or FormatException) { return new BoardPage(Outcome.InvalidInput,[],null); }
            if(position is null || position.Generation!=tx.Generation) return new BoardPage(Outcome.StalePrecondition,[],null);
        }
        var rows=tx.ListBoards(actor,position?.Id??"",limit+1); var page=rows.Take(limit).ToArray();
        var next=rows.Count>limit ? Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new BoardCursor(tx.Generation,page[^1].Id))) : null;
        return new BoardPage(Outcome.Success,page,next,tx.IsHumanAdministrator(actor));
    },ct);
    sealed record BoardCursor(Guid Generation,string Id);
    public Task<CardActivity?> ReadCardActivityAsync(IAuthenticatedActor actor,string id,CancellationToken ct=default) => store.TransactAsync(tx=> {
        var card=tx.ReadCard(id)?.Card;
        if(card is null || card.Deleted || !tx.CanAccess(actor,new(card.BoardId,card.ColumnId,id),BoardRole.Reader))return null;
        var claim=tx.ReadLiveClaim(id);
        var adminClaim=claim is not null && tx.IsHumanAdministrator(actor)?claim:null;
        return new CardActivity(card,claim is null?null:tx.ReadSession(claim.Owner.SessionInstance)?.DisplayName,claim?.Owner.PrincipalId,claim?.ExpiresAt,claim is null?null:tx.ReadAgent(claim.Owner.PrincipalId)?.Name,
            adminClaim?.Lease,adminClaim is null?null:new ClaimRecovery(adminClaim.Id,$"\"{RevisionCodec.Encode(adminClaim.Lease)}\""));
    },ct);
    public Task<Card?> ReadCardAsync(IAuthenticatedActor actor, string id, bool includeDeleted = false, CancellationToken ct = default) => store.TransactAsync(tx => {
        var card = tx.ReadCard(id)?.Card;
        return card is not null && (!card.Deleted || includeDeleted) && tx.CanAccess(actor, new(card.BoardId, card.ColumnId, id), BoardRole.Reader) ? card : null;
    }, ct);
    public Task<BoardStateSettings?> ReadStateSettingsAsync(IAuthenticatedActor actor,string boardId,CancellationToken ct=default)=>store.TransactAsync(tx=> {
        if(!tx.CanAccess(actor,new(boardId),BoardRole.Reader))return null;
        var organize=actor.IsDirectHuman && actor.Authorization is null && tx.CanAccess(actor,new(boardId),BoardRole.Contributor);
        var admin=tx.IsHumanAdministrator(actor);
        return new BoardStateSettings(tx.ReadBoard(boardId)!,tx.ListColumns(boardId).Where(c=>tx.CanAccess(actor,new(boardId,c.Id),BoardRole.Reader)).ToArray(),organize,CanChangeList(tx,actor,boardId),admin,admin,admin);
    },ct);
    public Task<BehaviorSettings?> ReadBehaviorAsync(IAuthenticatedActor actor,string? boardId,CancellationToken ct=default)=>store.TransactAsync(tx=> {
        var admin=tx.IsHumanAdministrator(actor);
        if(boardId is null && !admin || boardId is not null && !tx.CanAccess(actor,new(boardId),BoardRole.Reader))return null;
        var effective=hiding.Effective(tx,boardId);
        var editable=boardId is null?admin:actor.IsDirectHuman && actor.Authorization is null && tx.CanAccess(actor,new(boardId),BoardRole.Contributor);
        return new BehaviorSettings(tx.ReadBehavior(boardId),effective.Hours,effective.Source,editable);
    },ct);
    public Task<ColumnInfo[]> ListColumnsAsync(IAuthenticatedActor actor,string boardId,CancellationToken ct=default) => store.TransactAsync(tx =>
        tx.ListColumns(boardId).Where(c=>tx.CanAccess(actor,new(boardId,c.Id),BoardRole.Reader)).ToArray(),ct);
    public Task<ColumnInfo?> ReadColumnAsync(IAuthenticatedActor actor, string id, CancellationToken ct = default) => store.TransactAsync(tx => {
        var column = tx.ReadColumn(id);
        return column is not null && tx.CanAccess(actor, new(column.BoardId, id), BoardRole.Reader) ? column : null;
    }, ct);
    public Task<CardPage> ListCardsAsync(IAuthenticatedActor actor, string columnId, int limit = 50, string? cursor = null, CancellationToken ct = default,bool includeHidden=false) => store.TransactAsync(tx => {
        var column = tx.ReadColumn(columnId);
        if (column is null || !tx.CanAccess(actor, new(column.BoardId, columnId), BoardRole.Reader)) return new CardPage(Outcome.PermissionDenied, [], null, null);
        if (limit is < 1 or > 200) return new CardPage(Outcome.InvalidInput, [], null, column.Order);
        var inactivity=column.Kind=="Done"?hiding.InactivityMilliseconds(tx,column.BoardId):null;
        var hiddenCount=inactivity is {} period?tx.CountInactiveCards(columnId,tx.Now.ToUnixTimeMilliseconds()-period):0;
        var hideAfter=includeHidden?null:inactivity;
        var visibleAfter=hideAfter is {} duration?tx.Now.ToUnixTimeMilliseconds()-duration:(long?)null;
        var visibilityStamp=hideAfter is null?(long?)null:tx.SearchStamp(column.BoardId);
        var deadline=tx.SearchVisibilityDeadline(column.BoardId,[columnId],hideAfter);
        PageCursor? position = null;
        if (cursor is not null) {
            try { position = JsonSerializer.Deserialize<PageCursor>(Convert.FromBase64String(cursor)); }
            catch (Exception e) when (e is JsonException or FormatException) { return new CardPage(Outcome.InvalidInput, [], null, column.Order); }
            if (position is null || position.ColumnId != columnId || position.Order != column.Order || position.HideAfter!=hideAfter || position.VisibilityStamp!=visibilityStamp || position.Deadline is {} expires&&expires<=tx.Now.ToUnixTimeMilliseconds()) return new CardPage(Outcome.StalePrecondition, [], null, column.Order);
        }
        var rows = tx.ListCards(columnId, position?.Rank ?? long.MinValue, position?.Id ?? "", limit + 1,visibleAfter);
        var taken = rows.Take(limit).ToArray();
        var next = rows.Count > limit ? Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new PageCursor(columnId, column.Order, taken[^1].Rank, taken[^1].Card.Id,hideAfter,visibilityStamp,deadline))) : null;
        return new CardPage(Outcome.Success, taken.Select(c => c.Card).ToArray(), next, column.Order,hiddenCount);
    }, ct);
    static T? DecodeCursor<T>(string cursor) where T:class {
        if(cursor.Length>1024)return null;
        try{return JsonSerializer.Deserialize<T>(Convert.FromBase64String(cursor));}
        catch(Exception e) when(e is FormatException or JsonException){return null;}
    }
    sealed record AccountCursor(Guid Generation,long Version,string After,string? Directory);
    public Task<IdentityPage<HumanAccount>> ListAccountsAsync(IAuthenticatedActor actor,int limit,string? cursor,CancellationToken ct) =>
        ListIdentitiesAsync<HumanAccount>(actor,limit,cursor,ct,"humans",tx=>tx.HumanVersion(),
            (tx,after,take)=>tx.ListHumans(after,take),human=>human.PrincipalId);
    public Task<IdentityPage<AgentInfo>> ListAgentsAsync(IAuthenticatedActor actor,int limit,string? cursor,CancellationToken ct) =>
        ListIdentitiesAsync<AgentInfo>(actor,limit,cursor,ct,"agents",tx=>tx.AgentVersion(),
            (tx,after,take)=>tx.ListAgents(after,take),agent=>agent.Id);
    public Task<IdentityPage<OwnedClient>> ListOwnedClientsAsync(IAuthenticatedActor actor,int limit,string? cursor,CancellationToken ct) =>
        store.TransactAsync(tx=>{
            if(!actor.IsDirectHuman || actor.Authorization is not null || !tx.IsActorActive(actor))
                return new IdentityPage<OwnedClient>(Outcome.PermissionDenied,[],null);
            if(limit is <1 or >50 || cursor is {Length:>200})return new(Outcome.InvalidInput,[],null);
            var rows=tx.ListOwnedClients(actor.PrincipalId,cursor??"",limit+1);
            var visible=rows.Take(limit).Select(item=>item with {
                Boards=item.Boards.Where(board=>tx.CanAccess(actor,new(board.BoardId),BoardRole.Reader)).ToArray()
            }).ToArray();
            return new(Outcome.Success,visible,rows.Length>limit?rows[limit-1].Client.Id:null);
        },ct);
    public Task<IdentityPage<AgentBoard>> ListAgentBoardsAsync(IAuthenticatedActor actor,int limit,string? cursor,CancellationToken ct) =>
        store.TransactAsync(tx=>{
            if(!actor.IsDirectHuman || actor.Authorization is not null || !tx.IsActorActive(actor))
                return new IdentityPage<AgentBoard>(Outcome.PermissionDenied,[],null);
            if(limit is <1 or >50 || cursor is {Length:>200})return new(Outcome.InvalidInput,[],null);
            var rows=tx.ListBoards(actor,cursor??"",limit+1);
            var boards=rows.Take(limit).Select(board=>new AgentBoard(board.Id,board.Name,
                tx.CanAccess(actor,new(board.Id),BoardRole.Contributor)?BoardRole.Contributor:BoardRole.Reader)).ToArray();
            return new(Outcome.Success,boards,rows.Count>limit?rows[limit-1].Id:null);
        },ct);
    public Task<IdentityPage<ConfidentialClient>> ListConfidentialClientsAsync(IAuthenticatedActor actor,int limit,string? cursor,CancellationToken ct) =>
        ListIdentitiesAsync<ConfidentialClient>(actor,limit,cursor,ct,"confidential",tx=>tx.ConfidentialClientVersion(),
            (tx,after,take)=>tx.ListConfidentialClients(after,take),client=>client.Id);
    public Task<IdentityPage<CredentialInfo>> ListCredentialsAsync(IAuthenticatedActor actor,string clientId,int limit,string? cursor,CancellationToken ct) {
        if(string.IsNullOrWhiteSpace(clientId)||clientId.Length>200)
            return Task.FromResult(new IdentityPage<CredentialInfo>(Outcome.InvalidInput,[],null));
        return ListIdentitiesAsync<CredentialInfo>(actor,limit,cursor,ct,"credentials:"+clientId,
            tx=>tx.ReadOAuthClient(clientId) is { Confidential:true } client?client.Administration.Counter:0,
            (tx,after,take)=>tx.ListCredentials(clientId,after,take),credential=>credential.Id);
    }
    Task<IdentityPage<T>> ListIdentitiesAsync<T>(IAuthenticatedActor actor,int limit,string? cursor,CancellationToken ct,
        string directory,Func<IBoardTransaction,long> readVersion,Func<IBoardTransaction,string,int,T[]> read,Func<T,string> key) =>
        store.TransactAsync<IdentityPage<T>>(tx=>{
            if(!tx.IsHumanAdministrator(actor))return new(Outcome.PermissionDenied,[],null);
            if(limit is <1 or >50)return new(Outcome.InvalidInput,[],null);
            var version=readVersion(tx);
            var position=cursor is null?null:DecodeCursor<AccountCursor>(cursor);
            if(cursor!=null&&string.IsNullOrEmpty(position?.After))return new(Outcome.InvalidInput,[],null);
            if(position!=null&&(position.Directory!=directory||position.Generation!=tx.Generation||position.Version!=version))
                return new(Outcome.StalePrecondition,[],null);
            var rows=read(tx,position?.After??"",limit+1);
            var next=rows.Length>limit?Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(
                new AccountCursor(tx.Generation,version,key(rows[limit-1]),directory))):null;
            return new(Outcome.Success,rows.Take(limit).ToArray(),next);
        },ct);
    sealed record MemberCursor(Guid Generation,string BoardId,long GrantVersion,string AfterPrincipal);
    public Task<MemberPage> ListMembersAsync(IAuthenticatedActor actor,string boardId,int limit,string? cursor,CancellationToken ct=default) =>
        store.TransactAsync(tx=>{
            if(!tx.IsHumanAdministrator(actor) || !tx.CanAccess(actor,new(boardId),BoardRole.Reader))
                return new MemberPage(Outcome.PermissionDenied,[],null);
            if(limit is <1 or >50)return new MemberPage(Outcome.InvalidInput,[],null);
            var version=tx.HumanGrantVersion(boardId);
            MemberCursor? position=null;
            if(cursor is not null){
                position=DecodeCursor<MemberCursor>(cursor);
                if(position is null || position.BoardId!=boardId || string.IsNullOrEmpty(position.AfterPrincipal))
                    return new MemberPage(Outcome.InvalidInput,[],null);
                if(position.Generation!=tx.Generation || position.GrantVersion!=version)
                    return new MemberPage(Outcome.StalePrecondition,[],null);
            }
            var rows=tx.ListHumanGrants(boardId,position?.AfterPrincipal??"",limit+1);
            var next=rows.Length>limit?Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(
                new MemberCursor(tx.Generation,boardId,version,rows[limit-1].Grant.PrincipalId))):null;
            return new MemberPage(Outcome.Success,rows.Take(limit).ToArray(),next);
        },ct);

    sealed record DeletedCursor(Guid Generation,string BoardId,long Version,string AfterId);
    public Task<DeletedCardPage> ListDeletedCardsAsync(IAuthenticatedActor actor,string boardId,string? cursor=null,CancellationToken ct=default) =>
        store.TransactAsync(tx=>{
            if(!tx.IsHumanAdministrator(actor) || !tx.CanAccess(actor,new(boardId),BoardRole.Reader))
                return new DeletedCardPage(Outcome.PermissionDenied,[],null);
            var version=tx.DeletedCardsVersion(boardId);
            DeletedCursor? position=null;
            if(cursor is not null){
                position=DecodeCursor<DeletedCursor>(cursor);
                if(position is null || position.BoardId!=boardId || string.IsNullOrEmpty(position.AfterId))
                    return new DeletedCardPage(Outcome.InvalidInput,[],null);
                if(position.Generation!=tx.Generation || position.Version!=version)
                    return new DeletedCardPage(Outcome.StalePrecondition,[],null);
            }
            const int size=50;
            var rows=tx.ListDeletedCards(boardId,position?.AfterId??"",size+1);
            var next=rows.Length>size?Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(
                new DeletedCursor(tx.Generation,boardId,version,rows[size-1].Card.Id))):null;
            return new DeletedCardPage(Outcome.Success,rows.Take(size).ToArray(),next);
        },ct);

    sealed record MovementCursor(Guid Generation,string BoardId,string PrincipalId,bool Administrator,Revision? Grant,long Change);
    public Task<BoardMovementPage> BoardMovementsAsync(IAuthenticatedActor actor,string boardId,string? cursor=null,CancellationToken ct=default) =>
        store.TransactAsync(tx=>{
            if(!actor.IsDirectHuman || !tx.CanAccess(actor,new(boardId),BoardRole.Reader))return new BoardMovementPage(Outcome.PermissionDenied,0,null);
            var admin=tx.IsHumanAdministrator(actor);
            var grant=admin?null:tx.ReadGrant(actor.PrincipalId,boardId)?.Administration;
            MovementCursor? position=null;
            if(cursor is not null) {
                position=DecodeCursor<MovementCursor>(cursor);
                if(position is null || position.BoardId!=boardId || position.PrincipalId!=actor.PrincipalId || position.Change<0)
                    return new BoardMovementPage(Outcome.InvalidInput,0,null);
                if(position.Generation!=tx.Generation || position.Administrator!=admin || position.Grant!=grant)
                    return new BoardMovementPage(Outcome.StalePrecondition,0,null);
            }
            var window=tx.ReadBoardMovements(actor,boardId,position?.Change);
            if(position is not null && position.Change>window.Change)return new BoardMovementPage(Outcome.StalePrecondition,0,null);
            var next=Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new MovementCursor(tx.Generation,boardId,actor.PrincipalId,admin,grant,window.Change)));
            return new BoardMovementPage(Outcome.Success,position is null?0:window.Moves,next);
        },ct);

    sealed record HistoryCursor(Guid Generation,string CardId,long Before);
    public Task<CardHistoryPage> CardHistoryAsync(IAuthenticatedActor actor,string cardId,string? cursor=null,CancellationToken ct=default) =>
        store.TransactAsync(tx=>{
            var card=tx.ReadCard(cardId)?.Card;
            if(card is null || !tx.CanAccess(actor,new(card.BoardId,card.ColumnId,cardId),BoardRole.Reader))
                return new CardHistoryPage(Outcome.PermissionDenied,[],null);
            var before=long.MaxValue;
            if(cursor is not null){
                var position=DecodeCursor<HistoryCursor>(cursor);
                if(position is null || position.CardId!=cardId || position.Before<=0)return new CardHistoryPage(Outcome.InvalidInput,[],null);
                if(position.Generation!=tx.Generation)return new CardHistoryPage(Outcome.StalePrecondition,[],null);
                before=position.Before;
            }
            const int size=50;
            var rows=tx.ReadHistory(actor,card.BoardId,before,size+1,cardId);
            var next=rows.Count>size?Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(
                new HistoryCursor(tx.Generation,cardId,rows[size-1].Ordinal))):null;
            return new CardHistoryPage(Outcome.Success,rows.Take(size).ToArray(),next);
        },ct);

    public Task<HistoryEntry[]> HistoryAsync(IAuthenticatedActor actor, string boardId, long beforeOrdinal = long.MaxValue, int limit = 50, CancellationToken ct = default) => store.TransactAsync(tx =>
        limit is >= 1 and <= 200 && tx.CanAccess(actor, new(boardId), BoardRole.Reader) ? tx.ReadHistory(actor, boardId, beforeOrdinal, limit).ToArray() : [], ct);
    sealed record PageCursor(string ColumnId, Revision Order, long Rank, string Id,long? HideAfter=null,long? VisibilityStamp=null,long? Deadline=null);
}

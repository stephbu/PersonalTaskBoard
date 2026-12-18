using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kanban.Application;
using ModelContextProtocol.Server;

namespace Kanban.Server;

// Explicit allowlist: no human administration, recovery, protected override or settings tools.
[McpServerToolType]
public sealed class KanbanTools(WorkerApplication workers,BoardApplication boards,BoardSearch search,IHttpContextAccessor contexts,IRefreshIssuanceGate refreshGate) {
    BearerActor Actor=>BearerActor.From(contexts.HttpContext??throw new UnauthorizedAccessException());
    static readonly JsonSerializerOptions WireOptions=CreateOptions();
    static JsonSerializerOptions CreateOptions() {var options=new JsonSerializerOptions(JsonSerializerDefaults.Web);options.Converters.Add(new OpaqueRevisionConverter());return options;}
    static JsonElement Json(object value)=>JsonSerializer.SerializeToElement(value,WireOptions);
    static JsonElement Result(CommandResult result)=>Json(ApplicationResponses.Wire(result));
    async Task<JsonElement> Run(WorkerMutation request,CancellationToken ct)=>Result(await workers.ExecuteAsync(Actor,request,ct));
    async Task<JsonElement> Run(BoardMutation request,string handle,CancellationToken ct)=>Result(await workers.ExecuteBoardAsync(Actor,handle,request,ct));
    [McpServerTool(Name="contract_info",ReadOnly=true,UseStructuredContent=true),Description("Read the application contract, operation window, opaque revisions and worker-session rules before writing.")]
    public JsonElement ContractInfo()=>Json(new {applicationContract=ContractManifest.Version,schemaSha256=ContractManifest.SchemaSha256,operationWindowHours=24,operationNonceFormat="32 ASCII hexadecimal characters, for example a UUID without hyphens; generate a fresh value for each new operation",workerIdentity="principal + normalized worker name + original session instance",humanToolsAvailable=false,
        retry="Reuse original context, nonce and inputs only inside the issued window. Reconcile expired operations; use a fresh nonce for fresh no-work polling.",refreshSupported=refreshGate.Enabled});
    [McpServerTool(Name="operation_context",UseStructuredContent=true),Description("Issue a finite operation window for exactly one workerName (start) or sessionHandle (established worker). A handle is not authentication.")]
    public async Task<JsonElement> OperationContext(string? workerName=null,string? sessionHandle=null,CancellationToken cancellationToken=default) {
        if((workerName is null)==(sessionHandle is null))return Result(MutationPipeline.Failure(Outcome.InvalidInput));
        var context=workerName is not null?await workers.IssueStartContextAsync(Actor,workerName,TimeSpan.FromHours(24),cancellationToken):
            await workers.IssueContextAsync(Actor,sessionHandle!,TimeSpan.FromHours(24),cancellationToken);
        return Json(new{operationContext=context});
    }
    [McpServerTool(Name="session_start",UseStructuredContent=true),Description("Start one principal-bound named worker. Save its returned session handle and reuse it across requests and transport reconnects.")]
    public Task<JsonElement> SessionStart(string operationContext,string operationNonce,string workerName,string[]? preferredTags=null,CancellationToken cancellationToken=default)=>
        Run(new StartSessionMutation(operationContext,operationNonce,workerName,preferredTags),cancellationToken);
    [McpServerTool(Name="session_resume",UseStructuredContent=true),Description("Resume the original named worker by its session handle without creating a replacement ownership instance.")]
    public Task<JsonElement> SessionResume(string operationContext,string operationNonce,string sessionHandle,CancellationToken cancellationToken=default)=>Run(new ResumeSessionMutation(operationContext,operationNonce,sessionHandle),cancellationToken);
    [McpServerTool(Name="session_end",UseStructuredContent=true),Description("End this worker session, respecting its original claim ownership.")]
    public Task<JsonElement> SessionEnd(string operationContext,string operationNonce,string sessionHandle,string? note=null,CancellationToken cancellationToken=default)=>Run(new EndSessionMutation(operationContext,operationNonce,sessionHandle,note),cancellationToken);
    [McpServerTool(Name="boards_list",ReadOnly=true,UseStructuredContent=true),Description("List only boards currently granted to this agent identity. Human Admin access is not inherited.")]
    public async Task<JsonElement> BoardsList(int limit=50,string? cursor=null,CancellationToken cancellationToken=default) {
        var page=await boards.ListBoardsAsync(Actor,limit,cursor,cancellationToken);
        return Json(new{outcome=JsonNamingPolicy.SnakeCaseLower.ConvertName(page.Outcome.ToString()),page.Boards,page.NextCursor});
    }
    [McpServerTool(Name="cards_search",ReadOnly=true,UseStructuredContent=true),Description("Search the complete permitted board by literal case-insensitive card text, tags or column name. Prefixes tag:, state: and assignedto: intersect; quote values with spaces. Assignment is live claim ownership. Inactive Done requires includeDone or an explicit state: value. Reconcile a stale cursor after board changes.")]
    public async Task<JsonElement> CardsSearch(string boardId,string text="",string[]? tags=null,string[]? columnIds=null,bool includeDone=false,int limit=50,string? cursor=null,CancellationToken cancellationToken=default) {
        var page=await search.ReadAsync(Actor,boardId,new(text,tags,columnIds,includeDone),limit,cursor,cancellationToken);return Json(new{outcome=JsonNamingPolicy.SnakeCaseLower.ConvertName(page.Outcome.ToString()),page.Cards,page.NextCursor});
    }
    [McpServerTool(Name="columns_list",ReadOnly=true,UseStructuredContent=true),Description("Discover only currently permitted columns of a board, including their IDs, kinds and opaque revisions.")]
    public async Task<JsonElement> ColumnsList(string boardId,CancellationToken cancellationToken=default)=>Json(new{columns=await boards.ListColumnsAsync(Actor,boardId,cancellationToken)});
    [McpServerTool(Name="column_read",ReadOnly=true,UseStructuredContent=true),Description("Read a permitted column and its current opaque order revision.")]
    public async Task<JsonElement> ColumnRead(string columnId,CancellationToken cancellationToken=default)=>Json(new{column=await boards.ReadColumnAsync(Actor,columnId,cancellationToken)});
    [McpServerTool(Name="cards_list",ReadOnly=true,UseStructuredContent=true),Description("Read a bounded priority-ordered page from a permitted column; reconcile a stale order cursor.")]
    public async Task<JsonElement> CardsList(string columnId,int limit=50,string? cursor=null,bool includeHidden=false,CancellationToken cancellationToken=default) {
        var page=await boards.ListCardsAsync(Actor,columnId,limit,cursor,cancellationToken,includeHidden);
        return Json(new{outcome=JsonNamingPolicy.SnakeCaseLower.ConvertName(page.Outcome.ToString()),page.Cards,page.NextCursor,page.OrderRevision,page.HiddenCount});
    }
    [McpServerTool(Name="card_history",ReadOnly=true,UseStructuredContent=true),Description("Read up to 50 history entries for a permitted live card, newest first. Pass nextCursor as cursor for older entries.")]
    public async Task<JsonElement> CardHistory(string cardId,string? cursor=null,CancellationToken cancellationToken=default) {
        var page=await boards.CardHistoryAsync(Actor,cardId,cursor,cancellationToken);
        return Json(new{outcome=JsonNamingPolicy.SnakeCaseLower.ConvertName(page.Outcome.ToString()),page.Entries,page.NextCursor});
    }
    [McpServerTool(Name="card_read",ReadOnly=true,UseStructuredContent=true),Description("Read a currently permitted live card and its opaque revision domains.")]
    public async Task<JsonElement> CardRead(string cardId,CancellationToken cancellationToken=default)=>Json(new{card=await boards.ReadCardAsync(Actor,cardId,ct:cancellationToken)});
    [McpServerTool(Name="card_create",UseStructuredContent=true),Description("Create a card at lowest destination priority through an active worker handle.")]
    public Task<JsonElement> CardCreate(string operationContext,string operationNonce,string sessionHandle,string boardId,string columnId,string title,string? description=null,CancellationToken cancellationToken=default)=>
        Run(new CreateCardMutation(operationContext,operationNonce,boardId,columnId,title,description),sessionHandle,cancellationToken);
    [McpServerTool(Name="card_edit",UseStructuredContent=true),Description("Edit protected content only when this worker owns the current live claim. Humans' unclaimed editing permission is unavailable.")]
    public Task<JsonElement> CardEdit(string operationContext,string operationNonce,string sessionHandle,string cardId,string title,string? description,string expectedContentRevision,CancellationToken cancellationToken=default)=>
        Run(new EditCardMutation(operationContext,operationNonce,cardId,title,description,RevisionCodec.Decode(expectedContentRevision)),sessionHandle,cancellationToken);
    [McpServerTool(Name="card_tags",UseStructuredContent=true),Description("Change routing tags using current metadata revision; preserve processing ownership and content.")]
    public Task<JsonElement> CardTags(string operationContext,string operationNonce,string sessionHandle,string cardId,string[] tags,string expectedMetadataRevision,CancellationToken cancellationToken=default)=>
        Run(new TagCardMutation(operationContext,operationNonce,cardId,tags,RevisionCodec.Decode(expectedMetadataRevision)),sessionHandle,cancellationToken);
    [McpServerTool(Name="card_rank",UseStructuredContent=true),Description("Rank relative to a visible anchor using current metadata and column-order revisions; placement is before or after.")]
    public Task<JsonElement> CardRank(string operationContext,string operationNonce,string sessionHandle,string cardId,string anchorCardId,string placement,string expectedMetadataRevision,string expectedColumnOrderRevision,CancellationToken cancellationToken=default)=>
        placement is not ("before" or "after")?Task.FromResult(Result(MutationPipeline.Failure(Outcome.InvalidInput))):
        Run(new RankCardMutation(operationContext,operationNonce,cardId,anchorCardId,placement=="before",RevisionCodec.Decode(expectedMetadataRevision),RevisionCodec.Decode(expectedColumnOrderRevision)),sessionHandle,cancellationToken);
    [McpServerTool(Name="claim_next",UseStructuredContent=true),Description("Atomically claim the highest-priority preferred-tag match, then fallback work, with one live claim per named worker across all boards.")]
    public Task<JsonElement> ClaimNext(string operationContext,string operationNonce,string sessionHandle,string columnId,string[]? preferredTags=null,CancellationToken cancellationToken=default)=>
        Run(new ClaimNextMutation(operationContext,operationNonce,sessionHandle,columnId,preferredTags),cancellationToken);
    [McpServerTool(Name="claim_renew",UseStructuredContent=true),Description("Renew the current live original claim with its current opaque lease revision.")]
    public Task<JsonElement> ClaimRenew(string operationContext,string operationNonce,string sessionHandle,Guid claimId,string expectedLeaseRevision,CancellationToken cancellationToken=default)=>
        Run(new RenewClaimMutation(operationContext,operationNonce,sessionHandle,claimId,RevisionCodec.Decode(expectedLeaseRevision)),cancellationToken);
    [McpServerTool(Name="claim_release",UseStructuredContent=true),Description("Release this worker's live claim in place without moving or reprioritizing the card.")]
    public Task<JsonElement> ClaimRelease(string operationContext,string operationNonce,string sessionHandle,Guid claimId,string expectedLeaseRevision,string? note=null,CancellationToken cancellationToken=default)=>
        Run(new ReleaseClaimMutation(operationContext,operationNonce,sessionHandle,claimId,RevisionCodec.Decode(expectedLeaseRevision),note),cancellationToken);
    [McpServerTool(Name="claim_finish",UseStructuredContent=true),Description("Finish and move atomically with original live ownership, content-state revision and destination permission. Lease, metadata and column-order revisions are not finish preconditions.")]
    public Task<JsonElement> ClaimFinish(string operationContext,string operationNonce,string sessionHandle,Guid claimId,string cardId,string destinationColumnId,string expectedContentRevision,string? summary=null,string[]? links=null,CancellationToken cancellationToken=default)=>
        Run(new FinishClaimMutation(operationContext,operationNonce,sessionHandle,claimId,cardId,destinationColumnId,RevisionCodec.Decode(expectedContentRevision),summary,links),cancellationToken);
    sealed class OpaqueRevisionConverter:JsonConverter<Revision> {
        public override Revision? Read(ref Utf8JsonReader reader,Type typeToConvert,JsonSerializerOptions options)=>reader.TokenType==JsonTokenType.String?RevisionCodec.Decode(reader.GetString()!):null;
        public override void Write(Utf8JsonWriter writer,Revision value,JsonSerializerOptions options)=>writer.WriteStringValue(RevisionCodec.Encode(value));
    }
}

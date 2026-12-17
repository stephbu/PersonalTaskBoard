using System.Text.Json;
using Kanban.Application;
namespace Kanban.Server;

internal static class ApplicationResponses {
    public static object Wire(CommandResult result)=>new {
        outcome=JsonNamingPolicy.SnakeCaseLower.ConvertName(result.Outcome.ToString()),result.Replayed,result.CommittedAt,result.RetainUntil,
        data=result.Payload is null?null:JsonSerializer.Deserialize<MutationData>(result.Payload)
    };
    public static IResult Reply(CommandResult result)=>Results.Json(Wire(result),statusCode:result.Outcome switch {
        Outcome.Success or Outcome.NoWork=>200,Outcome.PermissionDenied=>403,Outcome.NotFound=>404,
        Outcome.MissingPrecondition=>428,Outcome.StalePrecondition=>412,Outcome.OperationExpired=>410,
        Outcome.Contention=>503,Outcome.InvalidInput or Outcome.InvalidEnvelope=>400,_=>409
    });
}

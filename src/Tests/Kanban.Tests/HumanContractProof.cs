using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

internal static class HumanContractProof {
    public static async Task RunEmbeddedAsync() {
        using var stream=typeof(HumanContractProof).Assembly.GetManifestResourceStream("human-v2.openapi.json")!;
        using var contract=JsonDocument.Parse(stream);
        await RunAsync(contract);
    }
    public static async Task RunAsync(string path) {
        using var contract=JsonDocument.Parse(File.ReadAllBytes(path));
        await RunAsync(contract);
    }
    static async Task RunAsync(JsonDocument contract) {
        var expected=contract.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(route=>route.Value.EnumerateObject().Select(op=>op.Name.ToUpperInvariant()+" "+route.Name))
            .ToHashSet(StringComparer.Ordinal);
        await using var host=await PhaseThreeProof.Harness.Start("owner",checkTls:false);
        var routes=(IEndpointRouteBuilder)host.App;
        var actual=new HashSet<string>(StringComparer.Ordinal);
        foreach(var endpoint in routes.DataSources.SelectMany(s=>s.Endpoints).OfType<RouteEndpoint>()) {
            var pattern=endpoint.RoutePattern.RawText;
            if(pattern is null || !pattern.StartsWith("/api/v2/",StringComparison.Ordinal))continue;
            var methods=endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()
                ?? throw new InvalidOperationException("Missing HTTP method for "+pattern);
            foreach(var method in methods.HttpMethods) {
                var key=method+" "+pattern.Replace("{claimId:guid}","{claimId}",StringComparison.Ordinal);
                if(!actual.Add(key))throw new InvalidOperationException("Duplicate endpoint: "+key);
            }
        }
        if(!actual.SetEquals(expected))
            throw new InvalidOperationException("Undocumented: "+string.Join(", ",actual.Except(expected))+
                " Missing: "+string.Join(", ",expected.Except(actual)));
        Console.WriteLine($"PASS {actual.Count} registered human API operations match OpenAPI");
        await CheckAdminDefaults(new PhaseThreeProof.Browser(host));
        await HumanPayloadProof.RunAsync(host,new OpenApiResponseAssertions(contract.RootElement));
    }

    static async Task CheckAdminDefaults(PhaseThreeProof.Browser owner) {
        await owner.Login("owner");
        async Task<JsonElement> Post(string route,object body) {
            using var response=await owner.Post("/api/v2/"+route,body);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }
        async Task<JsonElement> Command(string route,object fields) {
            var context=await Post("operation-contexts",new{});
            var request=JsonSerializer.SerializeToElement(fields).EnumerateObject()
                .ToDictionary(p=>p.Name,p=>p.Value);
            request["operationContext"]=context.GetProperty("operationContext");
            request["operationNonce"]=JsonSerializer.SerializeToElement(Guid.NewGuid().ToString("N"));
            return (await Post(route,request)).GetProperty("data");
        }
        var board=(await Command("setup",new{name="Contract board"})).GetProperty("board");
        var boardId=board.GetProperty("id").GetString()!;
        var behavior=await (await owner.Get("/api/v2/boards/"+boardId+"/behavior")).Content.ReadFromJsonAsync<JsonElement>();
        var revision=behavior.GetProperty("setting").GetProperty("revision");
        var operation=await Post("operation-contexts",new{});
        var change=new{operationContext=operation.GetProperty("operationContext"),operationNonce=Guid.NewGuid().ToString("N"),
            boardId,mode="disabled",hours=(double?)null,expectedAdministration=revision};
        using(var noCsrf=await owner.Post("/api/v2/behavior",change,csrf:false))
            if(noCsrf.StatusCode!=System.Net.HttpStatusCode.BadRequest)throw new InvalidOperationException("Behavior mutation must require CSRF");
        using(var accepted=await owner.Post("/api/v2/behavior",change)) {
            accepted.EnsureSuccessStatusCode();
            var result=await accepted.Content.ReadFromJsonAsync<JsonElement>();
            if(result.GetProperty("data").GetProperty("behavior").GetProperty("mode").GetString()!="disabled")
                throw new InvalidOperationException("Behavior result missing");
        }
        using(var replay=await owner.Post("/api/v2/behavior",change)) {
            replay.EnsureSuccessStatusCode();
            if(!(await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("replayed").GetBoolean())
                throw new InvalidOperationException("Behavior retry did not replay");
        }
        var read=await (await owner.Get("/api/v2/boards/"+boardId+"/behavior")).Content.ReadFromJsonAsync<JsonElement>();
        if(read.GetProperty("effectiveHours").ValueKind!=JsonValueKind.Null || read.GetProperty("source").GetString()!="board")
            throw new InvalidOperationException("Behavior read did not return effective board override");
        Console.WriteLine("PASS behavior HTTP CSRF, read, write and exact replay");
        var redirects=new[]{new{uri="http://127.0.0.1:7444/callback"}};
        async Task Denied(string route,object fields) {
            var context=await Post("operation-contexts",new{});
            var request=JsonSerializer.SerializeToElement(fields).EnumerateObject().ToDictionary(p=>p.Name,p=>p.Value);
            request["operationContext"]=context.GetProperty("operationContext");
            request["operationNonce"]=JsonSerializer.SerializeToElement(Guid.NewGuid().ToString("N"));
            using var response=await owner.Post("/api/v2/"+route,request);
            if(response.StatusCode!=System.Net.HttpStatusCode.BadRequest)throw new InvalidOperationException("Legacy public registration was not rejected");
        }
        await Denied("admin/oauth-clients/provision",new{name="Legacy",clientId="legacy-one",boardId=board.GetProperty("id"),role=1,redirects});
        var provision=await Command("admin/oauth-clients/provision",new{
            name="Test agent",clientId="proof-one",boardId=board.GetProperty("id"),role=1,confidential=true,redirects});
        var agent=provision.GetProperty("security").GetProperty("agent");
        var principalId=agent.GetProperty("id");
        await Denied("admin/oauth-clients",new{name="Legacy",clientId="legacy-two",principalId,redirects});
        var registration=await Command("admin/oauth-clients",new{
            name="Test client",clientId="proof-two",principalId,confidential=true,redirects});
        foreach(var data in new[]{provision,registration}) {
            var security=data.GetProperty("security");
            if(!security.GetProperty("client").GetProperty("confidential").GetBoolean() ||
               security.GetProperty("issuedCredential").ValueKind!=JsonValueKind.Object)
                throw new InvalidOperationException("Missing confidential service account credential");
        }
        var client=registration.GetProperty("security").GetProperty("client");
        var clientStatus=await Command("admin/oauth-clients/status",new{
            clientId="proof-two",expectedAdministration=client.GetProperty("administration")});
        var agentStatus=await Command("admin/agents/status",new{
            principalId,expectedAdministration=agent.GetProperty("administration")});
        if(clientStatus.GetProperty("security").GetProperty("client").GetProperty("enabled").GetBoolean() ||
           agentStatus.GetProperty("security").GetProperty("agent").GetProperty("enabled").GetBoolean())
            throw new InvalidOperationException("Unexpected status default");
        Console.WriteLine("PASS HTTP v2 rejects legacy registration and preserves service-account and disabled status behavior");
    }
}

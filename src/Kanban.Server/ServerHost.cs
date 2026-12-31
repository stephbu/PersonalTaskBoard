using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Kanban.Application;
using Kanban.Storage.Sqlite;
using ModelContextProtocol.AspNetCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Kanban.Server;

public static class ServerHost {
    public static WebApplication Build(string[] args,Action<WebApplicationBuilder>? configure=null) {
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions { Args=args, ContentRootPath=AppContext.BaseDirectory });
        var configFile=Environment.GetEnvironmentVariable("KANBAN_CONFIG_FILE");
        if(configFile is not null) {
            PrivateFiles.RequireFile(configFile);
            builder.Configuration.AddJsonFile(configFile,optional:false,reloadOnChange:false).AddEnvironmentVariables();
        }
        configure?.Invoke(builder);
        // URLs, OIDC query values, tokens and request bodies never enter ordinary request logs.
        builder.Logging.AddFilter("Microsoft.AspNetCore",LogLevel.Warning);
        builder.Logging.AddFilter("Microsoft.IdentityModel",LogLevel.None);
        builder.Logging.AddFilter("ModelContextProtocol",LogLevel.None);
        builder.Logging.AddFilter("Microsoft.AspNetCore.Authentication",LogLevel.None);
        var settings=HostSettings.Read(builder.Configuration);
        builder.Services.AddSingleton(settings);
        builder.Services.AddAuthorization();
        // Attach validators only to HTTP representations, leaving the journal and MCP unchanged.
        builder.Services.ConfigureHttpJsonOptions(options=>{
            var json=options.SerializerOptions;
            json.TypeInfoResolver=json.TypeInfoResolver!.WithAddedModifier(info=>{
                if(info.Type==typeof(Card)){
                    var content=info.CreateJsonPropertyInfo(typeof(string),"contentIfMatch");
                    content.Get=value=>RevisionCodec.StrongTag(((Card)value).ContentState);
                    info.Properties.Add(content);
                    var metadata=info.CreateJsonPropertyInfo(typeof(string),"metadataIfMatch");
                    metadata.Get=value=>RevisionCodec.StrongTag(((Card)value).Metadata);
                    info.Properties.Add(metadata);
                    return;
                }
                if(info.Type!=typeof(BoardInfo) && info.Type!=typeof(ColumnInfo) && info.Type!=typeof(GrantInfo))return;
                var property=info.CreateJsonPropertyInfo(typeof(string),"administrationIfMatch");
                property.Get=value=>RevisionCodec.StrongTag(value switch {
                    BoardInfo board=>board.Administration,
                    GrantInfo grant=>grant.Administration,
                    _=>((ColumnInfo)value).Administration
                });
                info.Properties.Add(property);
            });
        });
        builder.Services.AddAntiforgery(o=> {
            o.HeaderName="X-CSRF-TOKEN";o.Cookie.Name="__Host-Kanban-CSRF";
            o.Cookie.HttpOnly=true;o.Cookie.SecurePolicy=CookieSecurePolicy.Always;o.Cookie.SameSite=SameSiteMode.Strict;o.Cookie.Path="/";
        });
        var visibility=builder.Configuration.GetSection("Visibility").Get<DoneVisibilityPolicy>()??new();visibility.Validate();builder.Services.AddSingleton(visibility);
        builder.Services.AddSingleton<MutationPipeline>();builder.Services.AddSingleton<BoardApplication>();builder.Services.AddSingleton<BoardSearch>();
        builder.Services.AddSingleton<IInvitationProtector,InvitationProtector>();builder.Services.AddSingleton<BoardInvitations>();
        var oauthTiming=new OAuthTimingPolicy {AccessLifetime=TimeSpan.FromMinutes(builder.Configuration.GetValue("OAuth:AccessLifetimeMinutes",60)),RefreshIdle=TimeSpan.FromDays(builder.Configuration.GetValue("OAuth:RefreshIdleDays",30))};
        oauthTiming.Validate();builder.Services.TryAddSingleton(oauthTiming);
        builder.Services.TryAddSingleton<IRefreshIssuanceGate,VerifiedRefreshGate>();
        builder.Services.AddSingleton<OAuthRefresh>();builder.Services.AddSingleton<OAuthApplication>();builder.Services.AddSingleton<OAuthDelegation>();builder.Services.AddSingleton<WorkerApplication>();
        builder.Services.AddHttpContextAccessor();
        var authentication=builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(o=> {
                o.Cookie.Name="__Host-Kanban";o.Cookie.HttpOnly=true;o.Cookie.SecurePolicy=CookieSecurePolicy.Always;
                o.Cookie.SameSite=SameSiteMode.Lax;o.Cookie.Path="/";o.ExpireTimeSpan=TimeSpan.FromHours(8);o.SlidingExpiration=false;
                o.Events.OnRedirectToLogin=c=>{c.Response.StatusCode=401;return Task.CompletedTask;};
                o.Events.OnRedirectToAccessDenied=c=>{c.Response.StatusCode=403;return Task.CompletedTask;};
                o.Events.OnSigningIn=async c=> {
                    if(settings.Owner is null||GoogleIdentity.Actor(c.Principal!) is not {} actor)return;
                    var store=c.HttpContext.RequestServices.GetRequiredService<IBoardStore>();
                    var revision=await store.TransactAsync(tx=>tx.ReadHuman(actor.PrincipalId)?.Administration.Counter??1,c.HttpContext.RequestAborted);
                    ((ClaimsIdentity)c.Principal!.Identity!).AddClaim(new(GoogleIdentity.RevisionClaim,revision.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                };
                o.Events.OnValidatePrincipal=async c=> {
                    var actor=GoogleIdentity.Actor(c.Principal!);
                    if(actor is null) {c.RejectPrincipal();return;}
                    if(settings.Owner is not null) {
                        var store=c.HttpContext.RequestServices.GetRequiredService<IBoardStore>();
                        var enabled=await store.TransactAsync(tx=>tx.RegisterHuman(actor.PrincipalId,GoogleIdentity.Issuer,c.Principal!.FindFirst(GoogleIdentity.SubjectClaim)!.Value)&&tx.IsActorActive(actor),c.HttpContext.RequestAborted);
                        if(!enabled) c.RejectPrincipal();
                    }
                };
            });
        authentication.AddScheme<AuthenticationSchemeOptions,BearerAuthentication>(BearerAuthentication.SchemeName,_=>{});
        if(settings.HasGoogle) {
            PrivateFiles.Directory(settings.StateDirectory);
            var keys=PrivateFiles.Directory(Path.Combine(settings.StateDirectory,"keys"));
            var protection=PrivateFiles.Directory(Path.Combine(keys,"data-protection"));
            builder.Services.AddDataProtection().SetApplicationName("PersonalTaskBoard:"+settings.Origin).PersistKeysToFileSystem(new DirectoryInfo(protection));
            authentication.AddOpenIdConnect("Google",o=> {
                o.Authority=GoogleIdentity.Issuer;o.RequireHttpsMetadata=true;
                o.ClientId=settings.ClientId!;o.ClientSecret=settings.ClientSecret;
                o.SignInScheme=CookieAuthenticationDefaults.AuthenticationScheme;o.CallbackPath=HostSettings.Callback;
                o.ResponseType=OpenIdConnectResponseType.Code;o.ResponseMode=OpenIdConnectResponseMode.Query;o.UsePkce=true;o.SaveTokens=false;
                o.MapInboundClaims=false;o.GetClaimsFromUserInfoEndpoint=false;
                o.Scope.Clear();o.Scope.Add("openid");o.Scope.Add("email");o.Scope.Add("profile");
                o.TokenValidationParameters.ValidateIssuer=true;o.TokenValidationParameters.ValidIssuers=[GoogleIdentity.Issuer,"accounts.google.com"];
                o.TokenValidationParameters.ValidateAudience=true;o.TokenValidationParameters.ValidAudience=settings.ClientId;
                o.TokenValidationParameters.ValidateLifetime=true;o.TokenValidationParameters.RequireSignedTokens=true;
                o.NonceCookie.SecurePolicy=CookieSecurePolicy.Always;o.CorrelationCookie.SecurePolicy=CookieSecurePolicy.Always;
                o.NonceCookie.SameSite=SameSiteMode.Lax;o.CorrelationCookie.SameSite=SameSiteMode.Lax;
                o.Events.OnRedirectToIdentityProvider=c=> {
                    c.ProtocolMessage.RedirectUri=settings.Origin+HostSettings.Callback;
                    c.ProtocolMessage.Prompt="select_account";return Task.CompletedTask;
                };
                o.Events.OnTokenValidated=c=> {
                    try {c.Principal=GoogleIdentity.FromValidatedToken(c.Principal!);} catch(InvalidOperationException) {c.Fail("Invalid Google identity");}
                    return Task.CompletedTask;
                };
                o.Events.OnTicketReceived=c=> {
                    // Full remote authentication, including nonce/correlation, must succeed first.
                    try {AdministratorBootstrap.TryPin(settings,c.Principal!);}catch(InvalidOperationException){c.HandleResponse();c.Response.StatusCode=401;return c.Response.WriteAsync("Google sign-in could not activate the Administrator binding.");}
                    return Task.CompletedTask;
                };
                o.Events.OnRemoteFailure=c=>{c.HandleResponse();c.Response.StatusCode=401;return c.Response.WriteAsync("Google sign-in failed. Start a new sign-in.");};
            });
            if(settings.Owner is not null) {
                var databaseDirectory=PrivateFiles.Directory(Path.Combine(settings.StateDirectory,"db"));
                var sqlite=new SqliteBoardStore(Path.Combine(databaseDirectory,"kanban.db"),settings.Owner.PrincipalId);
                sqlite.Initialize();
                builder.Services.AddSingleton(sqlite.Transactions);
                var envelope=new OperationEnvelope(new Dictionary<string,byte[]>{{"v1",PrivateFiles.EnvelopeKey(keys)}},"v1",TimeProvider.System);
                builder.Services.AddSingleton(envelope);
                builder.Services.AddMcpServer(o=>o.ServerInfo=new(){Name="PersonalTaskBoard",Version="3.0.0"})
                    .WithHttpTransport(o=>o.SessionMode=HttpServerSessionMode.Stateless).WithTools<KanbanTools>()
                    .WithRequestFilters(filters=> {
                        filters.AddListToolsFilter(next=>async(request,ct)=>ContractManifest.Stamp(await next(request,ct)));
                        filters.AddCallToolFilter(next=>async(request,ct)=>ContractManifest.Stamp(await next(request,ct)));
                    });
            }
        }
        var app=builder.Build();
        app.UseExceptionHandler(handler=>handler.Run(async c=>{c.Response.StatusCode=503;await c.Response.WriteAsync("Service unavailable");}));
        app.Use(async (c,next)=> {
            var sensitive=(settings.Owner is not null && (c.Request.Path.StartsWithSegments("/oauth") || c.Request.Path.StartsWithSegments("/.well-known") || c.Request.Path.StartsWithSegments("/mcp"))) || c.Request.Path.StartsWithSegments("/auth") || c.Request.Path.StartsWithSegments("/setup") ||
                c.Request.Path.StartsWithSegments("/api") || c.Request.Path.Equals(HostSettings.Callback,StringComparison.OrdinalIgnoreCase);
            if(sensitive) {
                c.Response.Headers.CacheControl="no-store";c.Response.Headers.Pragma="no-cache";
                c.Response.Headers["Referrer-Policy"]="no-referrer";c.Response.Headers["X-Content-Type-Options"]="nosniff";
                c.Response.Headers.ContentSecurityPolicy="default-src 'none'; form-action 'self'; frame-ancestors 'none'; base-uri 'none'";
                if(!c.Request.IsHttps || !string.Equals("https://"+c.Request.Host.Value,settings.Origin,StringComparison.OrdinalIgnoreCase)) {c.Response.StatusCode=400;return;}
                if(!settings.HasGoogle) {c.Response.StatusCode=503;return;}
                if(c.Request.Path.StartsWithSegments("/mcp") && c.Request.Headers.TryGetValue("Origin",out var origin) && (origin.Count!=1 || origin.ToString()!=settings.Origin)) {c.Response.StatusCode=400;return;}
            }
            await next(c);
        });
        // Liveness is process responsiveness even when a browser sends its session cookie.
        app.Use(async(c,next)=> {
            if(c.Request.Path.Equals("/health/live",StringComparison.OrdinalIgnoreCase) && (HttpMethods.IsGet(c.Request.Method) || HttpMethods.IsHead(c.Request.Method))) {
                c.Response.ContentType="text/plain";
                if(HttpMethods.IsGet(c.Request.Method)) await c.Response.WriteAsync("live");
                return;
            }
            await next(c);
        });
        app.UseAuthentication();
        app.Use(async(c,next)=> {
            if(c.Request.Path.StartsWithSegments("/api") && settings.Owner is null) {c.Response.StatusCode=503;return;}
            if((c.Request.Path.StartsWithSegments("/api") || c.Request.Path.StartsWithSegments("/setup") || c.Request.Path.StartsWithSegments("/auth")) &&
                c.Request.Method is not ("GET" or "HEAD" or "OPTIONS")) {
                if(GoogleIdentity.Actor(c.User) is null) {c.Response.StatusCode=401;return;}
                try {await c.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(c);}
                catch(AntiforgeryValidationException) {c.Response.StatusCode=400;return;}
            }
            await next(c);
        });
        app.UseAuthorization();
        app.MapGet("/health/ready",async(HttpContext c)=> {
            if(settings.Owner is null) return Results.StatusCode(503);
            try {
                var enabled=await c.RequestServices.GetRequiredService<IBoardStore>().TransactAsync(tx=>tx.IsEnabled(settings.Owner.PrincipalId),c.RequestAborted);
                return Results.StatusCode(enabled?200:503);
            } catch(Exception ex) when(ex is StorageContentionException or ServerClockException or Microsoft.Data.Sqlite.SqliteException or InvalidOperationException) {return Results.StatusCode(503);}
        });
        app.MapGet("/auth/login",(string? returnUrl)=> {
            if(!GoogleIdentity.SafeReturnUrl(returnUrl)) return Results.BadRequest();
            return Results.Challenge(new AuthenticationProperties{RedirectUri=returnUrl??"/"},["Google"]);
        });
        app.MapPost("/auth/logout",async(HttpContext c)=> {
            await c.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);return Results.NoContent();
        }).RequireAuthorization();
        app.MapGet("/auth/session",(HttpContext c,IAntiforgery csrf)=>Results.Json(new { csrfToken=csrf.GetAndStoreTokens(c).RequestToken })).RequireAuthorization();
        app.MapGet("/setup/identity",(HttpContext c)=>Results.Json(new {
            issuer=c.User.FindFirst(GoogleIdentity.IssuerClaim)?.Value,subject=c.User.FindFirst(GoogleIdentity.SubjectClaim)?.Value,
            principalName=c.User.Identity?.Name,ownerConfigured=settings.Owner is not null
        })).RequireAuthorization();
        app.MapGet("/setup",async(HttpContext c,IAntiforgery csrf)=> {
            var actor=GoogleIdentity.Actor(c.User);
            if(actor is null) return Results.Content("<!doctype html><html><title>PersonalTaskBoard setup</title><h1>PersonalTaskBoard</h1><a href='/auth/login?returnUrl=%2Fsetup'>Sign in with Google</a></html>","text/html; charset=utf-8");
            var identity=HtmlEncoder.Default.Encode(c.User.FindFirst(GoogleIdentity.SubjectClaim)!.Value);
            var label=HtmlEncoder.Default.Encode(c.User.Identity?.Name??"Google user");
            var body=$"<!doctype html><html><title>PersonalTaskBoard setup</title><h1>Verified Google identity</h1><p>{label}</p><p>Issuer: {GoogleIdentity.Issuer}</p><p>Subject: <code>{identity}</code></p>";
            if(settings.AdministratorPrincipal is not null)body=$"<!doctype html><html><title>PersonalTaskBoard setup</title><h1>Verified Google identity</h1><p>{label}</p>";
            if(settings.Owner is null && settings.AdministratorPrincipal is not null) {
                var selected=c.User.Identity?.Name?.Equals(settings.AdministratorPrincipal,StringComparison.OrdinalIgnoreCase)==true;
                body+=selected && c.User.FindFirst(GoogleIdentity.AuthoritativeEmailClaim)?.Value=="true"?"<p>Your configured Administrator principal is verified. Restart the application to activate the durable binding, then sign in again.</p>":
                    selected?"<p>Google cannot automatically prove current ownership of this third-party email. Use a Gmail or Google-hosted account, or an operator-approved identity binding.</p>":
                    "<p>This sign-in does not grant board access. Sign in with the configured Administrator principal to complete setup.</p>";
            }
            else if(settings.Owner is null) body+="<p>No owner is configured. Sign-in grants no board access. Bind this verified issuer and subject in the private operator configuration, then restart.</p>";
            else if(actor.PrincipalId!=settings.Owner.PrincipalId) body+="<p>This identity is not the configured owner. No board access is granted by sign-in.</p>";
            else {
                var envelope=await c.RequestServices.GetRequiredService<MutationPipeline>().IssueAsync(actor,TimeSpan.FromHours(24),c.RequestAborted);
                var tokens=csrf.GetAndStoreTokens(c);
                body+=$"<form method='post' action='/setup/board'><input type='hidden' name='{tokens.FormFieldName}' value='{HtmlEncoder.Default.Encode(tokens.RequestToken!)}'><input type='hidden' name='OperationContext' value='{HtmlEncoder.Default.Encode(envelope)}'><input type='hidden' name='OperationNonce' value='{Guid.NewGuid():N}'><label>Initial board name <input name='Name' value='PersonalTaskBoard' maxlength='200' required></label><button>Create or open initial board</button></form>";
            }
            return Results.Content(body+"</html>","text/html; charset=utf-8");
        });
        app.MapPost("/setup/board",async(HttpContext c)=> {
            if(settings.Owner is null) return Results.StatusCode(503);
            var form=await c.Request.ReadFormAsync(c.RequestAborted);
            var result=await c.RequestServices.GetRequiredService<BoardApplication>().ExecuteAsync(GoogleIdentity.Actor(c.User)!,
                new SetupBoardMutation(form["OperationContext"].ToString(),form["OperationNonce"].ToString(),form["Name"].ToString()),c.RequestAborted);
            if(result.Outcome!=Outcome.Success) return Reply(result);
            var board=JsonSerializer.Deserialize<MutationData>(result.Payload!)!.Board!;
            return Results.Content("<!doctype html><html><title>Board ready</title><h1>"+HtmlEncoder.Default.Encode(board.Name)+"</h1><p>Your initial private board is ready.</p><p><a href='/'>Open board</a></p></html>","text/html; charset=utf-8");
        }).RequireAuthorization();
        app.MapGet("/api/v2/session",(HttpContext c,IAntiforgery csrf)=>Results.Json(new {
            principalId=GoogleIdentity.Actor(c.User)!.PrincipalId,
            principalName=c.User.Identity?.Name,
            csrfToken=csrf.GetAndStoreTokens(c).RequestToken
        })).RequireAuthorization();
        app.MapPost("/api/v2/operation-contexts",async(ContextRequest request,HttpContext c,MutationPipeline pipeline)=>request.WorkerName is not null || request.SessionHandle is not null?Results.BadRequest():Results.Json(new {
            operationContext=await pipeline.IssueAsync(GoogleIdentity.Actor(c.User)!,TimeSpan.FromHours(24),c.RequestAborted)
        })).RequireAuthorization();
        app.MapBoardQueries(settings.Origin);
        app.MapInvitations(settings.Origin);
        app.MapPost("/api/v2/admin/claims/{claimId:guid}/recover", RecoverClaim).RequireAuthorization();
        MapMutation<ReorderStateMutation>(app,"/api/v2/states/reorder");
        MapMutation<AddStatesMutation>(app,"/api/v2/states/add");
        MapMutation<RemoveStateMutation>(app,"/api/v2/states/remove");
        MapMutation<CreateStateMutation>(app,"/api/v2/states");MapMutation<RenameStateMutation>(app,"/api/v2/states/rename");
        MapMutation<SetupBoardMutation>(app,"/api/v2/setup");MapMutation<CreateBoardMutation>(app,"/api/v2/boards");
        MapMutation<RenameBoardMutation>(app,"/api/v2/boards/rename");
        MapMutation<SetBehaviorMutation>(app,"/api/v2/behavior");
        MapMutation<CreateCardMutation>(app,"/api/v2/cards");MapMutation<EditCardMutation>(app,"/api/v2/cards/edit");
        MapMutation<DeleteCardMutation>(app,"/api/v2/admin/cards/delete");
        MapMutation<RestoreCardMutation>(app,"/api/v2/admin/cards/restore");
        MapMutation<MoveCardMutation>(app,"/api/v2/cards/move");MapMutation<TagCardMutation>(app,"/api/v2/cards/tags");
        MapMutation<SetHumanStatusMutation>(app,"/api/v2/admin/accounts/status");
        MapMutation<RemoveMemberMutation>(app,"/api/v2/admin/members/remove");
        MapMutation<RankCardMutation>(app,"/api/v2/cards/rank");MapMutation<GrantBoardMutation>(app,"/api/v2/grants");
        if(settings.Owner is not null) {
            app.MapOAuthFoundation();app.MapOAuthConsent();
            app.MapMcp("/mcp/v3").RequireAuthorization(new Microsoft.AspNetCore.Authorization.AuthorizeAttribute {AuthenticationSchemes=BearerAuthentication.SchemeName});
        }
        // The shell is public. Board data always goes through the authenticated API.
        app.MapGet("/boards/{id}",(string id,HttpContext context)=> {
            if(!Guid.TryParseExact(id,"N",out var parsed) || parsed.ToString("N")!=id)return Results.NotFound();
            var shell=app.Environment.WebRootFileProvider.GetFileInfo("index.html");
            if(!shell.Exists)return Results.NotFound();
            context.Response.Headers.CacheControl="no-store";
            context.Response.Headers["Referrer-Policy"]="no-referrer";
            return Results.Stream(shell.CreateReadStream(),"text/html; charset=utf-8");
        });
        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions {
            OnPrepareResponse = response => {
                if(response.File.Name=="index.html")response.Context.Response.Headers.CacheControl="no-store";
            }
        });
        return app;
    }
    public sealed record RecoveryRequest(string OperationContext,string OperationNonce,string Reason);

    static async Task<IResult> RecoverClaim(Guid claimId,RecoveryRequest request,HttpContext context,WorkerApplication workers) {
        var tag=context.Request.Headers.IfMatch;
        if(tag.Count==0)return Reply(MutationPipeline.Failure(Outcome.MissingPrecondition));
        if(tag.Count!=1 || tag[0] is not { Length: >=3 and <=512 } value ||
            value[0]!='"' || value[^1]!='"' || RevisionCodec.Decode(value[1..^1]) is not {Domain:RevisionDomain.Lease} lease)
            return Reply(MutationPipeline.Failure(Outcome.InvalidInput));
        var mutation=new RecoverClaimMutation(request.OperationContext,request.OperationNonce,claimId,lease,request.Reason);
        var result=await workers.ExecuteAsync(GoogleIdentity.Actor(context.User)!,mutation,context.RequestAborted);
        // Keep worker session details out of the human response, including replays.
        if(result.Payload is not null){
            var data=JsonSerializer.Deserialize<MutationData>(result.Payload)!;
            result=result with {Payload=JsonSerializer.Serialize(new MutationData(Card:data.Card))};
        }
        return Reply(result);
    }

    static void MapMutation<T>(WebApplication app,string path) where T:BoardMutation => app.MapPost(path,async(T request,HttpContext c,BoardApplication boards)=>
    {
        var tag=c.Request.Headers.IfMatch;
        // Existing board clients send the mandatory revision in JSON. When they also
        // send If-Match, both must identify the revision checked in the transaction.
        (bool required,Revision? expected)=request switch {
            DeleteCardMutation m=>(true,m.ExpectedContent),
            RestoreCardMutation m=>(true,m.ExpectedContent),
            MoveCardMutation m=>(false,m.ExpectedContent),
            EditCardMutation m=>(false,m.ExpectedContent),
            TagCardMutation m=>(false,m.ExpectedMetadata),
            RankCardMutation m=>(false,m.ExpectedMetadata),
            SetHumanStatusMutation m=>(false,m.ExpectedAdministration),
            SetBehaviorMutation m=>(false,m.ExpectedAdministration),
            RemoveMemberMutation m=>(false,m.ExpectedAdministration),
            GrantBoardMutation m=>(false,m.ExpectedAdministration),
            RenameBoardMutation m=>(false,m.ExpectedAdministration),
            CreateStateMutation m=>(false,m.ExpectedAdministration),
            RenameStateMutation m=>(false,m.ExpectedAdministration),
            ReorderStateMutation m=>(false,m.ExpectedAdministration),
            AddStatesMutation m=>(false,m.ExpectedAdministration),
            RemoveStateMutation m=>(false,m.ExpectedAdministration),
            _=>(false,null)
        };
        if(required || (tag.Count>0 && (expected is not null || request is GrantBoardMutation))){
            if(expected is null || tag.Count==0)return Reply(MutationPipeline.Failure(Outcome.MissingPrecondition));
            if(tag.Count!=1 || tag[0] is not {Length: >=3 and <=512} value || value[0]!='"' || value[^1]!='"' ||
                RevisionCodec.Decode(value[1..^1]) is not {} supplied)
                return Reply(MutationPipeline.Failure(Outcome.InvalidInput));
            if(required && supplied.Domain!=RevisionDomain.ContentState)
                return Reply(MutationPipeline.Failure(Outcome.InvalidInput));
            if(value!=RevisionCodec.StrongTag(expected))return Reply(MutationPipeline.Failure(Outcome.StalePrecondition));
        }
        return Reply(await boards.ExecuteAsync(GoogleIdentity.Actor(c.User)!,request,c.RequestAborted));
    }).RequireAuthorization();
    public sealed record ContextRequest(string? WorkerName=null,string? SessionHandle=null);
    static string WireOutcome(Outcome outcome)=>JsonNamingPolicy.SnakeCaseLower.ConvertName(outcome.ToString());
    static IResult Reply(CommandResult result)=>ApplicationResponses.Reply(result);
}
